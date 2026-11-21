# -*- coding: utf-8 -*-
"""token_spec.py — единый разбор грамматических токенов RU-оверлея.

Зачем отдельный модуль: один и тот же разбор нужен пяти QA-скриптам
(validate_content_overlay, qa_scan_grammar, grammar_verify, qa_deep_audit,
token_vocab_check). Копия логики в пяти местах неизбежно разъезжается с
движком, поэтому синтаксис токена живёт здесь, а скрипты только спрашивают.

Источник правды для движка — core/OstraI18n.Core/PrepositionCase.cs; этот
модуль повторяет его разбор один в один (и, что важнее, порядок ветвей):

    [us]          -> alias=us,  suffix=None,  prep=None,  case=None
    [us-gen]      -> alias=us,  suffix=gen,   prep=None,  case=None
    [us@у]        -> alias=us,  suffix=None,  prep=у,     case=gen
    [us@из-за]    -> alias=us,  prep=из-за,               case=gen   (дефис в предлоге)
    [us@У]        -> то же, что [us@у]: регистр предлога не важен
    [us@вжух]     -> alias=us,  prep=вжух,                case=None  (нет в prepCases)
    [us-custom-characterGenderCond|его|ее|их] -> None: составной ванильный
                   токен, наш разбор его не касается (им занимается ванильный
                   парсер), и ломать его нельзя.

Таблица «предлог -> падеж» НЕ зашита в код: она читается из данных
(langs/ru/pack.json -> "prepCases", UTF-8 с BOM — поэтому utf-8-sig). Ключи
на "_" — комментарии данных, форм не дают.
"""
import io
import json
import os
import re

#: Маркер @-сахара: "[us@у]" -> alias "us" + предлог "у".
MARKER = "@"

#: Алиасы мода. Игра знает и другие (racing_icon, ...) — скрипты, которым нужен
#: полный набор движка, передают свой set в parse_token(aliases=...).
ALIASES = frozenset(("us", "them", "3rd"))

#: Роли/падежи, которые мод навешивает через "-" (старый синтаксис). Набор
#: нужен только для сообщений и для скриптов, которые не читают pack.json.
ROLE_SUFFIXES = frozenset((
    "subj", "pos", "obj", "gen", "dat", "ins", "prep", "acc",
    "ends", "endsadj", "endsrefl",
))

#: Любой текст между [ и ] — ровно как prepare-парсер движка.
TOKEN_RE = re.compile(r"\[([^\[\]]+)\]")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT_PACK = os.path.join(ROOT, "langs", "ru", "pack.json")


def _read_json(path):
    """json с диском, помеченным BOM (utf-8-sig) и с // комментариями."""
    raw = io.open(path, encoding="utf-8-sig").read()
    try:
        return json.loads(raw)
    except ValueError:
        return json.loads(re.sub(r"//[^\n]*", "", raw))


def load_prep_cases(pack_path=None):
    """pack.json -> {"предлог": "падеж"} (нижний регистр, без "_"-комментариев)."""
    path = pack_path or DEFAULT_PACK
    data = _read_json(path)
    table = data.get("prepCases") or {}
    out = {}
    for key, value in table.items():
        if not isinstance(key, str) or not isinstance(value, str):
            continue
        prep = key.strip().lower()
        case = value.strip()
        if not prep or prep[0] == "_" or not case:
            continue
        out[prep] = case
    return out


class TokenSpec(object):
    """Результат разбора одного токена (без квадратных скобок)."""

    __slots__ = ("raw", "alias", "suffix", "preposition", "case", "alias_known")

    def __init__(self, raw, alias, suffix, preposition, case, alias_known):
        self.raw = raw
        self.alias = alias
        self.suffix = suffix
        self.preposition = preposition
        self.case = case
        self.alias_known = alias_known

    @property
    def has_preposition(self):
        return self.preposition is not None

    @property
    def is_prep_form(self):
        """Это @-сахар (предлог стоит внутри токена)."""
        return self.has_preposition

    @property
    def case_known(self):
        """Падеж выводится из prepCases (а не «неизвестный предлог»)."""
        return self.has_preposition and self.case is not None

    def __repr__(self):
        return ("TokenSpec(raw=%r, alias=%r, suffix=%r, preposition=%r, case=%r, "
                "alias_known=%r)" % (self.raw, self.alias, self.suffix,
                                     self.preposition, self.case, self.alias_known))


def is_preposition_text(text):
    """Предлог — это буквы (в т.ч. кириллица), дефис ("из-за"), апостроф и
    пробел ("из за"). Всё остальное ("|", "_", цифры в custom-аргументах)
    означает, что @ попал в составной ванильный токен: трогать нельзя."""
    if not text:
        return False
    for ch in text:
        if ch.isalpha():
            continue
        if ch in ("-", "'", " "):
            continue
        return False
    return True


def resolve_preposition(preposition):
    """Предлог -> код падежа из prepCases, либо None (регистр не важен)."""
    if not preposition:
        return None
    return PREP_CASES.get(preposition.strip().lower())


def parse_token(text, aliases=None):
    """Разобрать содержимое [] в TokenSpec. None — «это не наш разбор»
    (составной ванильный токен, пустая строка, битый @-сахар)."""
    if not text:
        return None
    names = ALIASES if aliases is None else set(aliases)

    at = text.find(MARKER)
    if at >= 0:
        # @-сахар: всё после ПЕРВОГО @ — один предлог. "[us@из-за]" цел.
        head = text[:at].strip()
        prep = text[at + 1:].strip()
        if not head or not prep:
            return None
        if "-" in head:
            # "[us-custom@...]": до @ уже составной токен, а не алиас.
            return None
        if MARKER in prep:
            return None
        if not is_preposition_text(prep):
            return None
        return TokenSpec(text, head, None, prep, resolve_preposition(prep),
                         head in names)

    parts = text.split("-")
    if len(parts) == 1:
        only = parts[0].strip()
        if not only:
            return None
        return TokenSpec(text, only, None, None, None, only in names)
    if len(parts) != 2:
        return None  # "us-custom-..." — не наш разбор
    alias = parts[0].strip()
    suffix = parts[1].strip()
    if not alias or not suffix:
        return None
    if "|" in suffix:
        return None  # разделитель аргументов ванильного [x-custom-a|b|c]
    return TokenSpec(text, alias, suffix, None, None, alias in names)


def parse_bracket(text):
    """Разобрать токен вместе со скобками: "[us@у]" -> TokenSpec."""
    raw = text.strip()
    if raw.startswith("[") and raw.endswith("]"):
        raw = raw[1:-1]
    return parse_token(raw)


def iter_prep_tokens(value, aliases=None):
    """Все @-токены строки: (match, TokenSpec). Неизвестный предлог тоже
    попадает сюда (case=None) — решать, дефект это или нет, должен вызывающий."""
    if not isinstance(value, str):
        return
    for m in TOKEN_RE.finditer(value):
        spec = parse_token(m.group(1), aliases=aliases)
        if spec is not None and spec.has_preposition:
            yield m, spec


def prep_token_spans(value, aliases=None):
    """Диапазоны (start, end) @-токенов — чтобы проверки, ищущие предлог
    снаружи токена, не «находили» предлог внутри "[us@у]"."""
    return [(m.start(), m.end()) for m, _spec in iter_prep_tokens(value, aliases=aliases)]


def in_spans(pos, spans):
    return any(a <= pos < b for a, b in spans)


def is_ascii_token(content):
    """Так движок выглядит в ванильных данных: ASCII-идентификатор."""
    return bool(content) and all(ord(ch) < 128 for ch in content)


def is_token_candidate(content, aliases=None):
    """Может ли содержимое [] быть игровым токеном вообще (а не декоративными
    скобками вокруг русского текста — "[Отрывок из профиля...]")."""
    if not content:
        return False
    if is_ascii_token(content):
        return True
    # "[us@у]" — латиница-алиас + кириллический предлог. Без этой ветви
    # такой токен молча выпадал из проверок (ord(ch) >= 128).
    spec = parse_token(content, aliases=aliases)
    return bool(spec is not None and spec.has_preposition and spec.alias_known)


def strip_tokens(value):
    return TOKEN_RE.sub(" ", value)


PREP_CASES = {}


def reload_prep_cases(pack_path=None):
    """Перечитать таблицу предлогов (нужно тестам и скриптам с своим паком)."""
    global PREP_CASES
    PREP_CASES = load_prep_cases(pack_path)
    return PREP_CASES


try:
    PREP_CASES = load_prep_cases()
    LOAD_ERROR = None
except Exception as exc:      # аудиты не должны падать из-за данных
    PREP_CASES = {}
    LOAD_ERROR = "%s: %s" % (type(exc).__name__, exc)


if __name__ == "__main__":
    if LOAD_ERROR:
        print("ВНИМАНИЕ: prepCases не прочитаны (%s)" % LOAD_ERROR)
    print("prepCases: %d предлогов -> %s" % (
        len(PREP_CASES), sorted(set(PREP_CASES.values()))))
    for tok in ("us", "us-gen", "us@у", "us@У", "them@с", "3rd@из-за",
                "us@вжух", "us-custom-characterGenderCond|его|ее|их",
                "us-custom-a|b|c", "racing_icon"):
        print("  [%-42s] -> %r" % (tok, parse_token(tok)))

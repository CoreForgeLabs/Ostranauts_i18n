#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
validate_content_overlay.py — офлайн-проверка langs/ru/data/*.json перед деплоем.
Блокирует (exit 1): расхождение плейсхолдеров/разметки, нерезолвящиеся токены
(Task 6.6 — см. token_check() ниже), сироты (strName отсутствует в текущих
данных игры). Предупреждает без блокировки: перевод совпадает с оригиналом
дословно (вероятно забыт), токен резолвится только в fallback на английский
(нет RU-парадигмы в verbs.json).

Запуск: python validate_content_overlay.py
"""
import io
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(__file__))
from import_old_translation import (  # noqa: E402
    load_category, load_simple_category, CUR_DATA, GAME, TRANSLATABLE, SIMPLE_SCHEMAS, output_category_for,
    PLACEHOLDER_RE, TAG_RE,
)
# Task A (@-сахар): разбор токена (алиас / алиас-категория / алиас@предлог)
# вынесен в общий tools/token_spec.py — тот же разбор, что в движке
# (core/OstraI18n.Core/PrepositionCase.cs), и тот же, что у остальных QA-скриптов.
import token_spec as TS  # noqa: E402

# category simple-формата (например "conditions_simple") -> категория, в файл которой
# она сливается ("conditions") — обратная сторона той же карты, что и в
# import_old_translation/translate_data: игра сама объединяет их в один словарь
# движка, поэтому при проверке "conditions" нужно ЗНАТЬ про strName из
# conditions_simple, иначе они все окажутся ложными сиротами.
MERGE_SOURCES = {}
for _simple_cat in SIMPLE_SCHEMAS:
    MERGE_SOURCES.setdefault(output_category_for(_simple_cat), []).append(_simple_cat)

# Task 6.6: было захардкожено на конкретную рабочую копию (F:\DEV2\ostra_i18n),
# из-за чего запуск из ЛЮБОГО git worktree (в т.ч. этого) молча валидировал
# файлы В ГЛАВНОЙ рабочей копии, а не в том дереве, где реально ведётся
# работа — реальный, ранее незамеченный баг (см. task-6.6-brief.md). Тот же
# приём, что и в tools/build_named_forms.py и других воркчри-безопасных
# инструментах Фазы 5/6: ROOT выводится из расположения этого файла, а не
# зашивается абсолютным путём.
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RU_DATA = os.path.join(ROOT, "langs", "ru", "data")

# Категории с "/" в исходном пути (например racing/tracks) сохраняются на диск как
# racing_tracks.json (см. import_old_translation.py: category.replace("/", "_")) —
# обратное сопоставление нужно, чтобы найти реальные текущие данные игры по правильному
# вложенному пути, а не по имени файла буквально.
FILENAME_TO_CATEGORY = {
    "market_CoCollections": "market/CoCollections",
    "market_Production": "market/Production",
    "racing_tracks": "racing/tracks",
    "racing_leagues": "racing/leagues",
    "attackmodes_coAttacks": "attackmodes/coAttacks",
    "attackmodes_shipAttacks": "attackmodes/shipAttacks",
}


# ============================================================================
# Task 6.6 — «разрешим, а не идентичен»: набор токенов RU-перевода может
# отличаться от английского оригинала (Task 6.4 ввела [them-gen] там, где в
# EN только [them]; Task 6.5 ввела [is.aux] там, где в EN только [is]), но
# КАЖДЫЙ токен, которого нет в оригинале (т.е. реально добавлен/изменён
# переводчиком), обязан резолвиться против pack.json + verbs.json + список
# алиасов — точно так же, как это делает сам движок в PrepareToken()
# (decompiled/DataHandler.cs:3122). Токены, которые совпадают буквально с
# токеном на том же месте в EN (перенесены как есть, не тронуты
# переводчиком), НЕ перепроверяются на резолвинг: если оригинал сам содержит
# нерезолвящийся токен (см. ниже про [they-obj] и [us-contractHave] —
# реальные баги ДАННЫХ ИГРЫ, не нашего перевода), это не наша ошибка и не
# должно наплодить новых ложных срабатываний на существующих 24861 полях.
# ============================================================================

# Любой текст между [ и ] — ровно как делает сам движок (DataHandler.cs:
# PrepareInflectedString берёт s.Substring(num+1, num2-num-1) без каких-либо
# ограничений на символы). Дальнейшая ASCII-фильтрация (см. _is_token_candidate)
# отсекает случаи, когда квадратные скобки использованы просто как пунктуация
# в самом RU-тексте (например заголовок-ремарка «[Отрывок из профиля...]» или
# «[не замечает]» в conditions.json), а не как игровой токен — токены движка
# всегда состоят из ASCII-идентификаторов (алиасы/категории/ключи глаголов),
# кириллицы или пробельного текста внутри них не бывает.
TOKEN_RE = re.compile(r"\[([^\[\]]+)\]")


# ---------------------------------------------------------------------------
# Обратная сверка (ваниль -> оверлей) на уровне ПОЛЕЙ.
#
# Дыра (аудит QA): forward-проверка в main() идёт только от оверлея к ванили и
# ловит "поле есть, а в игре его нет". Обратного случая -- "запись переведена,
# а конкретное переводимое поле в неё не попало" -- не видел никто: info.json
# держал 33 записи без strTutorialKey, и игрок читал заголовки обучающих задач
# ("Unpause World", "Get Dressed") по-английски, хотя запись считалась
# переведённой.
#
# FIELD_WHITELIST: (категория, поле) -> предикат по английскому значению.
# Поле, которое НЕ является текстом (машинный идентификатор/маркер), переводить
# не нужно; всё, что не перечислено здесь, обязано быть переведено.
# ---------------------------------------------------------------------------
FIELD_WHITELIST = {
    # "$TEMPLATE" -- маркер "имя верфи как в шаблоне", не текст для игрока.
    ("ships", "origin"): lambda en: en.strip() == "$TEMPLATE",
    # Коды моделей кораблей (TU-47, ...) -- идентификаторы, их не переводят.
    ("ships", "model"): lambda en: True,
    # strTutorialKey -- машинный ключ этапа обучения (без пробелов); настоящий
    # заголовок ("Unpause World") обязан быть переведён.
    ("info", "strTutorialKey"): lambda en: " " not in en.strip(),
}


def reverse_field_gaps(category, cur, overlay):
    """Ваниль -> оверлей: какие объявленные переводимыми поля потеряны.

    Возвращает список (strName, поле, английское значение). Пустое/пробельное
    английское значение полем не считается -- переводить нечего.
    """
    gaps = []
    for str_name, en_obj in cur.items():
        if not isinstance(en_obj, dict):
            continue
        if str_name.startswith("_"):
            continue   # служебные записи (dev-заглушки вида _Placeholder)
        ru_obj = overlay.get(str_name)
        for field in TRANSLATABLE:
            en_val = en_obj.get(field)
            if not isinstance(en_val, str) or not en_val.strip():
                continue
            predicate = FIELD_WHITELIST.get((category, field))
            if predicate is not None and predicate(en_val):
                continue
            ru_val = ru_obj.get(field) if isinstance(ru_obj, dict) else None
            if isinstance(ru_val, str) and ru_val.strip():
                continue
            gaps.append((str_name, field, en_val))
    return gaps


def _is_token_candidate(content):
    """True если содержимое скобок ВООБЩЕ может быть игровым токеном (ASCII-
    идентификаторного вида), а не просто декоративными квадратными скобками
    вокруг обычного RU-текста (см. TOKEN_RE).

    Исключение — @-сахар: "[us@у]" состоит из ASCII-алиаса И кириллического
    предлога, поэтому проверка "все символы < 128" отбрасывала его как
    декоративные скобки, и такой токен вообще не доходил до token_check().
    Условие «алиас известен движку» обязательно: иначе "[user@games]" в
    ремарке стал бы токеном и дал бы ложную ошибку."""
    if TS.is_ascii_token(content):
        return True
    spec = TS.parse_token(content, aliases=ALIASES)
    return bool(spec is not None and spec.has_preposition and spec.alias_known)


# Функциональные литералы из PrepareToken() (decompiled/DataHandler.cs:3146-3211)
# — НЕ переводимый текст, служебные токены, которые движок обрабатывает
# по имени напрямую (не через алиасы/категории/verbs.json). Плюс [DOCKID] —
# отдельный механизм (Ostranauts.ShipGUIs.MFD/MFDComms.cs делает буквальный
# string.Replace("[DOCKID]", ...) вне PrepareInflectedString вообще), но с
# точки зрения переводчика это такой же "не трогать" токен.
FUNCTIONAL_LITERALS = {
    "regID", "shipfriendly", "captain", "data", "txt1", "itm", "x",
    "object", "purple", "prereq0", "firstname", "fullname", "shipname",
    "surname", "age", "homeworld", "custom", "DOCKID",
}


def _load_json_lenient(path):
    raw = io.open(path, encoding="utf-8-sig").read()
    raw = re.sub(r"//[^\n]*", "", raw)  # data/tokens/verbs.json содержит // комментарии
    return json.loads(raw, strict=False)


def _load_game_token_defs():
    """Читает decompiled/DataHandler.cs:UnpackTokens()'s источники напрямую из
    текущих данных игры (data/tokens/{aliases,verbs}.json) — тот же приём,
    что CUR_DATA уже использует для сирот/orphan-проверки, так что наш
    Python-валидатор проверяет то же самое множество алиасов/EN-ключей
    глаголов, что видит реальный движок в PrepareToken(), а не
    захардкоженный список, рассинхронизирующийся с патчами игры."""
    aliases = set()
    en_verb_keys = set()
    tokens_dir = os.path.join(CUR_DATA, "tokens")
    try:
        data = _load_json_lenient(os.path.join(tokens_dir, "aliases.json"))
        for entry in data:
            if isinstance(entry, dict) and entry.get("type") == "aliases":
                aliases.update(entry.get("tokens") or [])
    except Exception as e:
        print("ПРЕДУПРЕЖДЕНИЕ: не удалось прочитать data/tokens/aliases.json (%s) "
              "— используем запасной список алиасов" % e)
        aliases.update({"us", "them", "3rd", "racing_icon"})
    try:
        data = _load_json_lenient(os.path.join(tokens_dir, "verbs.json"))
        for entry in data:
            if isinstance(entry, dict) and entry.get("type") == "verbs":
                for pair in entry.get("tokens2") or []:
                    if pair:
                        en_verb_keys.add(pair[0])
    except Exception as e:
        print("ПРЕДУПРЕЖДЕНИЕ: не удалось прочитать data/tokens/verbs.json (%s) "
              "— проверка English-fallback ключей глаголов будет неполной" % e)
    return aliases, en_verb_keys


def _load_pack_categories():
    """pack.json's pronounCategories (Task 6.1/6.4) — это множество, которое
    Patches.UnpackTokensPostfix реально регистрирует в DataHandler.categories
    в рантайме (и оно уже является суперсетом ванильных grammar.json-категорий
    subj/pos/obj/reflexive/contractIs/contractHas/contractWill/contractWould,
    см. langs/ru/pack.json), плюс новая "gen" из Task 6.4."""
    pack_path = os.path.join(ROOT, "langs", "ru", "pack.json")
    pack = json.loads(io.open(pack_path, encoding="utf-8-sig").read())
    cats = set((pack.get("pronounCategories") or {}).keys())
    # Падежи (nom/gen/dat/acc/ins/prep) объявлены отдельной секцией "cases";
    # Patches.cs регистрирует их как категории токенов, поэтому [us-acc],
    # [them-ins] и подобные -- валидные токены. Без этого union проверка
    # объявляла их нераспознанными (тысячи ложных ошибок, найденных при
    # починке пути к игре).
    cats |= set(pack.get("cases") or [])
    return cats


def _load_ru_verb_keys():
    verbs_path = os.path.join(ROOT, "langs", "ru", "verbs.json")
    # BOM в verbs.json: читаем через utf-8-sig, иначе json.loads падает
    verbs = json.loads(io.open(verbs_path, encoding="utf-8-sig").read())
    return {k for k in verbs.keys() if not k.startswith("_")}


ALIASES, EN_VERB_KEYS = _load_game_token_defs()
CATEGORIES = _load_pack_categories()
RU_VERB_KEYS = _load_ru_verb_keys()


def _classify_part(part):
    """Возвращает один из: 'alias', 'category', 'verb_ru', 'verb_en_only',
    'functional', или None если часть токена (после split('-')) не резолвится
    ни во что известное движку."""
    # Пометка вида/наклонения "[us-buys@pf]", "[us-goes@imp]": движок снимает её
    # в VerbModifiers.SplitKey ДО поиска парадигмы, поэтому для проверки части
    # токена её надо отбросить -- иначе рабочий синтаксис объявляется опечаткой
    # (проверено рендером: "[us-buys@pf]" -> «купят всё золото»).
    if "@" in part:
        stem, mod = part.split("@", 1)
        if mod in ("pf", "ipf", "imp"):
            part = stem
    if part in ALIASES:
        return "alias"
    if part in CATEGORIES:
        return "category"
    if part in FUNCTIONAL_LITERALS:
        return "functional"
    if part in RU_VERB_KEYS:
        return "verb_ru"
    if part in EN_VERB_KEYS:
        return "verb_en_only"
    return None


def token_check(ru_val, en_val):
    """Task 6.6 core: возвращает (errors, warnings) — списки строк с
    причинами. Токен, буквально совпадающий с токеном на EN-стороне,
    пропускается (см. модульный docstring выше про [they-obj] /
    [us-contractHave] — унаследованные баги ДАННЫХ ИГРЫ, не нашего перевода).
    Токен, которого нет в EN (переводчик добавил/изменил его — например Task
    6.4's [them-gen], Task 6.5's [is.aux]), обязан резолвиться:
      - хотя бы одна '-'-часть матчит category/functional/verb_ru, ИЛИ
      - хотя бы одна часть матчит verb_en_only (резолвится, но упадёт в
        английский fallback в рантайме — VerbPrefix в Patches.cs, WARNING,
        не ERROR), ИЛИ
      - токен из ОДНОЙ части и эта часть — alias (голый '[them]').
    Для @-сахара ('[us@у]', '[them@с]', '[3rd@из-за]') действует отдельное
    правило: дефисного разбора тут нет вовсе, падеж выводится из pack.json ->
    "prepCases" (см. tools/token_spec.py и PrepositionCase.cs). Предлог из
    таблицы = падеж детерминирован, ошибки нет; предлога нет в таблице — ERROR
    «неизвестный предлог @X в токене» (раньше такое сообщалось бы как
    «неизвестный алиас us@у», что уводило переводчика не туда).
    Иначе — ERROR (ни alias, ни category, ни verb, ни functional-литерал не
    матчат ни одну часть токена — движок оставит битые квадратные скобки
    видимыми в UI, см. PrepareInflectedString's "token made without output").
    """
    errors = []
    warnings = []

    en_tokens_raw = set(m for m in TOKEN_RE.findall(en_val) if _is_token_candidate(m))

    for content in TOKEN_RE.findall(ru_val):
        if not _is_token_candidate(content):
            continue  # декоративные скобки вокруг обычного RU-текста, не токен
        if content in en_tokens_raw:
            continue  # не тронуто переводчиком — унаследованная проблема EN, не наша

        # @-сахар ("[us@у]", "[them@с]", "[3rd@из-за]"): падеж выводится из
        # таблицы prepCases, а НЕ из "-", поэтому дефисный разбор к нему не
        # применяется — иначе "us@у" выглядел бы неизвестным алиасом.
        spec = TS.parse_token(content, aliases=ALIASES)
        if spec is not None and spec.has_preposition:
            if not spec.case_known:
                errors.append(
                    "неизвестный предлог @%s в токене '[%s]': его нет в prepCases "
                    "(langs/ru/pack.json), поэтому падеж не определится и слово получит "
                    "именительный. Добавь предлог в prepCases или напиши падеж явно "
                    "('[%s-gen]' и т.п.)"
                    % (spec.preposition, content, spec.alias))
            continue  # предлог известен -> падеж детерминирован, ошибки нет

        parts = content.split("-")
        kinds = [_classify_part(p) for p in parts]

        if len(parts) == 1 and kinds[0] == "alias":
            continue  # голый '[them]'/'[us]'/'[3rd]'/'[racing_icon]'
        if any(k in ("category", "functional", "verb_ru") for k in kinds):
            continue  # резолвится полноценно (с RU-парадигмой, если это глагол)
        if any(k == "verb_en_only" for k in kinds):
            warnings.append(
                "[%s] — ключ глагола есть в EN (%s), но нет RU-парадигмы в verbs.json: "
                "в игре останется английский текст (fallback), не ошибка"
                % (content, [p for p, k in zip(parts, kinds) if k == "verb_en_only"]))
            continue

        errors.append(
            "токен '[%s]' не резолвится ни против алиасов (%s), ни против pack.json "
            "pronounCategories, ни против verbs.json/списка EN-глаголов, и отсутствует "
            "в EN-оригинале — похоже на опечатку" % (content, sorted(ALIASES)))

    return errors, warnings


def validate_fields(ru_val, en_val):
    """Заменяет старую import_old_translation.validate() для целей этого
    скрипта: плейсхолдеры/разметка проверяются РОВНО как раньше (сравнение
    множеств RU vs EN, без изменений — вне периметра Task 6.6), а проверка
    токенов — новой token_check() логикой вместо старого «множества токенов
    должны совпадать буквально». Возвращает (errors, warnings) — списки строк."""
    errors = []
    warnings = []

    if isinstance(ru_val, list) or isinstance(en_val, list):
        if not isinstance(ru_val, list) or not isinstance(en_val, list):
            errors.append("несовпадение типов: en=%s ru=%s" % (type(en_val).__name__, type(ru_val).__name__))
            return errors, warnings
        if len(ru_val) != len(en_val):
            errors.append("разная длина списков: en=%d ru=%d" % (len(en_val), len(ru_val)))
            return errors, warnings
        for idx, (ru_elem, en_elem) in enumerate(zip(ru_val, en_val)):
            if ru_elem is None and en_elem is None:
                continue
            if ru_elem is None or en_elem is None:
                errors.append("[%d] одно из значений null" % idx)
                continue
            e, w = validate_fields(str(ru_elem), str(en_elem))
            errors.extend(["[%d] %s" % (idx, msg) for msg in e])
            warnings.extend(["[%d] %s" % (idx, msg) for msg in w])
        return errors, warnings

    tok_errors, tok_warnings = token_check(ru_val, en_val)
    errors.extend(tok_errors)
    warnings.extend(tok_warnings)

    ru_ph = sorted(PLACEHOLDER_RE.findall(ru_val))
    en_ph = sorted(PLACEHOLDER_RE.findall(en_val))
    if ru_ph != en_ph:
        errors.append("плейсхолдеры разошлись: en=%s ru=%s" % (en_ph, ru_ph))

    ru_tags = sorted(TAG_RE.findall(ru_val))
    en_tags = sorted(TAG_RE.findall(en_val))
    if ru_tags != en_tags:
        errors.append("разметка разошлась: en=%s ru=%s" % (en_tags, ru_tags))

    if not ru_val.strip():
        errors.append("пустой перевод")

    return errors, warnings


# ============================================================================
# environments.json — отдельный, не табличный формат:
#   { "entityNames": { "<EN имя объекта>": "<RU имя>" } }
# Плагин (EnvironmentOverlay.cs) проходит по DataHandler.dictEnvironmentMaps ->
# карта.aEntities[] и меняет strName по ТОЧНОМУ совпадению с ключом. Поэтому
# проверяем не id объекта (у environment-объектов его нет), а существование
# самого английского имени среди текущих данных игры: если игра переименовала
# объект, ключ перестаёт совпадать и перевод молча не применяется.
# ============================================================================
# Файлы, которые плагин применяет своим слоем, а не общим оверлеем по
# pack.json -> overlay.categoryToField: у них другой формат, и общий
# валидатор к ним неприменим.
CODE_APPLIED = {"environments", "clone_overlay"}

GAME_ENV_DIR = os.path.join(CUR_DATA, "blueprints", "environments")
LATIN_RE = re.compile(r"[A-Za-z]")


def game_environment_names():
    names = set()
    if not os.path.isdir(GAME_ENV_DIR):
        return names
    for fn in sorted(os.listdir(GAME_ENV_DIR)):
        if not fn.endswith(".json"):
            continue
        try:
            data = _load_json_lenient(os.path.join(GAME_ENV_DIR, fn))
        except Exception as exc:  # noqa: BLE001
            print("  ОШИБКА: не читается %s: %s" % (fn, exc))
            continue
        items = data if isinstance(data, list) else list(data.values())
        for item in items:
            if not isinstance(item, dict):
                continue
            for ent in item.get("aEntities") or []:
                if isinstance(ent, dict) and isinstance(ent.get("strName"), str):
                    names.add(ent["strName"])
    return names


def validate_environments():
    path = os.path.join(RU_DATA, "environments.json")
    if not os.path.exists(path):
        return 0, 0
    errors = 0
    warnings = 0
    try:
        doc = json.loads(io.open(path, encoding="utf-8-sig").read(), strict=False)
    except Exception as exc:  # noqa: BLE001
        print("=== environments: ОШИБКА разбора JSON: %s" % exc)
        return 1, 0
    table = doc.get("entityNames")
    print("=== environments: %d имён в оверлее ===" % (len(table) if isinstance(table, dict) else 0))
    if not isinstance(table, dict):
        print("  ОШИБКА: нет секции entityNames")
        return 1, 0

    known = game_environment_names()
    for en, ru in sorted(table.items()):
        if en not in known:
            print("  ОШИБКА: ключ '%s' — такого объекта в environment-картах игры нет" % en)
            errors += 1
            continue
        if not isinstance(ru, str) or not ru.strip():
            print("  ОШИБКА: '%s' — пустой перевод" % en)
            errors += 1
            continue
        if LATIN_RE.search(ru):
            print("  ОШИБКА: '%s' — в переводе латиница: %s" % (en, ru))
            errors += 1
        if "[" in ru or "]" in ru:
            print("  ОШИБКА: '%s' — токен в имени объекта: %s" % (en, ru))
            errors += 1
        if ru.strip() == en.strip():
            print("  ПРЕДУПРЕЖДЕНИЕ: '%s' — перевод совпадает с оригиналом" % en)
            warnings += 1

    missed = sorted(known - set(table))
    if missed:
        print("  ПРЕДУПРЕЖДЕНИЕ: без перевода %d имён: %s" % (len(missed), ", ".join(missed[:10])))
        warnings += 1
    return errors, warnings


def main():
    if not os.path.isdir(RU_DATA):
        print("нет langs/ru/data — нечего проверять")
        return 0

    # Проверяем только те файлы, которые плагин реально применяет: карта
    # pack.json -> overlay.categoryToField (плюс simple-категории, сливаемые в
    # те же словари). Промежуточные файлы конвейера (interactions_translated,
    # retry_queue, test_*, tutorial_objectives) и наши собственные (glossary,
    # credits) в игру не попадают, и сироты в них -- не дефекты поставки.
    pack_cfg = json.loads(io.open(os.path.join(ROOT, "langs", "ru", "pack.json"), encoding="utf-8-sig").read())
    c2f = (pack_cfg.get("overlay") or {}).get("categoryToField") or {}
    applied = {c.replace("/", "_") for c in c2f}
    applied |= {output_category_for(s).replace("/", "_") for s in SIMPLE_SCHEMAS}

    errors = 0
    warnings = 0
    gap_by_category = {}
    for fn in sorted(os.listdir(RU_DATA)):
        if not fn.endswith(".json"):
            continue
        category = fn[:-5]
        if category in CODE_APPLIED:
            # Формат не табличный, проверяется отдельной функцией (см. ниже):
            # environments — EnvironmentOverlay.cs, clone_overlay — CloneOverlay.
            continue
        if applied and category not in applied:
            print("=== %s: не применяется сборкой, пропущен ===" % category)
            continue
        overlay = json.loads(io.open(os.path.join(RU_DATA, fn), encoding="utf-8-sig").read())
        real_category = FILENAME_TO_CATEGORY.get(category, category)
        cur = load_category(CUR_DATA, real_category)
        for simple_cat in MERGE_SOURCES.get(real_category, []):
            cur.update(load_simple_category(CUR_DATA, simple_cat))
        print("=== %s: %d записей в оверлее ===" % (category, len(overlay)))

        for str_name, fields in overlay.items():
            if str_name not in cur:
                print("  ОШИБКА: сирота '%s' — отсутствует в текущих данных игры" % str_name)
                errors += 1
                continue
            cur_obj = cur[str_name]
            for field, ru_val in fields.items():
                if field not in TRANSLATABLE:
                    print("  ОШИБКА: '%s'.%s — поле не в списке переводимых" % (str_name, field))
                    errors += 1
                    continue
                en_val = cur_obj.get(field)
                if en_val is None:
                    print("  ОШИБКА: '%s'.%s — поля нет в текущих данных игры" % (str_name, field))
                    errors += 1
                    continue
                field_errors, field_warnings = validate_fields(ru_val, en_val)
                for reason in field_errors:
                    print("  ОШИБКА: '%s'.%s — %s" % (str_name, field, reason))
                    errors += 1
                for reason in field_warnings:
                    print("  ПРЕДУПРЕЖДЕНИЕ: '%s'.%s — %s" % (str_name, field, reason))
                    warnings += 1
                if field_errors:
                    continue
                if isinstance(ru_val, str) and isinstance(en_val, str) and ru_val.strip() == en_val.strip() and len(en_val.strip()) > 3:
                    warnings += 1

        # Обратная сверка: что игра требует перевести, а оверлей потерял.
        gaps = reverse_field_gaps(category, cur, overlay)
        if gaps:
            gap_by_category[category] = len(gaps)
            by_field = {}
            for _name, _field, _en in gaps:
                by_field[_field] = by_field.get(_field, 0) + 1
            print("  ПОТЕРЯННЫЕ ПОЛЯ: %d (%s)" % (
                len(gaps), ", ".join("%s: %d" % (f, n) for f, n in
                                     sorted(by_field.items(), key=lambda kv: -kv[1]))))
            for _name, _field, _en in gaps[:5]:
                print("    '%s'.%s -- в ванили '%s'" % (_name, _field, _en.strip()[:48]))
            if len(gaps) > 5:
                print("    ... и ещё %d" % (len(gaps) - 5))
            errors += len(gaps)

    env_errors, env_warnings = validate_environments()
    errors += env_errors
    warnings += env_warnings

    total_gaps = sum(gap_by_category.values())
    print("пропущенных полей: %d (%s)" % (
        total_gaps,
        ", ".join("%s: %d" % (c, n) for c, n in sorted(gap_by_category.items(), key=lambda kv: -kv[1]))
        or "нет"))
    print("итого: ошибок %d, предупреждений %d" % (errors, warnings))
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())

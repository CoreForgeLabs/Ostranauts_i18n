# -*- coding: utf-8 -*-
"""Проверка словаря токенов против данных игры: что игра реально эмитит + наши грамматические теги."""
import io, json, os, re, sys, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from import_old_translation import load_category, CUR_DATA
# Единый разбор токена (@-сахар "[us@у]" / старый "[us-gen]") — tools/token_spec.py.
# Предлоги -- известная лексика: они приходят данными из pack.json -> prepCases
# (как PrepositionCase.FromDefinitions в движке), а не зашиты списком в коде.
import token_spec as TS
# Путь выводится из расположения файла, а не зашит абсолютным (тот же приём,
# что в validate_content_overlay/grammar_verify): иначе запуск из копии дерева
# молча проверял бы данные главной рабочей копии.
BASE = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "langs", "ru")
PACK = json.loads(io.open(os.path.join(BASE, "pack.json"), encoding="utf-8-sig").read())
VERBS = json.loads(io.open(os.path.join(BASE, "verbs.json"), encoding="utf-8-sig").read())
cases = set(PACK.get("cases") or [])
pron = set((PACK.get("pronounCategories") or {}).keys())
alias = {"us", "them", "3rd", "they", "it"}
TOK = re.compile(r"\[([^\[\]]{1,40})\]")
PREPS = dict(TS.PREP_CASES)      # известная лексика @-сахара: {"у": "gen", ...}
def suffix(t):
    return t.split("-", 1)[1] if "-" in t else ""
# 1) какие суффиксы эмитит сама игра
game_suffix = set()
# Алиасы, которые игра реально пишет в своих данных: [<алиас>-<суффикс>].
# Нужны для проверки 5: опечатка в алиасе ("themm-obj") не даёт ошибки в игре --
# движок просто не находит алиас в entityMap, и токен остаётся текстом в предложении.
game_aliases = set()
cats = [c for c in (PACK.get("overlay") or {}).get("categoryToField") or {}]
for c in cats:
    try: d = load_category(CUR_DATA, c)
    except Exception: continue
    for rid, fields in d.items():
        if not isinstance(fields, dict): continue
        for v in fields.values():
            if not isinstance(v, str): continue
            for t in TOK.findall(v):
                spec = TS.parse_token(t, aliases=alias)
                if spec is not None and spec.has_preposition:
                    # "[us@у]": падеж берётся из prepCases, суффикса у такого
                    # токена нет -- в набор суффиксов игры ему нельзя.
                    continue
                if t.split("-")[0] in alias: game_suffix.add(suffix(t))
                if "-" in t and t.split("-")[0].isalpha():
                    game_aliases.add(t.split("-")[0])
allowed = game_suffix | cases | pron | set(VERBS)
print("суффиксов из данных игры:", len(game_suffix), sorted(game_suffix)[:12])
print("наших грамматических:", sorted({s for s in pron} | cases - game_suffix)[:14])
# 2) что используем мы
bad = collections.defaultdict(list); used = collections.Counter()
bad_note = {}; prep_used = collections.Counter()
# 3) данные глаголов: поле "past" движок не читает (GRAMMAR_RULES.md 4.1).
# Прошедшее время задаётся отдельным ключом (was/had) + [X-ends]/[X-endsrefl],
# поэтому "past" в verbs.json -- мёртвые данные: без этой проверки прошедшее
# время молча не применится, и никто не заметит.
for _key, _vf in (VERBS or {}).items():
    if isinstance(_vf, dict) and ("past" in _vf or "Past" in _vf):
        bad["past-field:" + _key].append("verbs.json")
        bad_note["past-field:" + _key] = ("поле past не читается движком; "
                                          "прошедшее время -- ключ was/had + [X-ends]")
for root, _, files in os.walk(os.path.join(BASE, "data")):
    for f in files:
        if not f.endswith(".json"): continue
        try: d = json.loads(io.open(os.path.join(root, f), encoding="utf-8-sig").read())
        except Exception: continue
        def walk(o):
            if isinstance(o, dict):
                for v in o.values(): walk(v)
            elif isinstance(o, str):
                for t in TOK.findall(o):
                    used[t] += 1
                    if "|" in t:
                        variants = t.split("|")[1:]
                        if any(re.search(r"[A-Za-z]", v) for v in variants):
                            bad["latin-in-pipe:" + t].append(f)
                    if t in VERBS or t.startswith(("is.", "has.", "was")): continue
                    # @-сахар ("[us@у]", "[them@с]", "[3rd@из-за]"): падеж
                    # детерминирован предлогом из prepCases, дефисного суффикса
                    # у токена нет -- это НЕ аномалия. Аномалия только предлог,
                    # которого в таблице нет (тогда падеж не выведется).
                    spec = TS.parse_token(t, aliases=alias)
                    if spec is not None and spec.has_preposition:
                        prep_used[t] += 1
                        if spec.case is None:
                            bad_note[t] = "неизвестный предлог @%s в токене" % spec.preposition
                            bad[t].append(f)
                        continue
                    if t.split("-")[0] not in alias: continue
                    if "-custom-" in t: continue
                    s = suffix(t)
                    if s and s not in allowed: bad[t].append(f)
        walk(d)
if prep_used:
    print("@-сахар (предлог сам задаёт падеж из prepCases):", len(prep_used),
          "токенов; предлогов в таблице:", len(PREPS))
# 4) Парадигма глагола. Токен, который игра знает как глагол, обязан иметь
# парадигму в verbs.json: иначе движок оставит в предложении английскую форму
# и напишет «no RU paradigm for verb» только в лог -- игрок увидит «[us] extols ...».
GV = os.path.join(CUR_DATA, "tokens", "verbs.json")
game_verbs = set()
if os.path.isfile(GV):
    _raw = io.open(GV, encoding="utf-8-sig", errors="ignore").read()
    _body = "\n".join(l for l in _raw.splitlines() if not l.strip().startswith("//"))
    game_verbs = set(re.findall(r'\["([^"]+)"', _body))
verb_gap = sorted(t for t in used if t in game_verbs and t not in VERBS)
for t in verb_gap:
    bad["verb-no-paradigm:" + t].append("verbs.json")
    bad_note["verb-no-paradigm:" + t] = "глагол игры без русской парадигмы"
print("глаголов игры:", len(game_verbs), "| без парадигмы:", len(verb_gap))

# 5) Опечатка в алиасе. Движок ищет алиас в GrammarUtils.entityMap, который
# строится из data/tokens/aliases.json; неизвестный алиас не даёт ни ошибки, ни
# лога -- "[themm-gen]" просто остаётся в тексте на экране игрока.
vanilla_aliases = set()
_ALIASES_JSON = os.path.join(CUR_DATA, "tokens", "aliases.json")
if os.path.isfile(_ALIASES_JSON):
    try:
        for _blk in json.loads(io.open(_ALIASES_JSON, encoding="utf-8-sig").read()):
            for _a in _blk.get("tokens") or []:
                if isinstance(_a, str):
                    vanilla_aliases.add(_a)
    except Exception as e:
        print("aliases.json не разобран, проверка опечаток алиасов пропущена:", e)
known_aliases = vanilla_aliases | game_aliases
alias_typos = []
for t in used:
    if "-" not in t:
        continue
    a = t.split("-")[0]
    if not a.isalpha():
        continue
    if a in known_aliases or a in VERBS or t.startswith(("is.", "has.", "was")):
        continue
    alias_typos.append(t)
    bad["alias-typo:" + t].append("langs/ru/data")
    bad_note["alias-typo:" + t] = ("алиаса '%s' нет ни в tokens/aliases.json, ни в данных игры -- "
                                   "опечатка; движок оставит токен как текст" % a)
print("алиасов игры:", len(vanilla_aliases), sorted(vanilla_aliases),
      "| плюс из её текстов:", len(game_aliases - vanilla_aliases),
      sorted(game_aliases - vanilla_aliases)[:6])
print("опечаток в алиасах:", len(alias_typos))

# 6) Склейка "[<алиас>-<глагол>]": лицо глагола движок выводит ТОЛЬКО из трёх
# алиасов (Patches.cs, метод FusedVerbAlias(TokenData): "us" -> 2-е лицо,
# "them"/"3rd" -> 3-е лицо по роду владельца). Для остальных алиасов (например racing_icon-ends)
# форма берётся по лицу ПРЕДЫДУЩЕГО субъекта -- это лотерея, поэтому warning.
FUSED_OK = {"us", "them", "3rd"}
fused_risky = []
for t, cnt_ in used.items():
    if "-" not in t:
        continue
    a, _sep, suf = t.partition("-")
    if suf not in VERBS or a in FUSED_OK:
        continue
    # "ends"/"endsadj"/"endsrefl" есть и в verbs.json (глагол "ends" -- «завершает»),
    # и в категориях пака как окончание прошедшего времени. Победитель зависит от
    # того, как движок разобрал токен: [racing_icon-ends] -- это окончание ("был...
    # трезв"), лицо для него не нужно, поэтому предупреждение было ложным.
    if suf in cases or suf in pron:
        continue
    fused_risky.append(t)
    print("  ПРЕДУПРЕЖДЕНИЕ: склейка [%s] с алиасом '%s' -- лицо не выводится, "
          "форма пойдёт по лицу предыдущего субъекта (%d шт.)" % (t, a, cnt_))
print("рискованных склеек [<алиас>-глагол]:", len(fused_risky))

# 7) КИРИЛЛИЦА ВНУТРИ ТОКЕНА. Движок такой токен не распознаёт (он не алиас, не
# категория и не ключ verbs.json) и печатает содержимое БУКВАЛЬНО, без согласования
# по роду и лицу: именно так в игре выходило «Ванесса Васкуез успокаивает вы
# логикой» из шаблона «[us] [успокаивает] [them] логикой.». Проверка жёсткая:
# дефектный токен не должен попадать в поставку. Исключения -- не токены, а
# литеральные скобки в тексте: UI-строки strings.json, custom-токены с '|',
# @-сахар предлогов ("[us@у]").
CYR_TOKEN_WHITELIST = {
    "Открепить", "Закрепить",
    " Нажмите в любом месте, чтобы продолжить ",
}
cyr_tokens = collections.defaultdict(list)
import glob as _glob


def _strings(o):
    """Все строковые значения JSON: скобки JSON-синтаксиса не должны попадать в разбор."""
    if isinstance(o, dict):
        for v in o.values():
            for s in _strings(v):
                yield s
    elif isinstance(o, list):
        for v in o:
            for s in _strings(v):
                yield s
    elif isinstance(o, str):
        yield o


for _p in sorted(_glob.glob(os.path.join(BASE, "data", "*.json"))) + [os.path.join(BASE, "strings.json")]:
    try:
        _doc = json.loads(io.open(_p, encoding="utf-8-sig").read(), strict=False)
    except Exception:
        continue
    for _txt in _strings(_doc):
      for _m in TOK.finditer(_txt):
        _t = _m.group(1)
        if not re.search(r"[а-яёА-ЯЁ]", _t):
            continue
        if "|" in _t or "@" in _t or _t in CYR_TOKEN_WHITELIST:
            continue
        if _t.startswith(("us-custom", "them-custom", "3rd-custom")):
            continue
        cyr_tokens[os.path.basename(_p)].append(_t)
        bad["cyr-token:" + _t].append(os.path.basename(_p))
        bad_note["cyr-token:" + _t] = ("русский текст внутри токена: движок напечатает его "
                                       "буквально, без лица и падежа")
_cyr_total = sum(len(v) for v in cyr_tokens.values())
print("кириллических токенов:", _cyr_total,
      {k: len(v) for k, v in cyr_tokens.items()} if _cyr_total else "")
print("\nаномалий:", len(bad))
for t, fs_ in sorted(bad.items(), key=lambda kv: -used[kv[0]])[:15]:
    note = bad_note.get(t)
    print("   %-24s %4d  %s%s" % (t, used[t], sorted(set(fs_))[:2],
                                  ("   <- " + note) if note else ""))
sys.exit(1 if bad else 0)

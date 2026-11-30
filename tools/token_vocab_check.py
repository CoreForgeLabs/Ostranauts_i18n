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
print("\nаномалий:", len(bad))
for t, fs_ in sorted(bad.items(), key=lambda kv: -used[kv[0]])[:15]:
    note = bad_note.get(t)
    print("   %-24s %4d  %s%s" % (t, used[t], sorted(set(fs_))[:2],
                                  ("   <- " + note) if note else ""))
sys.exit(1 if bad else 0)

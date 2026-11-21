# -*- coding: utf-8 -*-
"""Проверка словаря токенов против данных игры: что игра реально эмитит + наши грамматические теги."""
import io, json, os, re, sys, collections
sys.path.insert(0, r"F:\DEV2\ostra_i18n\tools")
from import_old_translation import load_category, CUR_DATA
BASE = r"F:\DEV2\ostra_i18n\langs\ru"
PACK = json.loads(io.open(os.path.join(BASE, "pack.json"), encoding="utf-8-sig").read())
VERBS = json.loads(io.open(os.path.join(BASE, "verbs.json"), encoding="utf-8-sig").read())
cases = set(PACK.get("cases") or [])
pron = set((PACK.get("pronounCategories") or {}).keys())
alias = {"us", "them", "3rd", "they", "it"}
TOK = re.compile(r"\[([^\[\]]{1,40})\]")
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
                if t.split("-")[0] in alias: game_suffix.add(suffix(t))
allowed = game_suffix | cases | pron | set(VERBS)
print("суффиксов из данных игры:", len(game_suffix), sorted(game_suffix)[:12])
print("наших грамматических:", sorted({s for s in pron} | cases - game_suffix)[:14])
# 2) что используем мы
bad = collections.defaultdict(list); used = collections.Counter()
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
                    if t.split("-")[0] not in alias: continue
                    if "-custom-" in t: continue
                    s = suffix(t)
                    if s and s not in allowed: bad[t].append(f)
        walk(d)
print("\nаномалий:", len(bad))
for t, fs_ in sorted(bad.items(), key=lambda kv: -used[kv[0]])[:15]:
    print("   %-24s %4d  %s" % (t, used[t], sorted(set(fs_))[:2]))
sys.exit(1 if bad else 0)

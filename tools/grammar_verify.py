# -*- coding: utf-8 -*-
"""Независимая проверка трёх грамматических классов по всем категориям оверлея.
Использование: python tools/grammar_verify.py [--tsv]
Считает: A) финитная форма после [is]; B) причастие без родового окончания;
C) предлог + голое подлежащее без падежа. Код возврата 1, если A или B > 0.
"""
import io, json, os, re, sys, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from import_old_translation import load_category, CUR_DATA
# Единый разбор токена (@-сахар "[us@у]" / старый "[us-gen]") — tools/token_spec.py.
import token_spec as TS

BASE = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "langs", "ru")
PACK = json.loads(io.open(os.path.join(BASE, "pack.json"), encoding="utf-8-sig").read())
# Подлежащее — [us]/[them]/[3rd] с необязательным суффиксом. Суффикс бывает
# двух видов: старый "-cat" ("[us-gen]", "[us-obj]") и @-сахар с предлогом
# ("[us@у]", "[3rd@из-за]"): падеж у него уже выведен из prepCases, поэтому
# для классов A/B это такое же полноценное подлежащее, как [us-gen], и
# финитная форма/причастие после [is] должны проверяться так же.
SUBJ = r"(?:us|them|3rd)(?:-[a-z]+|@[^]]+)?"
A = re.compile(r"\[" + SUBJ + r"\] \[is\] ([а-яё]{3,24}(?:ет|ит|ёт|ут|ют|ат|ят))(?![\w-])")
A_SKIP_NEXT = re.compile(r"^\[(?:us|them|3rd)-ends")
B = re.compile(r"\[" + SUBJ + r"\] \[is\] ([а-яё]{3,20}(?:ен|ан|ян|т))(?:[\.\,\;\:\!\?]|$)")
CASE_OF = {"у": "gen", "от": "gen", "для": "gen", "без": "gen", "из": "gen", "до": "gen",
           "около": "gen", "после": "gen", "кроме": "gen", "против": "gen",
           "к": "dat", "по": "dat", "благодаря": "dat", "согласно": "dat",
           "с": "ins", "со": "ins", "над": "ins", "перед": "ins", "между": "ins",
           "о": "prep", "об": "prep", "при": "prep",
           "в": "prep?", "на": "prep?", "за": "ins?", "под": "ins?"}
# Класс C: предлог, который стоит в тексте ОТДЕЛЬНО, перед ГОЛЫМ [us]/[them]/[3rd]
# (именительный) — «с [3rd]» даст «с он». @-токен сюда попадать не должен: у
# "[us@у]" предлог уже внутри токена, падеж выведен из prepCases, и это
# корректно. Поэтому lookbehind запрещает предшествующий "@" (предлог внутри
# скобок), а ниже дополнительно отбрасываются совпадения, попавшие в диапазон
# [...]-токена (см. _inside_token).
C = re.compile(r"(?<![А-Яа-яЁё@-])(" + "|".join(sorted(CASE_OF, key=len, reverse=True)) + r")\s+\[(?:us|them|3rd)(?![a-z-@])\]")
BRACKET_RE = re.compile(r"\[[^\[\]]*\]")


def _inside_token(value, pos):
    """True если позиция pos лежит внутри [...] — то есть это предлог @-сахара,
    а не отдельное слово текста."""
    for m in BRACKET_RE.finditer(value):
        if m.start() <= pos < m.end():
            return True
    return False
NOUN_OK = {"фанат", "фанатка"}   # именная часть сказуемого
# Категории вида "market/Production", "racing/tracks": файл на диске называется
# через подчёркивание (market_Production.json) -- так же делает ContentOverlay.cs:227.
def _fname(c):
    return c.replace("/", "_")


cats = [c for c in (PACK.get("overlay") or {}).get("categoryToField") or {}
        if os.path.exists(os.path.join(BASE, "data", _fname(c) + ".json"))]
hits = {"A": [], "B": [], "C": []}
for cat in cats:
    ru = json.loads(io.open(os.path.join(BASE, "data", _fname(cat) + ".json"), encoding="utf-8-sig").read())
    for rid, fields in ru.items():
        if not isinstance(fields, dict):
            continue
        for f, v in fields.items():
            if not isinstance(v, str):
                continue
            for m in A.finditer(v):
                if A_SKIP_NEXT.match(v[m.end():]):
                    continue
                if m.group(1) not in NOUN_OK:
                    hits["A"].append((cat, rid, f, m.group(1), v))
            for m in B.finditer(v):
                if "endsadj" not in v and "ends" not in v:
                    hits["B"].append((cat, rid, f, m.group(1), v))
            at_spans = TS.prep_token_spans(v)   # "[us@у]": предлог уже внутри токена
            for m in C.finditer(v):
                if _inside_token(v, m.start()) or TS.in_spans(m.start(), at_spans):
                    continue        # @-сахар: падеж детерминирован предлогом
                hits["C"].append((cat, rid, f, m.group(1), CASE_OF[m.group(1)], v))
if "--tsv" in sys.argv:
    out = os.path.join(BASE, "..", "..", "docs", "qa", "audit", "grammar_verify.tsv")
    with io.open(out, "w", encoding="utf-8", newline="") as fh:
        fh.write("класс\tкатегория\tid\tполе\tслово\tпадеж\tстрока\n")
        for k in ("A", "B", "C"):
            for r in hits[k]:
                fh.write("\t".join([k] + [str(x) for x in r]) + "\n")
    print("подробно:", os.path.abspath(out))
print("категорий проверено: %d, из них с '/' в имени: %d"
      % (len(cats), sum(1 for c in cats if "/" in c)))
print("A финитная форма после [is]: %d" % len(hits["A"]))
print("B причастие без рода:        %d" % len(hits["B"]))
print("C предлог + голое подлежащее: %d  (однозначных %d, спорных в/на/за/под %d)"
      % (len(hits["C"]), sum(1 for r in hits["C"] if not r[4].endswith("?")),
         sum(1 for r in hits["C"] if r[4].endswith("?"))))
for k in ("A", "B"):
    if hits[k]:
        print("\nпримеры %s:" % k)
        for r in hits[k][:3]:
            print("   %s %s.%s -> %s | %s" % (r[0], r[1], r[2], r[3], r[4][:80]))
sys.exit(1 if (hits["A"] or hits["B"]) else 0)

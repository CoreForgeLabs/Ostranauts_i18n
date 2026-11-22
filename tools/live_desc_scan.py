
import json, re, sys
import pymorphy3
M = pymorphy3.MorphAnalyzer()
WORD = re.compile(r"[А-Яа-яЁё][А-Яа-яЁё-]*")
TOKEN_LEFT = re.compile(r"\[[^\]]*\]")
TAG = re.compile(r"<[^>]*>")
LATIN_ALLOWED = {"bartop","mio","blank","adre","gig","nexus","release","tension"}
_P = {}
def parse(w):
    key = w.lower()
    r = _P.get(key)
    if r is None:
        r = M.parse(key)
        _P[key] = r
    return r

PREDICATIVE_ADVERBS = {"родом","женат","женаты","замужем","похож","похожа","похожи"}
def best(w):
    ps = parse(w)
    return ps[0] if ps else None
def has_pos(w, pos, gram=None, n=5):
    for p in parse(w)[:n]:
        if p.tag.POS == pos and (gram is None or gram in str(p.tag)):
            return True
    return False

findings = []
def add(kind, ident, label, text, detail=""):
    findings.append({"kind":kind,"id":ident,"label":label,"text":text,"detail":detail})

cur = None
data = {}
with open(sys.argv[1], encoding="utf-8") as f:
    for line in f:
        line = line.rstrip("\n")
        if line.startswith("== "):
            cur = line[3:].strip(); continue
        m = re.match(r"^  (male|fem|nb|it|you)(!?) : (.*)$", line)
        if m and cur:
            data.setdefault(cur, []).append((m.group(1), m.group(2)=="!", m.group(3)))

for ident, rows in data.items():
    for label, neg, text in rows:
        clean = TAG.sub(" ", TOKEN_LEFT.sub("[X]", text))
        if "ERROR:" in text:
            add("E1_render_error", ident, label, text); continue
        if TOKEN_LEFT.search(text):
            add("E2_leftover_token", ident, label, text, TOKEN_LEFT.search(text).group(0))
        if "[" in clean and "]" in clean:
            add("E2b_unbalanced", ident, label, text)
        for m in re.finditer(r"\b([А-Яа-яЁё-]+)\s+\1\b", clean):
            if m.group(1).lower() not in ("что","же","ли"):
                add("E3_double_word", ident, label, text, m.group(0))
        for w in re.findall(r"(?<![A-Za-z])[a-z]{3,}(?![A-Za-z])", clean):
            if w.lower() in LATIN_ALLOWED: continue
            add("E4_latin", ident, label, text, w)
        # творительный после отрицания (предикат)
        for m in re.finditer(r"(?:больше\s+)?не\s+([А-Яа-яЁё][А-Яа-яЁё-]*)", clean):
            w = m.group(1); p = best(w)
            if w.lower() in PREDICATIVE_ADVERBS: continue
            if not (p and p.tag.POS in ("NOUN","ADJF","PRTF") and "ablt" in str(p.tag)): continue
            before = clean[:m.start()].rstrip().lower()
            if before.split()[-1:] in (["а"],["но"],["и"],["не"]): continue
            add("E5_neg_ablative", ident, label, text, w)
        # тире + конечный глагол/творительный
        m = re.search(r"\[X\]\s*[—–-]\s*(.+)$", clean)
        if m:
            clause = re.split(r"[,;:]", m.group(1))[0]
            words = WORD.findall(clause)
            for i, w in enumerate(words):
                if i == 0: continue
                ps = parse(w)[:5]
                if any(p.tag.POS in ("NOUN","ADJF") for p in ps): continue
                if any(p.tag.POS == "VERB" for p in ps[:3]):
                    add("E6_dash_verb", ident, label, text, w); break
        # E8: «Вы» подлежащее, а сказуемое в 3-м лице. Литеральный русский
        # глагол в шаблоне ("[us] удерживает воду") на игроке даёт «Вы
        # удерживает». Токен ([holds]) вёз бы 2-е лицо сам. Проверяем только
        # клаузу, которая НАЧИНАЕТСЯ с «вы»: иначе в находки лезут придаточные
        # со своим подлежащим ("плащ, который снижает скорость").
        if label in ("fem", "you"):
            clauses = re.split(r"[,;:()\.!?—–\u00ab\u00bb]|\b(?:что|чтобы|котор\w+|когда|если|пока|потому)\b", clean, flags=re.I)
            for cl in clauses:
                cl = cl.strip()
                if not re.match(r"^[Вв]ы\b|^[Вв]ас\b|^[Вв]ам\b", cl): continue
                for m in re.finditer(r"[А-Яа-яЁё][А-Яа-яЁё-]*", cl):
                    w = m.group(0).lower()
                    if len(w) < 4: continue
                    ps = parse(w)[:4]
                    # причастие ("пристёгнут") -- не конечный глагол
                    if any(p.tag.POS in ("PRTF", "PRTS") for p in ps): continue
                    if not any(p.tag.POS == "VERB" and "3per" in str(p.tag) and "infn" not in str(p.tag) for p in ps): continue
                    if w in ("есть", "нет"): continue
                    add("E8_third_person_for_you", ident, label, text, w)
        # "не не" / "не больше не" -- движок вставил отрицание дважды
        if re.search(r"\bне\s+не\b", clean) or re.search(r"не\s+больше\s+не", clean):
            add("E7_double_negation", ident, label, text)

out = {"findings": findings}
with open(sys.argv[2], "w", encoding="utf-8") as f:
    json.dump(out, f, ensure_ascii=False, indent=1)
kinds = {}
for f in findings: kinds[f["kind"]] = kinds.get(f["kind"], 0) + 1
print("условий:", len(data), "| строк:", sum(len(v) for v in data.values()))
print("находок:", len(findings), json.dumps(kinds, ensure_ascii=False))

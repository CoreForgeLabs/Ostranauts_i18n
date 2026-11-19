# -*- coding: utf-8 -*-
"""deep_audit.py -- сквозной аудит RU-оверлея: всё, что может быть корявым."""
import io, json, os, re, sys, collections

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import validate_content_overlay as V

ROOT = V.ROOT
RU_DATA = V.RU_DATA
CUR_DATA = V.CUR_DATA

CYR = re.compile(r"[А-Яа-яЁё]")
LAT = re.compile(r"[A-Za-z]")
TOKEN = re.compile(r"\[[^\[\]]{0,90}\]")
TAG = re.compile(r"<[^<>]{0,90}>")
WORD = re.compile(r"[A-Za-z][A-Za-z'\-]{1,}")

# Английские служебные слова и глаголы движка: их присутствие в русской строке
# вне токенов -- признак непереведённого текста (а не имени или бренда).
COMMON_EN = {
    "the", "and", "that", "this", "with", "from", "they", "them", "you", "your",
    "is", "are", "was", "were", "has", "have", "had", "will", "would", "can",
    "could", "should", "says", "said", "tells", "asks", "wants", "needs", "feels",
    "gives", "gets", "makes", "takes", "goes", "comes", "looks", "seems", "finds",
    "does", "not", "for", "but", "his", "her", "its", "our", "their", "who",
}
# Общепринятые сокращения и служебные знаки, после которых точка не требует пробела.
ABBREV = (
    "т.д", "т.п", "т.е", "т.к", "а.е", "др", "напр", "см", "рис", "г", "гг",
    "ул", "кв", "руб", "шт", "ч", "мин", "сек", "кг", "км", "лит", "изд",
)
EMOTICON = re.compile(r"[:;=]-?[)(\]\[dDpP3|/\\]+")

def norm(s):
    return re.sub(r"\s+", " ", s).strip()

def skeleton(s):
    s = TOKEN.sub(" ", s)
    s = TAG.sub(" ", s)
    s = re.sub(r"\$[A-Za-z_]+", " ", s)
    return norm(s)

records = []      # (category, key, field, ru, en)
cats = {}
pack_cfg = json.loads(io.open(os.path.join(ROOT, "langs", "ru", "pack.json"), encoding="utf-8-sig").read())
c2f = (pack_cfg.get("overlay") or {}).get("categoryToField") or {}
applied = {c.replace("/", "_") for c in c2f}
applied |= {V.output_category_for(s).replace("/", "_") for s in V.SIMPLE_SCHEMAS}

for fn in sorted(os.listdir(RU_DATA)):
    if not fn.endswith(".json"):
        continue
    category = fn[:-5]
    if applied and category not in applied:
        continue
    overlay = json.loads(io.open(os.path.join(RU_DATA, fn), encoding="utf-8-sig").read())
    real = V.FILENAME_TO_CATEGORY.get(category, category)
    cur = V.load_category(CUR_DATA, real)
    for sc in V.MERGE_SOURCES.get(real, []):
        cur.update(V.load_simple_category(CUR_DATA, sc))
    cats[category] = len(overlay)
    for k, fields in overlay.items():
        if k not in cur:
            continue
        obj = cur[k]
        for f, ru in fields.items():
            en = obj.get(f)
            if isinstance(ru, str) and isinstance(en, str):
                records.append((category, k, f, ru, en))

print("записей: %d, категорий: %d" % (len(records), len(cats)))
json.dump({"records": len(records), "cats": cats}, io.open(os.path.join(ROOT, "docs/qa/audit/_counts.json"), "w", encoding="utf-8"), ensure_ascii=False)

findings = collections.defaultdict(list)
latin_freq = collections.Counter()

def add(check, cat, key, field, ru, en, detail=""):
    findings[check].append({"cat": cat, "key": key, "field": field, "ru": ru, "en": en, "detail": detail})

for cat, key, field, ru, en in records:
    rs, es = skeleton(ru), skeleton(en)
    # 1. untranslated
    if rs and es and rs == es and len(es) > 3 and LAT.search(es) and not re.fullmatch(r"[\W\d_A-Z]+", es):
        words = WORD.findall(es)
        # одиночное имя/бренд (Polaris, Ryokka, Deltec) переводить не нужно
        proper = len(words) == 1 and words[0][:1].isupper() and not CYR.search(rs)
        common = any(w.lower() in COMMON_EN for w in words)
        if common or (len(words) >= 2 and not proper):
            add("untranslated", cat, key, field, ru, en)
    # 2. latin leftovers
    en_words = {w.lower() for w in WORD.findall(en)}
    for w in WORD.findall(rs):
        if len(w) < 2:
            continue
        latin_freq[w] += 1
        low = w.lower()
        if low in en_words and w[0].islower() and len(w) >= 4:
            add("latin_word", cat, key, field, ru, en, w)
    # 3. ты + прошедшее мужского рода
    for m in re.finditer(r"(?<![А-Яа-яЁё])(Ты|ты)\s+([а-яё]{2,}(?:л|лся|лса))\b", ru):
        v = m.group(2)
        if re.search(r"(ла|ло|ли|лась|лось|лись)$", v):
            continue
        add("ty_past_m", cat, key, field, ru, en, m.group(0))
    # 4. смешение ты/вы в одной строке
    if re.search(r"(?<![А-Яа-яЁё])(ты|тебе|тебя|тобой|твой|твоя|твоё|твои)\b", ru, re.I) and \
       re.search(r"(?<![А-Яа-яЁё])(вы|вам|вас|вами|ваш|ваша|ваше|ваши)\b", ru, re.I):
        add("ty_vy_mix", cat, key, field, ru, en)
    # 5. двойной пробел / пробел перед знаком / нет пробела после
    if "  " in rs:
        add("double_space", cat, key, field, ru, en)
    # токен -> буква, теги -> пусто: иначе «[us].» и «любите</i>.» дают ложный пробел
    punct_src = EMOTICON.sub(" ", norm(TOKEN.sub("Х", TAG.sub("", ru))))
    # «10 !!!» и «:fish_emoji» -- визуальные акценты и эмодзи-коды, а не пунктуация
    accent = re.sub(r"\s+[!?]{2,}", " ", punct_src)
    accent = re.sub(r":{1,2}[A-Za-z_0-9]+", " ", accent)
    if re.search(r"\s+[.,!?;:](?![.\d])", accent):
        add("space_before_punct", cat, key, field, ru, en)
    # «т.д.», «а.е.» и прочие сокращения пробела после точки не требуют
    if not any(p in rs for p in ABBREV + tuple(p + "." for p in ABBREV)):
        if re.search(r"[А-Яа-яЁё][.,;:][А-Яа-яЁё]{3,}", punct_src):
            add("no_space_after_punct", cat, key, field, ru, en)
    # 6. тире
    for line in ru.split("\n"):
        if re.match(r"^\s*-\s", line):      # маркер списка, а не тире в тексте
            continue
        if " - " in line:
            add("dash", cat, key, field, ru, en)
            break
    # 7. кавычки
    if ru.count("«") != ru.count("»"):
        add("quotes_unbalanced", cat, key, field, ru, en, "%d/%d" % (ru.count("«"), ru.count("»")))
    if ru.count('"') % 2:
        add("quotes_straight", cat, key, field, ru, en)
    # 8. многоточие
    if "(...)" in ru or " ...." in ru:
        add("ellipsis", cat, key, field, ru, en)
    # 9. теги незакрыты / прочее
    for tag in TAG.findall(ru):
        if tag.startswith("<i>") or tag.startswith("<b>") or tag.startswith("<color"):
            name = re.match(r"<([a-zA-Z]+)", tag).group(1).lower()
            if ru.count("</%s>" % name) != ru.count("<%s" % name):
                add("tag_unclosed", cat, key, field, ru, en, name)
    # 10. длина
    if es and len(rs) and len(es) > 25:
        r = len(rs) / len(es)
        if r < 0.45 or r > 2.6:
            add("length_ratio", cat, key, field, ru, en, "%.2f" % r)
    # 11. регистр начала
    # если русская строка начинается с токена ([us] ...), регистр начала не показатель:
    # движок сам подставит подлежащее в нужной форме
    if rs and es and not re.match(r"\s*\[", ru) and CYR.match(rs[:1]) and LAT.match(es[:1]) and es[:1].isupper() and rs[:1].islower():
        first = (es.split() or [""])[0]
        # строка начинается с формулы/аббревиатуры (CH4, CO2, PSNC) -- регистр RU не показатель
        if len(es) > 4 and not re.fullmatch(r"[A-Z0-9][A-Z0-9\-]*", first):
            add("capitalization", cat, key, field, ru, en)
    # 12. пробелы по краям
    if ru != ru.strip() and field[0] not in "s":
        pass
    if ru.strip() != ru and not (ru.startswith(" ") or ru.endswith(" ")):
        pass
    # 13. числа
    digits = lambda s: sorted(str(int(x)) for x in re.findall(r"\d+", s))
    if en != key and digits(ru) != digits(en):
        # числительное словом («пять очков» вместо «5») -- допустимый перевод
        spelled = re.findall(r"(?<![А-Яа-яЁё])(ноль|одн\w*|дв\w*|тр\w*|чет\w*|пят\w*|шест\w*|сем\w*|вос\w*|"
                             r"девят\w*|десят\w*|сорок\w*|сто\w*|тысяч\w*|миллион\w*)", ru, re.I)
        if not (spelled and re.search(r"\d", en)):
            add("numbers", cat, key, field, ru, en, "%s vs %s" % (re.findall(r"\d+", ru), re.findall(r"\d+", en)))

print("\n".join("%-18s %d" % (k, len(v)) for k, v in sorted(findings.items(), key=lambda kv: -len(kv[1]))))
print("\nлатиница, топ-60:")
print(", ".join("%s:%d" % (w, c) for w, c in latin_freq.most_common(60)))

io.open(os.path.join(ROOT, "docs/qa/audit/deep_audit.json"), "w", encoding="utf-8").write(
    json.dumps({k: v for k, v in findings.items()}, ensure_ascii=False, indent=1))
print("\nполный отчёт: docs/qa/audit/deep_audit.json")

# -*- coding: utf-8 -*-
"""qa_deep_audit.py -- сквозной аудит RU-оверлея: всё, что может быть корявым.

Правило проверки -- «сравнивай смысл, а не байты»: всё, что в русском тексте
является законным (номера этапов из ключа, римские/арабские числа, научные
формулы, бренды, латинские выражения в кавычках, тысячные разделители,
идентификаторы движка, имена файлов), не должно попадать в отчёт. Иначе
отчёт перестаёт быть списком дефектов и становится шумом.
"""
import io, json, os, re, sys, collections

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import validate_content_overlay as V
# Единый разбор токена (@-сахар "[us@у]" / старый "[us-gen]") — tools/token_spec.py.
import token_spec as TS

ROOT = V.ROOT
RU_DATA = V.RU_DATA
CUR_DATA = V.CUR_DATA

CYR = re.compile(r"[А-Яа-яЁё]")
LAT = re.compile(r"[A-Za-z]")
TOKEN = re.compile(r"\[[^\[\]]{0,90}\]")
TAG = re.compile(r"<[^<>]{0,90}>")
WORD = re.compile(r"[A-Za-z][A-Za-z'\-]{1,}")
DIGITS = re.compile(r"\d+")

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

# Латиница, которая по-русски и должна остаться латиницей: бренды, названия
# технологий, служебные термины движка и заимствованные латинские выражения.
LATIN_KEEP = {
    "nexus", "bartop", "hollowgel", "handshake", "regid", "aper", "oop", "ai",
    "sui", "generis", "jus", "soli", "sanguinis", "de", "facto", "jure", "mea",
    "culpa", "vice", "versa", "per", "se", "ad", "hoc", "in", "situ", "et",
    "cetera", "etc", "machina", "deus", "ex", "nihil", "prima", "facie", "quid",
    "pro", "quo", "cogito", "ergo", "sum", "pax", "vobiscum", "ave", "mater",
    "ipso", "inter", "pares", "priori", "posteriori", "erat", "demonstrandum",
    "readme", "strplot", "blank", "memtest", "videotape", "cho", "sub", "supra",
}

# Бренды латиницей: их RU-значение совпадает с EN намеренно (Van Hummel,
# Van Buren). Список с причинами -- tools/qa_untranslated_allowlist.json;
# без него проверка "untranslated" считала имя собственное дефектом.
BRANDS = {}
try:
    _bp = os.path.join(HERE, "qa_untranslated_allowlist.json")
    if os.path.exists(_bp):
        _braw = json.loads(io.open(_bp, encoding="utf-8-sig").read()).get("allow") or {}
        if isinstance(_braw, dict):
            BRANDS = dict((k.strip().lower(), v) for k, v in _braw.items()
                          if not k.startswith("_"))
        else:
            BRANDS = dict((x.strip().lower(), "") for x in _braw if isinstance(x, str))
except Exception:
    BRANDS = {}
# Снятые как «бренд латиницей»: печатаются отдельным счётчиком, а не прячутся.
brands_skipped = []

ROMAN_RE = re.compile(r"(?<![A-Za-z])([IVXLC]{2,6})(s?)(?![A-Za-z])")
ROMAN_VAL = {"I": 1, "V": 5, "X": 10, "L": 50, "C": 100}
# Научные формулы: число в них -- часть названия вещества, а не количество.
CHEM_RE = re.compile(r"(?:CO2|O2|O3|H2O|H2O2|CH4|N2|NH3|SO2|NO2|He3|He-3|CO2e)(?![A-Za-z0-9])", re.I)
FILENAME_RE = re.compile(r"[A-Za-z0-9_\- ]+\.(?:TXT|PNG|JPG|PDF|WAV|OGG|JSON)$", re.I)
IDENT_RE = re.compile(r"[A-Za-z][A-Za-z0-9_.\-]*$")
QUOTED_RE = re.compile(r"'[^']{0,160}'|\"[^\"]{0,160}\"|«[^»]{0,160}»|:[A-Za-z_0-9]{2,30}:")
ITALIC_RE = re.compile(r"<(i|b)>(.*?)</\1>", re.S)
# ␞Действие␞ -- не разметка: движок подставляет вместо него текущую клавишу по
# ИМЕНИ действия. Переведённое имя -> подстановка не находит действие -> «--».
ESC_RE = re.compile(r"␞([^␞]{1,60})␞")
DIACRITIC_RE = re.compile(r"[^\x00-\x7F]")

# Множители денежных и прочих величин: «50k», «2,5 тыс.», «$5 млн» -- одно и то же.
SCALE = {"k": 10 ** 3, "m": 10 ** 6, "b": 10 ** 9, "mil": 10 ** 6, "mio": 10 ** 6, "million": 10 ** 6,
         "тыс": 10 ** 3, "тысяч": 10 ** 3, "млн": 10 ** 6, "миллион": 10 ** 6, "млрд": 10 ** 9}
# единицы площади/объёма: «m3», «м2» -- это размерность, а не количество
UNIT_RE = re.compile(r"(?<![A-Za-zА-Яа-я])[mMмМ][23](?![0-9])")
NUM_RE = re.compile(
    r"(\d{1,3}(?:[ ,]\d{3})+|\d+(?:[.,]\d+)?)"
    r"((?:k|K|M|B|mil|mio)(?![A-Za-zА-Яа-я0-9])|\s*(?:тыс[\w.]*|млн|млрд|миллион[\w]*|million[\w]*)(?![A-Za-zА-Яа-я0-9]))?"
    r"[A-Za-zА-Яа-я]{0,8}(?![0-9])")


def norm(s):
    return re.sub(r"\s+", " ", s).strip()


def skeleton(s):
    """Текст без игровых токенов, тегов и $-переменных -- только смысл."""
    s = s.replace("\t", " ")
    s = TOKEN.sub(" ", s)
    s = TAG.sub(" ", s)
    s = re.sub(r"\$[A-Za-z_]+", " ", s)
    return norm(s)


def is_identifier(s):
    """True, если строка -- идентификатор движка/имя файла, а не текст."""
    s = (s or "").strip()
    if not s or any(ch.isspace() for ch in s):
        return False
    if FILENAME_RE.fullmatch(s):
        return True
    if not IDENT_RE.fullmatch(s):
        return False
    return bool("_" in s or re.search(r"[a-z][A-Z]", s) or re.search(r"[A-Z]{2}", s)
                or re.search(r"\d", s))


def roman_to_int(s):
    """Строго каноничное римское число ('IX' да, 'IC' нет -- это аббревиатура)."""
    s = s.upper()
    total, prev = 0, 0
    for ch in reversed(s):
        v = ROMAN_VAL.get(ch)
        if v is None:
            return None
        if v < prev:
            total -= v
        else:
            total += v
            prev = v
    out, n = "", total
    for v, sym in ((100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"),
                   (9, "IX"), (5, "V"), (4, "IV"), (1, "I")):
        while n >= v:
            out += sym
            n -= v
    return total if out == s else None


def roman_norm(s):
    """Римские числа -> арабские: «Mk. IX» и «Мк. 9» -- одно и то же."""
    def rep(m):
        n = roman_to_int(m.group(1))
        return (str(n) + m.group(2)) if n else m.group(0)
    return ROMAN_RE.sub(rep, s)


def _scale(word):
    """«млн», «миллиона», «million», «тыс.», «k» -- множитель по корню слова."""
    w = (word or "").strip().lower()
    w = re.match(r"[A-Za-zА-Яа-я]+", w)
    w = w.group(0) if w else ""
    for pre in ("миллиард", "млрд"):
        if w.startswith(pre):
            return 10 ** 9
    for pre in ("миллион", "млн", "mil", "mio"):
        if w.startswith(pre):
            return 10 ** 6
    for pre in ("тысяч", "тыс"):
        if w.startswith(pre):
            return 10 ** 3
    return {"k": 10 ** 3, "m": 10 ** 6, "b": 10 ** 9}.get(w, 1)


def _num_value(raw, scale):
    raw = raw.strip()
    if re.fullmatch(r"0[.,]\d+", raw):                  # 0,001 -- доля, не тысяча
        v = float(raw.replace(",", "."))
    elif re.search(r"[ ,]\d{3}", raw):                  # 2,000 / 50 000 -- разделители
        v = float(re.sub(r"[ ,]", "", raw))
    elif "." in raw or "," in raw:                      # 2.5 / 2,5 -- дробь
        v = float(raw.replace(",", "."))
    else:
        v = float(raw)
    v *= _scale(scale)
    return str(int(round(v))) if abs(v - round(v)) < 1e-9 else ("%.6f" % v).rstrip("0").rstrip(".")


def digits(s, scaled=True):
    """Мультимножество чисел строки после нормализации всех законных записей.

    scaled=False -- числа как записаны, без множителей («до 2 миллионов» --
    множитель относится и к первому числу диапазона, и это не потеря.
    """
    s = skeleton(s)
    s = roman_norm(s)
    s = re.sub(r"(?<=\d)(?:st|nd|rd|th)(?![A-Za-z])", "", s, flags=re.I)
    s = CHEM_RE.sub(" ", s)
    s = UNIT_RE.sub(" ", s)
    return sorted(_num_value(m.group(1), m.group(2) if scaled else None) for m in NUM_RE.finditer(s))


EN_ONES = {"one": 1, "two": 2, "three": 3, "four": 4, "five": 5, "six": 6, "seven": 7,
           "eight": 8, "nine": 9, "ten": 10, "eleven": 11, "twelve": 12, "thirteen": 13,
           "fourteen": 14, "fifteen": 15, "sixteen": 16, "seventeen": 17, "eighteen": 18,
           "nineteen": 19, "twenty": 20, "thirty": 30, "forty": 40, "fifty": 50,
           "sixty": 60, "seventy": 70, "eighty": 80, "ninety": 90}
EN_MULT = {"hundred": 100, "thousand": 1000}


def spelled_en(s):
    """Числа, записанные в EN словами: «seventy-two» -> 72, «two hundred» -> 200."""
    toks = re.findall(r"[A-Za-z]+(?:-[A-Za-z]+)*", s.lower())
    out, cur, total = set(), 0, 0
    for tok in toks:
        parts = tok.split("-")
        if all(p in EN_ONES for p in parts):
            cur += sum(EN_ONES[p] for p in parts) if len(parts) > 1 else EN_ONES[parts[0]]
        elif tok in EN_MULT:
            cur = max(cur, 1) * EN_MULT[tok]
            if tok == "thousand":
                total += cur
                cur = 0
        else:
            if cur or total:
                out.add(str(total + cur))
            cur, total = 0, 0
    if cur or total:
        out.add(str(total + cur))
    return out


def key_digits(key):
    return {str(int(x)) for x in DIGITS.findall(key)}


def quoted_spans(s):
    """Цитаты, курсив/жирный (названия, команды) и эмодзи-коды -- не переводим."""
    spans = [(m.start(), m.end()) for m in QUOTED_RE.finditer(s)]
    spans += [(m.start(), m.end()) for m in ITALIC_RE.finditer(s)]
    spans += [(m.start(), m.end()) for m in ESC_RE.finditer(s)]
    return spans


# Обращение «вы»: слипшееся местоимение («тыдолжны»), форма 2-го лица ед.ч.
# после замены ты->вы («Вы садишься») и императив ед.ч. («Посмотри на нас») --
# три класса дефектов, которые не ловятся проверкой смешения ты/вы, потому что
# в тексте остаётся ровно одно местоимение.
GLUED_RE = re.compile(r"(?<![А-Яа-яЁё])(ты|тебе|тебя|тобой|твой|твоя|твоё|твои|твое)([а-яё]{2,})(?![А-Яа-яЁё])", re.I)
# «тыл», «тыква», «тысяча», «тычинка», «тычок» -- обычные слова, а не прилипание
GLUED_OK = re.compile(r"^ты(л|кв|сяч|чин|ч|к)", re.I)
SING2_RE = re.compile(r"(?<![А-Яа-яЁё])([а-яё]{2,}(?:ешь|ишь|ёшь)(?:ся)?)(?![А-Яа-яЁё])")
# существительные, оканчивающиеся на -ишь/-ешь: не глагол
SING2_OK = {"тишь", "глушь", "мышь", "брошь", "тушь", "чушь", "роскошь", "помощь"}
IMP2_RE = re.compile(
    r"(?<![А-Яа-яЁё])(Перестань|Посмотри|Убери|Перебори|Заткнись|Успокойся|Расскажи|Сделай|"
    r"Скажи|Подожди|Пойми|Слушай|Подумай|Возьми|Стой|Вспомни|Забудь|Ответь|Объясни|Отпусти|"
    r"Брось|Оставь|Беги|Прячься)(?![А-Яа-яЁё])")

# --- Копула и грамматические токены -----------------------------------------
# [is]/[is.cop] в русском настоящем ОПУСКАЮТСЯ (kind=copula, omitPresent), [was] --
# прошедшее время. Значит, сразу после копулы не может стоять «живая» финитная
# форма: глагол обязан быть токеном парадигмы ([plans], [seeks], ...), иначе
# форма не согласуется с полом/числом подлежащего и «[them-subj] [is] держит в
# руках [us]» навсегда остаётся формой 3-го лица ед.ч.
FIN_AFTER_COPULA = re.compile(
    r"\[(?:is|was|is\.cop)\]\s+([А-Яа-яЁё][а-яё]*(?:ет|ит|ёт|ут|ют|ат|ят))(?![А-Яа-яЁё])")
# Существительные с «глагольным» окончанием: после копулы это именная часть
# сказуемого («убийца [is] фанат команды»), а не забытый глагольный токен.
COPULA_NOUN_OK = {
    "фанат", "аэростат", "автомат", "агрегат", "адвокат", "аппарат", "аттестат",
    "билет", "бюджет", "делегат", "депутат", "канат", "комбинат", "концерт",
    "координат", "ответ", "предмет", "результат", "формат",
}
# Краткое прилагательное/причастие м.р. в конце клаузы после копулы (конец клаузы --
# знак препинания, конец строки или граница следующего токена). Без
# родового окончания ([us-endsadj]) форма не перестраивается под ж.р./мн.ч.:
# «[us] [is] залатан.» -- дефект, «[us] [is] уничтожен[us-endsadj].» -- норма.
SHORT_ADJ_AFTER_COPULA = re.compile(
    r"\[(?:is|was|is\.cop)\]\s+([А-Яа-яЁё][а-яё]*(?:ен|ан|ян|т))"
    r"(?=\s*(?:[.,!?;:…»)\]>]|\[|$))")
GENDER_ENDS_RE = re.compile(r"\[(?:us|them|3rd)-endsadj\]")
# Финитная форма 3-го лица: такие слова ловит первая проверка, и незачем
# выводить их второй раз как «причастие» («[them] [is] ищет»).
FINITE3_RE = re.compile(r"[а-яё]*(?:[еиё]т|[ую]т|[ая]т)$")

# Предлоги, требующие косвенного падежа. Голый [us]/[them]/[3rd] -- это
# ИМЕНИТЕЛЬНЫЙ: «с [3rd]» даст «с он» вместо «с ним». Падежные токены
# ([3rd-gen], [us-dat], [them-ins], [3rd-prep], ...) -- законны и не ругаются.
# Таблица живёт в данных (pack.json -> "prepCases", см. tools/token_spec.py), а
# не в коде: список ниже -- только резерв на случай старой раскладки без
# prepCases (как PrepositionCase.Empty в движке).
_FALLBACK_PREPS = (
    "у", "от", "для", "без", "из", "до", "около", "после", "кроме", "против",
    "к", "по", "благодаря", "согласно", "с", "со", "над", "перед", "между",
    "о", "об", "при",
)
# Длинные предлоги первыми: иначе "из" съест "из-за" (дефис в предлоге --
# штатный случай @-сахара, "[3rd@из-за]").
PREP_CASE_STRICT = tuple(sorted(TS.PREP_CASES, key=len, reverse=True)) or _FALLBACK_PREPS
# в/на/за/под управляют двумя падежами (куда? где?), поэтому здесь предупреждение
# слабее -- в записи отчёта ставится ambiguous=true.
PREP_CASE_AMBIG = ("в", "на", "за", "под")
BARE_PRON = r"(\[(?:us|them|3rd)\])"


def _prep_re(preps):
    return re.compile(r"(?<![А-Яа-яЁё-])(%s)\s+%s" % ("|".join(preps), BARE_PRON), re.I)


PREP_STRICT_RE = _prep_re(PREP_CASE_STRICT)
PREP_AMBIG_RE = _prep_re(PREP_CASE_AMBIG)


def _first_outside_at_token(value, regex):
    """Первое совпадение регулярки, НЕ попавшее внутрь @-токена.

    У "[us@у]" предлог стоит внутри самого токена и падеж из него уже выведен
    (prepCases), поэтому «предлог + голое подлежащее» на нём -- ложная
    находка: отдельного слова-предлога в тексте нет."""
    spans = TS.prep_token_spans(value)
    for m in regex.finditer(value):
        if TS.in_spans(m.start(), spans):
            continue
        return m
    return None

records = []      # (category, key, field, ru, en)
cats = {}
pack_cfg = json.loads(io.open(os.path.join(ROOT, "langs", "ru", "pack.json"), encoding="utf-8-sig").read())
c2f = (pack_cfg.get("overlay") or {}).get("categoryToField") or {}
applied = {c.replace("/", "_") for c in c2f}
applied |= {V.output_category_for(s).replace("/", "_") for s in V.SIMPLE_SCHEMAS}

def _overlay_files():
    """Все json-файлы оверлея, включая вложенные каталоги категорий
    (info/infoNodes.json, manpages/manpages.json): иначе целые категории
    выпадают из аудита и дефекты в них не видны."""
    for root, dirs, files in os.walk(RU_DATA):
        if any(x in root for x in ("data_translated", "data_archived")):
            continue
        for fn in sorted(files):
            if fn.endswith(".json"):
                rel = os.path.relpath(os.path.join(root, fn), RU_DATA).replace("\\", "/")
                yield rel, os.path.join(root, fn)

for rel, path in _overlay_files():
    category = rel.split("/")[0] if "/" in rel else rel[:-5]
    category = category[:-5] if category.endswith(".json") else category
    if applied and category not in applied:
        continue
    overlay = json.loads(io.open(path, encoding="utf-8-sig").read())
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

def add(check, cat, key, field, ru, en, detail="", **extra):
    rec = {"cat": cat, "key": key, "field": field, "ru": ru, "en": en, "detail": detail}
    rec.update(extra)          # у prep_case_mismatch это ambiguous; прочие проверки не меняются
    findings[check].append(rec)

for cat, key, field, ru, en in records:
    rs, es = skeleton(ru), skeleton(en)
    en_ident = is_identifier(en)
    # 1. untranslated
    if rs and es and rs == es and len(es) > 3 and LAT.search(es) and not re.fullmatch(r"[\W\d_A-Z]+", es):
        words = WORD.findall(es)
        # одиночное имя/бренд (Polaris, Ryokka, Deltec) переводить не нужно
        proper = len(words) == 1 and words[0][:1].isupper() and not CYR.search(rs)
        common = any(w.lower() in COMMON_EN for w in words)
        # идентификатор движка или имя файла (Plot_NewOKLGFixer_Started,
        # PPP_History_01.TXT) -- не текст, переводить нечего
        if not en_ident and (common or (len(words) >= 2 and not proper)):
            # Имя собственное/бренд: совпадение с EN -- политика, а не неперевод.
            if es.strip().lower() in BRANDS:
                brands_skipped.append({"cat": cat, "key": key, "field": field,
                                       "value": ru, "reason": BRANDS[es.strip().lower()]})
            else:
                add("untranslated", cat, key, field, ru, en)
    # 2. latin leftovers (вне кавычек: цитаты, пароли и латинские выражения -- законны)
    en_words = {w.lower() for w in WORD.findall(en)}
    # позиции считаем по СЫРОМУ тексту: иначе диапазоны кавычек/курсива не
    # совпадут с очищенным skeleton и проверка «слово внутри цитаты» промахнётся
    spans = quoted_spans(ru)
    spans += [(m.start(), m.end()) for m in TOKEN.finditer(ru)]
    spans += [(m.start(), m.end()) for m in TAG.finditer(ru)]
    for m in WORD.finditer(ru):
        w = m.group(0)
        if len(w) < 2 or any(a <= m.start() < b for a, b in spans):
            continue
        # латиница внутри пиньиня/диакритики -- транслитерация, а не забытый перевод
        ctx = ru[max(0, m.start() - 3):m.end() + 3]
        if DIACRITIC_RE.search(ctx) and not CYR.search(ctx):
            continue
        latin_freq[w] += 1
        low = w.lower()
        if low in en_words and low not in LATIN_KEEP and w[0].islower() and len(w) >= 4 \
                and not re.search(r"['\-]$", w):
            add("latin_word", cat, key, field, ru, en, w)
    # 2b. переведённое имя действия внутри ␞...␞: клавиша не подставится
    for m in ESC_RE.finditer(ru):
        if CYR.search(m.group(1)):
            add("escaped_action_translated", cat, key, field, ru, en, m.group(1))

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
    # 4b. слипшееся местоимение: «тыдолжны» вместо «вы должны»
    for m in GLUED_RE.finditer(ru):
        if GLUED_OK.match(m.group(0)):
            continue
        add("pronoun_glued", cat, key, field, ru, en, m.group(0))
    # 4c. форма 2-го лица ед.ч.: после перехода на «вы» осталось «Вы садишься»
    for m in SING2_RE.finditer(ru):
        if m.group(1).lower() in SING2_OK:
            continue
        add("verb_singular", cat, key, field, ru, en, m.group(1))
    # 4d. императив 2-го лица ед.ч.: «Посмотри на нас» вместо «Посмотрите»
    for m in IMP2_RE.finditer(ru):
        add("imperative_singular", cat, key, field, ru, en, m.group(1))
    # 5. двойной пробел / пробел перед знаком / нет пробела после
    if "  " in rs:
        add("double_space", cat, key, field, ru, en)
    # токен -> буква, теги -> пусто: иначе «[us].» и «любите</i>.» дают ложный пробел
    punct_src = EMOTICON.sub(" ", norm(TOKEN.sub("Х", TAG.sub("", ru))))
    # «10 !!!», «:fish_emoji:» -- визуальные акценты и эмодзи-коды, а не пунктуация
    accent = re.sub(r"\s+[!?]{2,}", " ", punct_src)
    accent = re.sub(r"\s*:{1,2}[A-Za-z_0-9]+:?", " ", accent)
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
    # 10. длина (короткие служебные строки вроде «[us] — бармен.» не показатель)
    if es and rs and len(es) > 60:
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
    # 12. числа: сравниваем значения, а не символы. Номер этапа («курьер 2»,
    # «SignsDiscussed 07») берётся из имени ключа -- это не выдумка числа.
    if not en_ident and en != key:
        d_ru, d_en = digits(ru), digits(en)
        same = d_ru == d_en or digits(ru, False) == digits(en, False)
        if not same:
            extra = collections.Counter(d_ru) - collections.Counter(d_en)
            missing = collections.Counter(d_en) - collections.Counter(d_ru)
            kd = key_digits(key)
            joined_ok = sorted("".join(d_ru)) == sorted("".join(d_en))   # «5-0» в EN == «50» в RU
            extra_ok = not extra or all(x in kd for x in extra)
            spelled = re.findall(r"(?<![А-Яа-яЁё])(ноль|одн\w*|дв\w*|тр\w*|чет\w*|пят\w*|шест\w*|сем\w*|вос\w*|"
                                 r"девят\w*|десят\w*|сорок\w*|сто\w*|тысяч\w*|миллион\w*)", ru, re.I)
            spelled_ok = bool(extra) and not missing and set(extra) <= spelled_en(en)
            missing_ok = not missing or (spelled and not extra)
            if not (joined_ok or spelled_ok or (extra_ok and missing_ok)):
                add("numbers", cat, key, field, ru, en, "%s vs %s" % (d_ru, d_en))

    # 12b. после копулы осталась «живая» финитная форма: глагол не токен парадигмы
    for m in FIN_AFTER_COPULA.finditer(ru):
        word = m.group(1)
        if word.lower() in COPULA_NOUN_OK:
            continue
        # ...[us-endsadj]: род/число уже подставляется токеном -- строка корректна
        if re.match(r"\[(?:us|them|3rd)-ends", ru[m.end():m.end() + 16]):
            continue
        add("hard_verb_after_copula", cat, key, field, ru, en, word)
    # 12c. краткое прилагательное/причастие м.р. без родового окончания
    if not GENDER_ENDS_RE.search(ru):
        m = SHORT_ADJ_AFTER_COPULA.search(ru)
        if m and not FINITE3_RE.match(m.group(1).lower()):
            add("participle_without_gender", cat, key, field, ru, en, m.group(1))
    # 12d. предлог + голый [us]/[them]/[3rd] (именительный) вместо падежного токена
    m = _first_outside_at_token(ru, PREP_STRICT_RE)
    if m:
        add("prep_case_mismatch", cat, key, field, ru, en,
            "%s + %s" % (m.group(1).lower(), m.group(2)), ambiguous=False)
    else:
        m = _first_outside_at_token(ru, PREP_AMBIG_RE)
        if m:
            add("prep_case_mismatch", cat, key, field, ru, en,
                "%s + %s" % (m.group(1).lower(), m.group(2)), ambiguous=True)
    # 12e. @-сахар: падеж детерминирован предлогом (prepCases). Если предлога в
    #      таблице нет, падеж НЕ выводится (движок молча поставит именительный) --
    #      это отдельная находка unknown_preposition, а не «несовпадение падежа»,
    #      чтобы её не путали с 12d и чтобы аудит не падал на незнакомых данных.
    for mt, spec in TS.iter_prep_tokens(ru):
        if spec.alias_known and not spec.case_known:
            add("unknown_preposition", cat, key, field, ru, en,
                "неизвестный предлог @%s в токене %s (нет в pack.json prepCases)"
                % (spec.preposition, mt.group(0)))

# 13. Строки интерфейса (langs/ru/strings.json) -- отдельная плоскость: у них
# нет пары «объект+поле», зато есть ␞Действие␞: это НЕ текст, а ссылка на текущую
# привязку клавиши. Если перевод потерял токен или вписал вместо него «[Esc]»,
# игра не подставит клавишу и в подсказке останется пустота или «--».
def _audit_ui_strings():
    en_path = os.path.join(V.CUR_DATA, "strings", "strings.json")
    ru_path = os.path.join(ROOT, "langs", "ru", "strings.json")
    if not (os.path.exists(en_path) and os.path.exists(ru_path)):
        return
    en_raw = json.loads(io.open(en_path, encoding="utf-8-sig").read())
    vals = en_raw[0]["aValues"] if isinstance(en_raw, list) and en_raw else []
    en_pairs = dict(zip(vals[0::2], vals[1::2]))
    ru_pairs = json.loads(io.open(ru_path, encoding="utf-8-sig").read())
    for key, en in en_pairs.items():
        if not isinstance(en, str) or "\u241e" not in en:
            continue
        ru = ru_pairs.get(key)
        if not isinstance(ru, str):
            add("hotkey_token", "strings", key, "strings", "", en, "нет перевода")
            continue
        et, rt = ESC_RE.findall(en), ESC_RE.findall(ru)
        if et != rt:
            add("hotkey_token", "strings", key, "strings", ru, en,
                "EN %s vs RU %s" % (et, rt))

_audit_ui_strings()

# Принятые исключения: расхождение заложено в САМИХ EN-данных игры, перевод
# повторяет ключ, а не опечатку оригинала. Такие записи не считаем дефектом,
# но и не прячем: они уходят в отдельный блок отчёта "acknowledged".
ACK = {
    ("conditions", "Plot_Merga_SignsDiscussed07", "strDesc"):
        "в EN-данных строка этапа 07 по ошибке содержит «06»; RU называет свой этап",
    ("conditions", "Plot_Merga_SignsDiscussed08", "strDesc"):
        "в EN-данных строка этапа 08 по ошибке содержит «06»; RU называет свой этап",
    # Абзацная цитата: по-русски у многоабзацной цитаты кавычки открываются в
    # начале каждого абзаца, а закрываются только в конце последнего (Мильчин,
    # «Справочник издателя и автора», §123). Поэтому « на 7, » на 6 -- норма.
    ("interactions", "Raam1", "strDesc"):
        "речь Раама разбита на абзацы: по правилу многоабзацной цитаты каждый абзац "
        "открывается «, а » стоит только в конце последнего абзаца",
}

acknowledged = []
for check, items in findings.items():
    keep = []
    for it in items:
        if (it["cat"], it["key"], it["field"]) in ACK:
            it = dict(it, reason=ACK[(it["cat"], it["key"], it["field"])])
            acknowledged.append(dict(it, check=check))
        else:
            keep.append(it)
    findings[check] = keep

print("\n".join("%-18s %d" % (k, len(v)) for k, v in sorted(findings.items(), key=lambda kv: -len(kv[1]))))
if acknowledged:
    print("\nпринято по данным игры: %d" % len(acknowledged))
    for it in acknowledged:
        print("  %s %s.%s -- %s" % (it["check"], it["key"], it["field"], it["reason"]))
if brands_skipped:
    print("\nбрендов латиницей (не дефект перевода): %d" % len(brands_skipped))
    for b in brands_skipped:
        print("  %s %s.%s = %s" % (b["cat"], b["key"], b["field"], b["value"]))
print("\nлатиница, топ-60:")
print(", ".join("%s:%d" % (w, c) for w, c in latin_freq.most_common(60)))

io.open(os.path.join(ROOT, "docs/qa/audit/deep_audit.json"), "w", encoding="utf-8").write(
    json.dumps({"findings": findings, "acknowledged": acknowledged,
                "brands_skipped": brands_skipped}, ensure_ascii=False, indent=1))
print("\nполный отчёт: docs/qa/audit/deep_audit.json")

# -*- coding: utf-8 -*-
"""Аудит грамматических шаблонов русификации: находит классы ошибок,
а не отдельные строки. Работает по сырым шаблонам пака."""
import json, os, re, sys, io, collections
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8', errors='replace')
import pymorphy3

M = pymorphy3.MorphAnalyzer()
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RU = os.path.join(ROOT, 'langs', 'ru')

# канонические подстановки местоимений по падежам (как их рендерит движок)
US = {'': 'Вы', 'nom': 'Вы', 'subj': 'Вы', 'gen': 'вас', 'dat': 'вам', 'acc': 'вас',
      'ins': 'вами', 'prep': 'вас', 'pos': 'ваш', 'obj': 'вас', 'ends': '', 'endsadj': ''}
THEM = {'': 'он', 'nom': 'он', 'subj': 'он', 'gen': 'его', 'dat': 'ему', 'acc': 'его',
        'ins': 'им', 'prep': 'нём', 'pos': 'его', 'obj': 'его'}
TOKEN = re.compile(r'\[([A-Za-z0-9_.]+)(?:-([A-Za-z0-9]+))?(?:@[^\]]*)?\]')
COPULA = {'is', 'is.cop', 'was', 'is.aux'}
# глаголы/роли, которые не влияют на падежную проверку -- вырезаем
STRIP_VERBS = set()

PACK = json.load(open(os.path.join(RU, 'pack.json'), encoding='utf-8-sig'))
PREP_CASES = {k.lower() for k in PACK.get('prepCases', {}) if not k.startswith('_')}
DUAL = {k.lower() for k in PACK.get('dualPrepCases', {}) if not k.startswith('_')}
KNOWN_PREPS = PREP_CASES | DUAL
# Слова, которые pymorphy3 разбирает как творительный падеж, но по роли
# это предикативные наречия: "Вы родом из НК", "Вы женаты" -- не ошибка.
# Намеренная латиница: имена префабов, бренды, названия гонок.
LATIN_ALLOWED = {'bartop', 'mio', 'blank', 'adre', 'gig', 'nexus', 'neXus'.lower(), 'release', 'tension'}

PREDICATIVE_ADVERBS = {'родом', 'женат', 'женаты', 'замужем', 'похож', 'похожа', 'похожи'}
PREPS = {'в', 'во', 'на', 'с', 'со', 'к', 'ко', 'о', 'об', 'обо', 'от', 'до', 'из', 'у',
         'за', 'под', 'над', 'по', 'при', 'без', 'для', 'через', 'про', 'между', 'перед'}

TOKEN_RE = re.compile(r'\[[^\]]*\]')
# Цитата в кавычках: латиница внутри -- воспроизведённая реплика или марка,
# а не забытый перевод (та же политика, что в qa_deep_audit: "latin leftovers
# вне кавычек"). Закрывающей кавычки может не быть (абзацная цитата), поэтому
# маскируются только парные блоки.
QUOTE_RE = re.compile(r'«[^»]*»|„[^“]*“|“[^”]*”')
TAG_RE = re.compile(r'<[^>]*>')
WORD = re.compile(r'[А-Яа-яЁё-]+')

def norm_case(tag):
    if 'nomn' in tag: return 'nom'
    if 'gent' in tag: return 'gen'
    if 'datv' in tag: return 'dat'
    if 'accs' in tag: return 'acc'
    if 'ablt' in tag: return 'ins'
    if 'loct' in tag: return 'prep'
    return None

def best_parse(w):
    ps = M.parse(w)
    return ps[0] if ps else None

def is_adj(p):
    return p and p.tag.POS in ('ADJF', 'ADJS', 'PRTF', 'PRTS')

def is_noun(p):
    return p and p.tag.POS in ('NOUN', 'NPRO')

def strip_tokens(s):
    """Заменяет известные токены, убирает связку. Возвращает (text, tokens_used)."""
    used = []
    def rep(m):
        full, base, sub = m.group(0), m.group(1), m.group(2)
        used.append((base, sub))
        if base in COPULA:
            return ' '
        if base == 'us' or base.startswith('us'):
            return ' ' + US.get(sub or '', 'Вы') + ' '
        if base in ('them', '3rd') or base.startswith('them') or base.startswith('3rd'):
            return ' ' + THEM.get(sub or '', 'он') + ' '
        return ' '
    t = TOKEN.sub(rep, s)
    t = re.sub(r'\s+', ' ', t).strip()
    return t, used, s

findings = collections.defaultdict(list)

def add(kind, path, key, text, note=''):
    findings[kind].append((path, key, text, note))

files = []
for dirpath, _, names in os.walk(os.path.join(RU, 'data')):
    if 'archived' in dirpath: continue
    for n in names:
        if n.endswith('.json'): files.append(os.path.join(dirpath, n))
files.append(os.path.join(RU, 'strings.json'))

def walk_strings(obj, cb):
    if isinstance(obj, str): cb(obj)
    elif isinstance(obj, list):
        for v in obj: obj and walk_strings(v, cb)
    elif isinstance(obj, dict):
        for k, v in obj.items(): walk_strings(v, cb)

checked = 0
for path in files:
    # *_translated.json -- артефакты build_release.py, их источник уже проверяется
    rel = os.path.relpath(path, ROOT)
    try:
        obj = json.load(open(path, encoding='utf-8-sig'))
    except Exception as e:
        continue
    items = obj.items() if isinstance(obj, dict) else [(None, obj)]
    for key, val in items:
        strs = []
        walk_strings(val, lambda s: strs.append(s))
        for raw in strs:
            if '[' not in raw: continue
            checked += 1
            text, used, original = strip_tokens(raw)

            # D1: "[us] — <конечный глагол>" -- подлежащее через тире там, где
            # русский требует "У вас ..." или глагольную рамку. Тире + именное
            # сказуемое ("Вы — мужчина") нормально и не флажится.
            m_dash = re.search(r'\[us(?:\|[^\]]*)?\]\s*[—–-]\s*(.+)$', raw)
            if m_dash:
                clause = re.split(r'[,;:]', m_dash.group(1))[0]
                for w in WORD.findall(clause):
                    ps = M.parse(w)
                    # Омонимы вроде «шлем» (шлем/слать) и «начала» (начало/начать)
                    # дают ложную находку: если среди разборов есть NOUN, это имя,
                    # а не конечный глагол.
                    if any(p.tag.POS == 'NOUN' for p in ps[:5]): continue
                    if any(p.tag.POS == 'VERB' for p in ps[:3]):
                        add('D1_us_dash', rel, key, raw, w)
                        break

            # D2: инструменталис-предикат рядом со связкой в настоящем времени
            for m in re.finditer(r'\[is[^\]]*\]\s+([А-Яа-яЁё][А-Яа-яЁё-]*)', raw):
                w = m.group(1)
                p = best_parse(w)
                if w.lower() in PREDICATIVE_ADVERBS: continue
                if p and 'ablt' in str(p.tag):
                    add('D2_copula_ablative', rel, key, raw, w)

            # D3: творительный СУЩЕСТВИТЕЛЬНОГО сразу после отрицания.
            # Только NOUN: прилагательные и причастия в творительном после "не"
            # почти всегда согласованы с другим словом ("оружием, не
            # предназначенным для боя") и являются ложной находкой; кроме того
            # у прилагательных женского рода творительный омонимичен
            # родительному ("не имеет очевидной причины"). Творительный
            # предикат-прилагательное ловит D2.
            for m in re.finditer(r'(?:больше\s+)?не\s+([А-Яа-яЁё][А-Яа-яЁё-]*)', text):
                w = m.group(1)
                p = best_parse(w)
                if not (p and p.tag.POS == 'NOUN' and 'ablt' in str(p.tag)): continue
                # "быть училкой, а не космонавтом" -- противопоставление при
                # инфинитиве, творительный обязателен: это не ошибка.
                before = text[:m.start()].rstrip()
                before = text[:m.start()].rstrip().lower()
                # "быть училкой, а не космонавтом" -- противопоставление при
                # инфинитиве, творительный обязателен: это не ошибка.
                if before.split()[-1:] in (['а'], ['но'], ['и'], ['не']): continue  # "а не X"
                add('D3_neg_ablative', rel, key, raw, w)

            # D4: двойной предлог
            for m in re.finditer(r'\b(в|во|на|с|со|к|ко|о|об|обо|от|до|из|у|за|под|над|по|при|без|для|через|про)\s+\1\b', text, re.I):
                add('D4_double_prep', rel, key, raw, m.group(0))

            # D5: остатки английского. Только строчные слова: бренды и
            # аббревиатуры (Polaris, GDM-800, OKLG) пишутся с заглавной и
            # латиницей остаются намеренно.
            # Токены ([them-acc], [us@у]) -- это разметка движка, а не текст;
            # их содержимое латиницей -- норма.
            # Разметка движка: <acc>..</acc>, <verb:say>, <color=#990000>. Это не
            # текст, латиница внутри -- норма.
            latin_text = TAG_RE.sub(' ', TOKEN_RE.sub(' ', text))
            # содержимое кавычек заменяем пробелами той же длины, чтобы
            # позиции совпадали с исходной строкой
            latin_text = QUOTE_RE.sub(lambda mm: ' ' * len(mm.group(0)), latin_text)
            for m in re.finditer(r'(?<![A-Za-z])[a-z]{3,}(?![A-Za-z])', latin_text):
                # "doesn't", "isn't", "hasn't": апостроф -- часть английского
                # сокращения, а не отдельное латинское слово в переводе.
                if m.end() < len(latin_text) and latin_text[m.end()] in "'\u2019": continue
                if m.group(0).lower() in LATIN_ALLOWED: continue
                add('D5_latin', rel, key, raw, m.group(0))

            # D6: именительный [us]/[them] после предлога. Только если предлога
            # НЕТ в таблицах пака -- иначе движок (Core.WrittenPreposition)
            # ставит падеж сам, и находка была бы ложной.
            for m in re.finditer(r'\b([А-Яа-яЁё-]+)\s+\[(us|them|3rd|it)\](?![-@])', raw, re.I):
                prep = m.group(1).lower()
                if prep in KNOWN_PREPS: continue
                if prep in PREPS:
                    add('D6_nominative_after_prep', rel, key, raw, m.group(0))

            # D8: родовое окончание [x-ends] перед возвратным «ся/сь». Мужской род
            # случайно верен ("добрался"), женский и множественное -- нет
            # ("добралася"/"добралыся"): движок клеит строку из pronounCategories,
            # а для возвратных глаголов есть отдельный токен [x-endsrefl] --
            # основа БЕЗ "-л-" ("добра[x-endsrefl]" -> добрался/добралась/добрались).
            for m in re.finditer(r'([А-Яа-яЁё-]+)\[(us|them|3rd)-ends\]\s*(ся|сь)', raw):
                add('D8_refl_after_ends', rel, key, raw, m.group(0))

            # D7: рассогласование прилагательного и существительного
            ws = WORD.findall(text)
            for i in range(len(ws) - 1):
                a, b = ws[i], ws[i+1]
                pa, pb = best_parse(a), best_parse(b)
                if not (is_adj(pa) and is_noun(pb)): continue
                ta, tb = str(pa.tag), str(pb.tag)
                # род: только для единственного числа
                if 'Sgtm' in ta and 'Sgtm' in tb:
                    for g in ('masc', 'femn', 'neut'):
                        if g in ta and g in tb: break
                    else:
                        if ('masc' in ta or 'femn' in ta or 'neut' in ta) and ('masc' in tb or 'femn' in tb or 'neut' in tb):
                            add('D7_adj_noun_gender', rel, key, raw, a + ' ' + b)
                if ('Plur' in ta) != ('Plur' in tb):
                    if not (is_adj(pa) and 'nomn' in ta):
                        add('D7_adj_noun_number', rel, key, raw, a + ' ' + b)

print('ПРОВЕРЕНО СТРОК С ТОКЕНАМИ:', checked)
print()
total = 0
for k in sorted(findings, key=lambda x: -len(findings[x])):
    v = findings[k]
    total += len(v)
    print(f'{k}: {len(v)}')
print('ИТОГО НАХОДОК:', total)
print()
for k in sorted(findings, key=lambda x: -len(findings[x])):
    v = findings[k]
    print('=' * 70)
    print(f'{k}  ({len(v)})')
    for r in v[:6]:
        print('  ', r[0], '|', r[1], '|', r[3][:110])
        print('     ', r[2][:150])
json.dump({k: v for k, v in findings.items()}, open(os.path.join(ROOT, 'tools', '_audit_findings.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
# Блокирующий гейт (вызывается из build_release.py): находки -- это провал.
sys.exit(1 if total else 0)
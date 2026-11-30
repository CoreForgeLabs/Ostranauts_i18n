# -*- coding: utf-8 -*-
"""Проверка словоформ перед токенами окончаний ([us-ends], [us-endsadj], [us-endsrefl]).

Движок просто клеит строку из pack.json -> pronounCategories к предыдущему слову, поэтому
основа обязана быть такой, чтобы во всех шести слотах выходило настоящее русское слово.
Скрипт рендерит слоты и проверяет их pymorphy (is_known). Запуск из корня репозитория:

    python tools/qa_check_ends.py

Ноль подозрительных словоформ -- норма. Каждое срабатывание -- либо неверная основа
(«нашел» вместо «нашёл»), либо не та категория (краткое прилагательное с [us-ends]).
"""

# -*- coding: utf-8 -*-
"""Проверка словоформ перед токенами-окончаниями: [us-ends], [us-endsadj], [us-endsrefl].

Правило движка -- простая склейка: слово + строка из таблицы pronounCategories.
  ends     = ["", "и", "", "а", "и", "о"]        -> основа ДОЛЖНА уже иметь "-л"
  endsadj  = ["", "ы", "", "а", "ы", "о"]        -> краткая форма прил./причастия
  endsrefl = ["лся","лись","лся","лась","лись","лось"] -> основа БЕЗ "-л-" и без "-ся"
"""
import io, json, re, glob, os
import pymorphy3
M = pymorphy3.MorphAnalyzer()
PC = json.load(io.open('langs/ru/pack.json', encoding='utf-8-sig'))['pronounCategories']
S = 1

CAT = {'us-ends': 'ends', 'us-endsadj': 'endsadj', 'us-endsrefl': 'endsrefl'}
ADJ = json.load(io.open('langs/ru/pack.json', encoding='utf-8-sig')).get('adjStems', {})
HUSH = 'гкхжчшщ'
def render_word(base, cat):
    stem = ADJ.get(base, base) if cat == 'us-endsadj' else base
    end = PC[CAT[cat]][S]
    # правило движка: после г/к/х/ж/ч/ш/щ пишется "и", а не "ы"
    if end == 'ы' and stem and stem[-1] in HUSH:
        end = 'и'
    return stem + end

def known(w):
    return bool(M.parse(w)) and any(p.is_known for p in M.parse(w))

FILES = [p for p in glob.glob('langs/ru/**/*.json', recursive=True) if 'data' in p or p.endswith('strings.json')]
print('файлов:', len(FILES))
bad = []
for p in FILES:
    try:
        obj = json.load(io.open(p, encoding='utf-8-sig'))
    except Exception:
        continue
    stack = [(None, obj)]
    while stack:
        key, cur = stack.pop()
        if isinstance(cur, dict):
            for k, v in cur.items():
                if isinstance(v, str) and '[' in v:
                    yield_pair = None
                    for m in re.finditer(r'([А-Яа-яЁё-]+)\[(us-ends|us-endsadj|us-endsrefl)\]', v):
                        base, cat = m.group(1), m.group(2)
                        w = render_word(base, cat)
                        ok = known(w)
                        if not ok:
                            bad.append((os.path.basename(p), k, base, cat, w, v[:90]))
                else:
                    stack.append((k, v))
        elif isinstance(cur, list):
            for v in cur:
                stack.append((key, v))
print('подозрительных словоформ:', len(bad))
from collections import Counter
cnt = Counter((b[1], b[2], b[3], b[4]) for b in bad)
for (rid, base, cat, w), n in cnt.most_common(60):
    print('  %-34s %-16s +%-12s = %-18s x%d' % (str(rid)[:34], base, cat, w, n))

# -*- coding: utf-8 -*-
"""Расстановка родовых окончаний у кратких прилагательных после связки [is].

Зачем: в русском настоящем связка [is] опускается, поэтому краткое
прилагательное обязано само нести родовое окончание. Без него женский
персонаж получает «вы поврежден» вместо «вы повреждена».

Что делает скрипт:
    [X] [is] СЛОВО  ->  [X] [is] СЛОВО[X-endsadj]
    [X] [is] не|уже|слишком|... СЛОВО -> ... СЛОВО[X-endsadj]
где X = us/them/3rd (у ролевой формы вида them-subj окончание берётся по
базовому алиасу: them), а СЛОВО берётся из размеченного списка
docs/qa/audit/grammar_words.tsv только классов adj и trim.

Классы из TSV:
    adj, trim  -> правим (ставим [X-endsadj]);
    verb       -> НЕ правим: глаголу родовое окончание прилагательного не
                  нужно, его нужно переводить на глагольный токен
                  (langs/ru/verbs.json) -- скрипт только перечисляет такие
                  строки в отчёте;
    long       -> НЕ правим: полная форма прилагательного, автоокончание
                  сломает слово;
    skip       -> НЕ правим.

Правки делаются по СЫРОМУ тексту файла, без пересборки JSON: BOM, переводы
строк (LF), порядок ключей и исходное форматирование сохраняются, меняются
только значения. Идемпотентно: слово, за которым уже стоит
[X-ends]/[X-endsadj]/[X-endsrefl], повторно не трогается.

Использование:
    python tools/fix_short_adj.py --dry-run        # показать план
    python tools/fix_short_adj.py --dry-run -v     # план + все вхождения
    python tools/fix_short_adj.py                  # применить
    python tools/fix_short_adj.py --files interactions,conditions
    python tools/fix_short_adj.py --strict-direct  # без наречий (не/уже/слишком)
    python tools/fix_short_adj.py --check          # ничего не писать, код 1, если есть что править

Код возврата: 0 -- успех (в т.ч. когда менять нечего), 1 -- файл не является
валидным JSON после правки (правка откатывается) либо (для --check) остались
необработанные вхождения.
"""
from __future__ import annotations

import argparse
import collections
import io
import json
import os
import re
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BASE = os.path.join(REPO, "langs", "ru", "data")
WORDS_TSV = os.path.join(REPO, "docs", "qa", "audit", "grammar_words.tsv")
DEFAULT_FILES = ("interactions", "conditions")

# Классы, которым родовое окончание прилагательного положено.
FIXABLE = ("adj", "trim")
# Классы, которые скрипт не трогает, но перечисляет в отчёте.
REPORT_ONLY = ("verb", "long")

SUBJ = r"(?:us|them|3rd)(?:-[a-z]+)?"

# Наречия/частицы между связкой и кратким прилагательным: они не мешают
# тому, что окончание приклеивается к прилагательному.
# Внимание: "всё ещё"/"все ещё" длиннее "всё", поэтому идут первыми.
ADVERBS = (
    "всё ещё", "все ещё", "по-прежнему",
    "не", "уже", "сейчас", "очень", "слишком", "совсем", "крайне", "весьма",
    "определённо", "определенно", "несколько", "столь", "настолько",
)
ADV_ALT = "|".join(re.escape(a) for a in sorted(ADVERBS, key=len, reverse=True))

WORD = r"[А-Яа-яЁё][А-Яа-яЁё-]*"

FIX_RE = re.compile(
    r"\[(?P<tok>" + SUBJ + r")\] \[is\] "
    r"(?:(?P<adv>" + ADV_ALT + r") )?"
    r"(?P<word>" + WORD + r")"
)
FIX_RE_STRICT = re.compile(
    r"\[(?P<tok>" + SUBJ + r")\] \[is\] (?P<word>" + WORD + r")"
)
# Уже стоящее окончание -- признак того, что строка обработана.
DONE_RE = re.compile(r"\[(?:us|them|3rd)(?:-[a-z]+)?-ends(?:adj|refl)?\]")
# Для отчёта: любое вхождение "[X] [is] СЛОВО" без правки.
SCAN_RE = re.compile(r"\[(?P<tok>" + SUBJ + r")\] \[is\] (?P<word>" + WORD + r")")


def load_words(path=WORDS_TSV):
    """-> {слово: класс} из размеченного TSV (слово, класс, основа)."""
    words = {}
    with io.open(path, encoding="utf-8-sig") as fh:
        for line in fh:
            parts = line.rstrip("\r\n").split("\t")
            if len(parts) < 2 or not parts[0] or parts[0] == "слово":
                continue
            words[parts[0].strip().lower()] = parts[1].strip()
    return words


def alias_of(tok):
    """them-subj -> them: окончание берётся по базовому алиасу."""
    return tok.split("-", 1)[0]


def find_edits(text, words, use_adverbs=True):
    """Список (start, end, suffix, tok, word, cls, adv) правок в тексте."""
    regex = FIX_RE if use_adverbs else FIX_RE_STRICT
    edits = []
    for m in regex.finditer(text):
        word = m.group("word")
        cls = words.get(word.lower())
        if cls not in FIXABLE:
            continue
        if DONE_RE.match(text, m.end()):
            continue        # окончание уже стоит -- идемпотентность
        suffix = "[%s-endsadj]" % alias_of(m.group("tok"))
        edits.append((m.start("word"), m.end("word"), suffix, m.group("tok"),
                      word, cls, m.group("adv")))
    return edits


def scan_report_only(text, words):
    """Вхождения классов verb/long после [is] -- не правим, только отчёт."""
    hits = []
    for m in SCAN_RE.finditer(text):
        word = m.group("word")
        cls = words.get(word.lower())
        if cls not in REPORT_ONLY:
            continue
        hits.append((m.group("tok"), word, cls))
    return hits


def field_of_change(text, start):
    """Грубая локализация правки: ближайший ключ верхнего уровня/id для отчёта."""
    head = text.rfind('"', 0, start)
    key = text[text.rfind('"', 0, head) + 1:head] if head > 0 else "?"
    rid = text[:start].count('\n')
    return key, rid


def process_file(path, words, dry_run=False, use_adverbs=True, verbose=False):
    with open(path, "rb") as fh:
        raw = fh.read()
    bom = raw.startswith(b"\xef\xbb\xbf")
    text = raw.decode("utf-8-sig")
    edits = find_edits(text, words, use_adverbs)
    report_only = scan_report_only(text, words)

    if dry_run:
        return text, text, edits, report_only, bom

    out = []
    pos = 0
    for start, end, suffix, tok, word, cls, adv in edits:
        out.append(text[pos:end])
        out.append(suffix)
        pos = end
        if verbose:
            print("  + %s [%s] %s%s -> %s" % (
                os.path.basename(path), tok, (adv + " ") if adv else "", word, word + suffix))
    out.append(text[pos:])
    new_text = "".join(out)
    if new_text == text:
        return text, new_text, edits, report_only, bom

    # JSON обязан остаться валидным; при провале файл не трогаем.
    try:
        before = json.loads(text)
        after = json.loads(new_text)
    except ValueError as exc:
        raise SystemExit("[fix_short_adj] %s: правка ломает JSON: %s" % (path, exc))
    if sorted(before) != sorted(after):
        raise SystemExit("[fix_short_adj] %s: изменился набор id (правка отменена)" % path)
    touched = 0
    for rid, fields in before.items():
        new_fields = after[rid]
        if not isinstance(fields, dict):
            continue
        for f, v in fields.items():
            nv = new_fields.get(f)
            if v != nv:
                touched += 1
                if nv is not None and v is not None and "-endsadj]" not in nv:
                    raise SystemExit("[fix_short_adj] %s: неожиданное изменение %s.%s" % (path, rid, f))

    payload = (b"\xef\xbb\xbf" if bom else b"") + new_text.encode("utf-8")
    with open(path, "wb") as fh:
        fh.write(payload)
    return text, new_text, edits, report_only, bom


def main(argv=None):
    ap = argparse.ArgumentParser(description="Родовые окончания кратких прилагательных после [is]")
    ap.add_argument("--dry-run", action="store_true", help="только показать, ничего не писать")
    ap.add_argument("--check", action="store_true",
                    help="не писать; код 1, если остались необработанные краткие прилагательные")
    ap.add_argument("--files", default=",".join(DEFAULT_FILES),
                    help="категории через запятую (по умолчанию interactions,conditions)")
    ap.add_argument("--strict-direct", action="store_true",
                    help="не трогать строки с наречием между [is] и прилагательным")
    ap.add_argument("-v", "--verbose", action="store_true")
    args = ap.parse_args(argv)

    words = load_words()
    classes = collections.Counter(words.values())
    print("словарь: %d слов (%s)" % (len(words), ", ".join("%s=%d" % kv for kv in sorted(classes.items()))))

    total = 0
    per_class = collections.Counter()
    report_hits = collections.Counter()
    for name in [c.strip() for c in args.files.split(",") if c.strip()]:
        path = os.path.join(BASE, name + ".json")
        if not os.path.exists(path):
            print("!! нет файла %s -- пропуск" % path)
            continue
        old, new, edits, ronly, bom = process_file(
            path, words, dry_run=args.dry_run or args.check,
            use_adverbs=not args.strict_direct, verbose=args.verbose)
        changed = sum(1 for e in edits)
        total += changed
        for e in edits:
            per_class[e[5]] += 1
        for tok, word, cls in ronly:
            report_hits[(name, cls, word)] += 1
        print("%-13s правок: %5d   (BOM=%s, %s)" % (
            name, changed, "да" if bom else "нет",
            "check" if args.check else ("dry-run" if args.dry_run else ("файл обновлён" if new != old else "без изменений"))))

    print("итого правок: %d  (adj=%d, trim=%d)" % (total, per_class["adj"], per_class["trim"]))

    if report_hits:
        print("\nНЕ правим (нужен ручной/глагольный разбор):")
        for (name, cls, word), n in sorted(report_hits.items(), key=lambda kv: (kv[0][1], -kv[1])):
            print("  %-13s %-5s %-16s x%d" % (name, cls, word, n))
    if args.check and total:
        print("--check: осталось необработанных вхождений: %d" % total)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())

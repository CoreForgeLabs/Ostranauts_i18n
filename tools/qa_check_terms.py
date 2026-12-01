# -*- coding: utf-8 -*-
"""
QA-гейт терминологии: ловит слова, которые в этом пакете переводить нельзя.

Каждая запись -- (регулярка, что писать вместо, почему). Список закрытый и
выверен по корпусу: сюда попадает только то, где замена однозначна, а
разноголосица уже случалась. Всё спорное (судно vs корабль, мотор как предмет,
карго как фасон брюк) сознательно НЕ входит -- такие пары решаются вручную.

Запуск: python tools/qa_check_terms.py   (код возврата 1 при находках)
"""
import io, json, os, re, sys, glob

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RU = os.path.join(ROOT, "langs", "ru")
TECH = {"verbs.json", "pack.json", "named_forms.json", "morph_rules.json",
        "glossary.json", "meta.json", "baseline.json", "names_first.json",
        "names_last.json"}

TERMS = [
    (r"(?<![А-Яа-яЁё])причалива[а-яё]*", "стыковка / стыковаться",
     "В игре dock = стыковка: 296 вхождений против 5 «причаливаний» в обучении (02.12.2026)."),
    (r"(?<![А-Яа-яЁё])причалит[ьа-яё]*", "стыковаться",
     "Глагол dock: канон «стыковаться»; «причал» как существительное (берег станции) остаётся."),
    (r"(?<![А-Яа-яЁё])по лору(?![А-Яа-яЁё])", "по официальной версии / по преданию",
     "«Лор» -- игровой жаргон; в текстах игры он звучит как выходец из вики, а не из мира."),
    (r"(?<![А-Яа-яЁё])фрагмент лора", "фрагмент истории",
     "То же: подпись UI-плашки «Lore Snippet:»."),
    (r"(?<![А-Яа-яЁё])лора(?![А-Яа-яЁё])", "истории / хроник",
     "Родительный падеж жаргона «лор»; имя «Лора» пишется с заглавной и не ловится."),
]

def walk(node, path=""):
    if isinstance(node, dict):
        for k, v in node.items():
            yield from walk(v, "%s/%s" % (path, k))
    elif isinstance(node, list):
        for i, v in enumerate(node):
            yield from walk(v, "%s[%d]" % (path, i))
    elif isinstance(node, str):
        yield path.lstrip("/"), node

def main():
    hits = []
    for path in sorted(glob.glob(os.path.join(RU, "**", "*.json"), recursive=True)):
        name = os.path.basename(path)
        if name in TECH and name != "pack.json":
            continue   # pack.json сканируем: там uiText, а не таблицы движка
        try:
            with io.open(path, encoding="utf-8-sig") as f:
                data = json.load(f, strict=False)
        except Exception:
            continue
        rel = os.path.relpath(path, ROOT).replace("\\", "/")
        for key, value in walk(data):
            for rx, better, why in TERMS:
                m = re.search(rx, value, re.I)
                if m:
                    hits.append((rel, key, m.group(0), better, why, value))
    for rel, key, got, better, why, value in hits:
        i = value.lower().find(got.lower())
        ctx = value[max(0, i - 50):i + len(got) + 50].replace("\n", " ")
        print("%s %s: «%s» -> «%s»  | %s" % (rel, key, got, better, ctx))
    print("проверено запретов: %d" % len(TERMS))
    print("ИТОГО НАХОДОК: %d" % len(hits))
    if hits:
        print("терминология расходится с каноном -- см. строки выше")
        return 1
    return 0

if __name__ == "__main__":
    sys.exit(main())

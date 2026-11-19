#!/usr/bin/env python3
"""Раскладка списка благодарностей Boosty из одного файла.

Источник: readme/boosty_supporters.json
Приёмники:
  README.md                               (markdown "- **Тир:** имена")
  docs/notes/workshop_description.bbcode  (bbcode "[*] [b]Тир:[/b] имена")
  tools/prepare_workshop.py               (тот же bbcode внутри строкового литерала)
  langs/ru/data/credits.json              (экран благодарностей в игре, aModCredits)

Правится только JSON. Скрипт идемпотентен: повторный запуск ничего не меняет.
Уровень давно записанных не пересчитывается -- имена только добавляются.

  python sync_supporters.py          разложить список по файлам
  python sync_supporters.py --check  только проверить, разошлись ли копии

Режим --check нужен после массовых прогонов по тексту: если имена в credits.json
переписались (такое уже случалось), копии разойдутся и проверка вернёт код 1.
"""
import io
import json
import os
import sys

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
SOURCE = os.path.join(SCRIPT_DIR, "readme", "boosty_supporters.json")
HEADER = "Благодарности экипажу (Boosty)"
CREDITS = os.path.join(SCRIPT_DIR, "langs", "ru", "data", "credits.json")
CHECK = "--check" in sys.argv[1:]

DRIFT = []


def load_tiers():
    with io.open(SOURCE, encoding="utf-8-sig") as f:
        data = json.load(f)
    tiers = data["tiers"]
    seen = set()
    for t in tiers:
        if not t.get("label") or not t.get("members"):
            raise SystemExit("подозрительная запись в %s: %r" % (SOURCE, t))
        for name in t["members"]:
            if name in seen:
                raise SystemExit("дубль в списке благодарностей: %r" % name)
            seen.add(name)
    return tiers


def render_md(tiers):
    return ["- **%s:** %s" % (t["label"], ", ".join(t["members"])) for t in tiers]


def render_bbcode(tiers):
    return ["[*] [b]%s:[/b] %s" % (t.get("label_bbcode") or t["label"], ", ".join(t["members"]))
            for t in tiers]


def replace_block(lines, is_item, new_items):
    start = None
    for i, line in enumerate(lines):
        if is_item(line):
            start = i
            break
    if start is None:
        raise SystemExit("не нашёл блок благодарностей (%s)" % HEADER)
    end = start
    while end < len(lines) and is_item(lines[end]):
        end += 1
    return lines[:start] + [line + "\n" for line in new_items] + lines[end:]


def report(path, changed):
    where = os.path.relpath(path, SCRIPT_DIR)
    if not changed:
        print("  совпадает: " + where)
        return
    if CHECK:
        print("  РАСХОДИТСЯ: " + where)
        DRIFT.append(where)
    else:
        print("  обновлён: " + where)


def sync(path, is_item, new_items):
    with io.open(path, encoding="utf-8-sig", newline="") as f:
        lines = f.readlines()
    header_at = None
    for i, line in enumerate(lines):
        if HEADER in line:
            header_at = i
            break
    if header_at is None:
        raise SystemExit("в %s нет заголовка %r" % (path, HEADER))
    head, tail = lines[: header_at + 1], lines[header_at + 1:]
    merged = replace_block(tail, is_item, new_items)
    changed = merged != tail
    if changed and not CHECK:
        with io.open(path, "w", encoding="utf-8", newline="") as f:
            f.writelines(head + merged)
    report(path, changed)


def sync_credits(tiers):
    payload = {"aModCredits": {}}
    for t in tiers:
        payload["aModCredits"][t.get("label_credits") or t["label"].upper()] = list(t["members"])
    text = json.dumps(payload, ensure_ascii=False, indent=2) + "\n"
    old = None
    if os.path.exists(CREDITS):
        with io.open(CREDITS, encoding="utf-8-sig") as f:
            old = f.read()
    changed = old != text
    if changed and not CHECK:
        with io.open(CREDITS, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
    report(CREDITS, changed)


def main():
    tiers = load_tiers()
    print("источник: %s (%d тира, %d имён)" % (
        os.path.relpath(SOURCE, SCRIPT_DIR), len(tiers), sum(len(t["members"]) for t in tiers)))
    targets = [
        (os.path.join(SCRIPT_DIR, "README.md"), lambda l: l.startswith("- **"), render_md(tiers)),
        (os.path.join(SCRIPT_DIR, "docs", "notes", "workshop_description.bbcode"), lambda l: l.startswith("[*] [b]"), render_bbcode(tiers)),
        (os.path.join(SCRIPT_DIR, "tools", "prepare_workshop.py"), lambda l: l.startswith("[*] [b]"), render_bbcode(tiers)),
    ]
    for path, is_item, items in targets:
        if not os.path.exists(path):
            print("  пропущен (нет файла): " + os.path.relpath(path, SCRIPT_DIR))
            continue
        sync(path, is_item, items)
    sync_credits(tiers)
    if DRIFT:
        print("РАСХОЖДЕНИЕ в %d файл(ах): запусти python sync_supporters.py" % len(DRIFT))
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())

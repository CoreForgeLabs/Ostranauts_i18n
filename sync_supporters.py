#!/usr/bin/env python3
"""Раскладка списка благодарностей Boosty из одного файла.

Источник: readme/boosty_supporters.json
Приёмники:
  README.md                          (markdown-список "- **Тир:** имена")
  docs/notes/workshop_description.bbcode  (bbcode "[*] [b]Тир:[/b] имена")
  tools/prepare_workshop.py          (тот же bbcode внутри строкового литерала)

Правится только JSON. Скрипт идемпотентен: повторный запуск ничего не меняет.
"""
import io
import json
import os
import sys

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
SOURCE = os.path.join(SCRIPT_DIR, "readme", "boosty_supporters.json")
HEADER = "Благодарности экипажу (Boosty)"


def load_tiers():
    with io.open(SOURCE, encoding="utf-8-sig") as f:
        data = json.load(f)
    tiers = data["tiers"]
    for t in tiers:
        if not t.get("label") or not t.get("members"):
            raise SystemExit("подозрительная запись в %s: %r" % (SOURCE, t))
    return tiers


def render_md(tiers):
    out = []
    for t in tiers:
        out.append("- **%s:** %s" % (t["label"], ", ".join(t["members"])))
    return out


def render_bbcode(tiers):
    out = []
    for t in tiers:
        label = t.get("label_bbcode") or t["label"]
        out.append("[*] [b]%s:[/b] %s" % (label, ", ".join(t["members"])))
    return out


def replace_block(lines, is_item, new_items):
    """Находит первый блок подряд идущих строк-элементов и заменяет его."""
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
    if changed:
        with io.open(path, "w", encoding="utf-8", newline="") as f:
            f.writelines(head + merged)
    print(("  обновлён: " if changed else "  без изменений: ") + os.path.relpath(path, SCRIPT_DIR))


def main():
    tiers = load_tiers()
    targets = [
        (os.path.join(SCRIPT_DIR, "README.md"),
         lambda l: l.startswith("- **"),
         render_md(tiers)),
        (os.path.join(SCRIPT_DIR, "docs", "notes", "workshop_description.bbcode"),
         lambda l: l.startswith("[*] [b]"),
         render_bbcode(tiers)),
        (os.path.join(SCRIPT_DIR, "tools", "prepare_workshop.py"),
         lambda l: l.startswith("[*] [b]"),
         render_bbcode(tiers)),
    ]
    print("источник: %s (%d тира)" % (os.path.relpath(SOURCE, SCRIPT_DIR), len(tiers)))
    missing = 0
    for path, is_item, items in targets:
        if not os.path.exists(path):
            print("  пропущен (нет файла): " + os.path.relpath(path, SCRIPT_DIR))
            missing += 1
            continue
        sync(path, is_item, items)
    total = sum(len(t["members"]) for t in tiers)
    print("итого имён: %d" % total)
    return 0


if __name__ == "__main__":
    sys.exit(main())

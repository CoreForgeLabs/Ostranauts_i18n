#!/usr/bin/env python3
"""Раскладка списка благодарностей Boosty из одного файла.

Источник: readme/boosty_supporters.json
Приёмники:
  README.md                               (markdown "- **Тир:** имена")
  docs/notes/workshop_description.bbcode  (bbcode "[*] [b]Тир:[/b] имена")
  tools/prepare_workshop.py               (тот же bbcode внутри строкового литерала)
  langs/ru/data/credits.json              (экран благодарностей в игре, aModCredits)
  readme/Инструкция.txt                   (бортовой манифест в инструкции)
  build_release.py                        (запасной текст инструкции, если файла нет)
  plugin/OstraI18n/MenuLanguageAstronaut.cs (запасной манифест, если credits.json не прочитан)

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


def manifest_items(tiers):
    """Строки бортового манифеста для текстовых инструкций."""
    items = []
    for t in tiers:
        items.append("• %s:" % (t.get("label_credits") or t["label"].upper()))
        items.append("  " + ", ".join(t["members"]))
        items.append("")
    return items


def sync_manifest(path, tiers):
    """Manifest is the block between its heading and the closing thanks line."""
    with io.open(path, encoding="utf-8-sig", newline="") as f:
        lines = f.readlines()
    header_at = next((i for i, line in enumerate(lines) if "БОРТОВОЙ МАНИФЕСТ" in line), None)
    if header_at is None:
        raise SystemExit("в %s нет заголовка бортового манифеста" % path)
    start = header_at + 1
    end = next((i for i in range(start, len(lines)) if lines[i].startswith("Сердечная благодарность")), None)
    if end is None:
        raise SystemExit("в %s не найден конец бортового манифеста" % path)
    nl = "\r\n" if lines[header_at].endswith("\r\n") else "\n"
    new_block = [item + nl for item in manifest_items(tiers)]
    changed = lines[start:end] != new_block
    if changed and not CHECK:
        with io.open(path, "w", encoding="utf-8", newline="") as f:
            f.writelines(lines[:start] + new_block + lines[end:])
    report(path, changed)


def render_fallback_cs(tiers):
    colors = ["#ffd700", "#00e5ff", "#ffaa33", "#88c0d0", "#ffcc00", "#ffffff"]
    out = []
    for idx, t in enumerate(tiers):
        label = (t.get("label_credits") or t["label"].upper()).replace("\\", "\\\\").replace(chr(34), "\\" + chr(34))
        names = ", ".join(t["members"]).replace("\\", "\\\\").replace(chr(34), "\\" + chr(34))
        color = colors[idx % len(colors)]
        ending = ";" if idx == len(tiers) - 1 else " +"
        out.append("                    " + chr(34) + "<color=" + color + "><b>• " + label + ":</b></color> <color=#ffffff>" + names + "</color>" + chr(92) + "n" + chr(92) + "n" + chr(34) + ending)
    return out


def sync_fallback_cs(path, tiers):
    """Update the fallback used only when credits.json cannot be read."""
    with io.open(path, encoding="utf-8-sig", newline="") as f:
        lines = f.readlines()
    guard_at = next((i for i, line in enumerate(lines) if "if (string.IsNullOrEmpty(creditsBody))" in line), None)
    if guard_at is None:
        raise SystemExit("в %s не найден запасной блок благодарностей" % path)
    assign_at = next((i for i in range(guard_at + 1, len(lines)) if lines[i].strip() == "creditsBody ="), None)
    if assign_at is None:
        raise SystemExit("в %s не найдено присваивание creditsBody" % path)
    end = next((i for i in range(assign_at + 1, len(lines)) if lines[i].rstrip().endswith(chr(34) + ";")), None)
    if end is None:
        raise SystemExit("в %s не найден конец запасного блока благодарностей" % path)
    nl = "\r\n" if lines[assign_at].endswith("\r\n") else "\n"
    new_block = [lines[assign_at].rstrip("\r\n") + nl] + [line + nl for line in render_fallback_cs(tiers)]
    changed = lines[assign_at:end + 1] != new_block
    if changed and not CHECK:
        with io.open(path, "w", encoding="utf-8", newline="") as f:
            f.writelines(lines[:assign_at] + new_block + lines[end + 1:])
    report(path, changed)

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
    sync_manifest(os.path.join(SCRIPT_DIR, "readme", "Инструкция.txt"), tiers)
    sync_manifest(os.path.join(SCRIPT_DIR, "build_release.py"), tiers)
    sync_fallback_cs(os.path.join(SCRIPT_DIR, "plugin", "OstraI18n", "MenuLanguageAstronaut.cs"), tiers)
    if DRIFT:
        print("РАСХОЖДЕНИЕ в %d файл(ах): запусти python sync_supporters.py" % len(DRIFT))
        return 1
    return 0

if __name__ == "__main__":
    sys.exit(main())

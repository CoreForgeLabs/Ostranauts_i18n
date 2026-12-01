#!/usr/bin/env python3
"""Собирает langs/ru/cond_names.json -- карту "английское имя состояния -> русское".

Зачем: часть интерфейса приходит готовым текстом, а не ссылкой на объект.
Подпись черты в подсказке создания персонажа игра пишет как "<b>Gregarious</b>"
прямо в строке, поэтому оверлей контента (он правит поля объектов) до неё не
достаёт, и подпись остаётся английской. Плагин (UiStrings) переводит такие
строки по этой карте, сохраняя разметку.

Откуда берётся карта:
  EN имя  -- ванильные данные игры: data/conditions/*.json, поле strNameFriendly
             у записи с strName = <идентификатор состояния>;
  RU имя  -- наш оверлей langs/ru/data/conditions.json[<идентификатор>].strNameFriendly.

Совпадение по идентификатору, а не по тексту: одно и то же имя ("Shy") может
принадлежать разным состояниям с разными переводами, и наоборот.

Запуск:  python tools/gen_cond_names.py [--game <путь к Ostranauts>] [--check]
  --check  только показать статистику и конфликты, ничего не писать.
"""
import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "tools"))
try:
    from game_path import find_game_dir
except Exception:  # игра может быть указана аргументом
    def find_game_dir():
        return os.environ.get("OSTRANAUTS_DIR", "")

DEFAULT_GAME = r"C:\Game\steamapps\steamapps\common\Ostranauts"


def load_json(path):
    with open(path, encoding="utf-8-sig") as f:
        return json.load(f)


def collect_en_names(cond_dir):
    """strName -> strNameFriendly из ванильных файлов условий."""
    names = {}

    def walk(node):
        if isinstance(node, list):
            for item in node:
                walk(item)
            return
        if not isinstance(node, dict):
            return
        name = node.get("strName")
        friendly = node.get("strNameFriendly")
        if isinstance(name, str) and isinstance(friendly, str) and friendly.strip():
            names.setdefault(name, friendly.strip())
        for value in node.values():
            if isinstance(value, (dict, list)):
                walk(value)

    for entry in sorted(os.listdir(cond_dir)):
        if not entry.endswith(".json"):
            continue
        try:
            walk(load_json(os.path.join(cond_dir, entry)))
        except Exception as exc:  # битый файл не должен валить генерацию
            print("  пропуск %s: %s" % (entry, exc))
    return names


def build_map(en_names, overlay):
    """EN имя -> RU имя по большинству голосов (одно имя у разных состояний)."""
    votes = {}
    for cond_id, fields in overlay.items():
        if not isinstance(fields, dict):
            continue
        ru = fields.get("strNameFriendly")
        if not isinstance(ru, str) or not ru.strip():
            continue
        en = en_names.get(cond_id)
        if not en:
            continue
        ru = ru.strip()
        if en == ru or len(ru) > 60:
            continue
        votes.setdefault(en, {})
        votes[en][ru] = votes[en].get(ru, 0) + 1

    result, conflicts = {}, []
    for en, counter in votes.items():
        ranked = sorted(counter.items(), key=lambda kv: -kv[1])
        result[en] = ranked[0][0]
        if len(ranked) > 1:
            conflicts.append((en, ranked))
    return result, conflicts


def main():
    game = DEFAULT_GAME
    check = "--check" in sys.argv
    if "--game" in sys.argv:
        game = sys.argv[sys.argv.index("--game") + 1]
    elif not os.path.isdir(game):
        game = find_game_dir()

    cond_dir = os.path.join(game, "Ostranauts_Data", "StreamingAssets", "data", "conditions")
    overlay_path = os.path.join(ROOT, "langs", "ru", "data", "conditions.json")
    out_path = os.path.join(ROOT, "langs", "ru", "cond_names.json")

    if not os.path.isdir(cond_dir):
        print("нет каталога условий: %s" % cond_dir)
        return 1
    en_names = collect_en_names(cond_dir)
    overlay = load_json(overlay_path)
    result, conflicts = build_map(en_names, overlay)

    print("состояний в данных игры: %d" % len(en_names))
    print("имён в карте EN->RU: %d" % len(result))
    print("конфликтов (одно EN имя, разные переводы): %d" % len(conflicts))
    for en, ranked in conflicts[:10]:
        variants = " / ".join("%s(%d)" % (ru, n) for ru, n in ranked[:3])
        print("  %s -> %s" % (en, variants))
    if check:
        return 0

    # Ручные правки поверх автогенерации: файл tools/cond_names_overrides.json (не в поставке).
    # Он существует потому, что часть имён в интерфейсе отполирована вручную (форматы
    # «Завершено:», «Найдено улик», склонения, ё) и автогенерация снесла бы их.
    # Порядок: сначала карта из данных игры, затем overrides перекрывают её.
    over_path = os.path.join(ROOT, "tools", "cond_names_overrides.json")
    if os.path.isfile(over_path):
        over = load_json(over_path).get("overrides") or {}
        if isinstance(over, dict) and over:
            result.update(dict((k, v) for k, v in over.items() if isinstance(v, str) and v))
            print("наложено ручных правок (overrides): %d" % len(over))
    if check:
        return 0

    # Формат файла в репозитории: UTF-8 без BOM, LF, indent=2, ключи в порядке
    # генерации, без завершающего перевода строки. Держим его байт-в-байт, чтобы
    # перегенерация не раздувала diff на весь файл.
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(result, f, ensure_ascii=False, indent=2)
    print("записано: %s (%d байт)" % (out_path, os.path.getsize(out_path)))
    return 0


if __name__ == "__main__":
    sys.exit(main())

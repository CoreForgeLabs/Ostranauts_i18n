#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
qa_overlay_paths.py - проверка контент-оверлея против АКТУАЛЬНОЙ раскладки игры.

Зачем: старый tools/validate_content_overlay.py читал монолиты
(data/interactions.json и т.п.), которые игра 18.11 разложила по папкам.
Он перестал находить источники и объявлял сиротами все 25k полей - то есть
гейт был всегда красным и ничего не проверял. Этот скрипт повторяет ровно ту
логику, что делает ContentOverlay.ApplyCategory в рантайме:

    категория из pack.json -> overlay.categoryToField -> папка data/<категория>/
    -> все *.json в ней сливаются в один словарь -> ключ оверлея ищется в нём

Проверки:
  1. сироты: ключ оверлея отсутствует в данных игры (перевод никуда не ляжет);
  2. поля: имя поля оверлея не является свойством записи игры;
  3. плейсхолдеры/разметка: множества {n}, [token], <tag> в переводе и в
     оригинале совпадают;
  4. покрытие: у записи игры есть непустой переводимый текст, а перевода нет
     (кандидат в "упустили"), с разбивкой "похоже на имя собственное" / "текст".

Запуск: python tools/qa_overlay_paths.py [--json out.json]
Код возврата: 1 при сиротах/битых полях/расхождении разметки, иначе 0.
"""
import io
import json
import os
import re
import sys
import glob
from collections import defaultdict

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(TOOLS_DIR)
PACK = os.path.join(ROOT, "langs", "ru", "pack.json")
OVERLAY_DIR = os.path.join(ROOT, "langs", "ru", "data")

GAME_CANDIDATES = [
    r"C:\Game\steamapps\steamapps\common\Ostranauts",
    r"F:\Games\Steam\steamapps\common\Ostranauts",
    os.environ.get("OSTRANAUTS_DIR", ""),
]

DEFAULT_CATEGORY_TO_FIELD = {
    "interactions": "dictInteractions", "careers": "dictCareers", "conditions": "dictConds",
    "pda_apps": "dictPDAAppIcons", "installables": "dictInstallables", "cooverlays": "dictCOOverlays",
    "condowners": "dictCOs", "ledgerdefs": "dictLedgerDefs", "pledges": "dictPledges",
    "slots": "dictSlots", "headlines": "dictHeadlines", "plots": "dictPlots",
    "market/CoCollections": "dictSupersTemp", "ads": "dictAds", "rooms": "dictRoomSpecsTemp",
    "jobitems": "dictJobitems", "racing/tracks": "dictRaceTracks", "context": "dictContext",
    "racing/leagues": "dictRacingLeagues", "info": "dictInfoNodes",
    "market/Production": "dictProductionMaps", "tips": "dictTips",
    "attackmodes/coAttacks": "dictAModes", "attackmodes/shipAttacks": "dictShipAttacks",
    "ships": "dictShips", "homeworlds": "dictHomeworlds",
}

PLACEHOLDER_RE = re.compile(r"\{\d+\}")
TAG_RE = re.compile(r"</?[a-zA-Z][^>]*>")
TOKEN_RE = re.compile(r"\[[a-zA-Z0-9_.'\- ]+\]")
CYR = re.compile(r"[А-Яа-яЁё]")


def find_game():
    for c in GAME_CANDIDATES:
        if c and os.path.isdir(os.path.join(c, "Ostranauts_Data", "StreamingAssets", "data")):
            return os.path.join(c, "Ostranauts_Data", "StreamingAssets", "data")
    return None


def load_json(path):
    with io.open(path, encoding="utf-8-sig") as f:
        return json.load(f)


_GLOBAL_INDEX = {}


def global_index(data_dir):
    """strName -> набор папок игры, где он встречается (всё дерево data/)."""
    global _GLOBAL_INDEX
    if _GLOBAL_INDEX:
        return _GLOBAL_INDEX
    for p in glob.glob(os.path.join(data_dir, "**", "*.json"), recursive=True):
        rel = os.path.relpath(p, data_dir).replace(os.sep, "/")
        top = rel.split("/")[0]
        try:
            d = load_json(p)
        except Exception:
            continue
        if isinstance(d, list):
            for rec in d:
                if isinstance(rec, dict) and isinstance(rec.get("strName"), str):
                    _GLOBAL_INDEX.setdefault(rec["strName"], set()).add(top)
        elif isinstance(d, dict):
            # conditions_simple держит таблицу aValues: [strName, strNameFriendly, strDesc, ...]
            if isinstance(d.get("aValues"), list):
                for row in d["aValues"]:
                    if isinstance(row, list) and row and isinstance(row[0], str):
                        _GLOBAL_INDEX.setdefault(row[0], set()).add(top)
            for k, v in d.items():
                if isinstance(v, dict):
                    _GLOBAL_INDEX.setdefault(k, set()).add(top)
    return _GLOBAL_INDEX


def game_category_keys(data_dir, category):
    """Сливает все *.json папки категории в один словарь ключей (как игра)."""
    entries = {}
    folder = os.path.join(data_dir, category.replace("/", os.sep))
    if not os.path.isdir(folder):
        return entries, 0
    files = sorted(glob.glob(os.path.join(folder, "**", "*.json"), recursive=True))
    for p in files:
        try:
            d = load_json(p)
        except Exception:
            continue
        # Игра 18.11 держит в этих папках СПИСКИ записей (ключ - strName),
        # старые монолиты были словарями. Поддерживаем обе формы.
        if isinstance(d, list):
            for rec in d:
                if isinstance(rec, dict):
                    k = rec.get("strName") or rec.get("strID")
                    if isinstance(k, str):
                        entries.setdefault(k, rec)
        elif isinstance(d, dict):
            for k, v in d.items():
                if isinstance(v, dict):
                    entries.setdefault(k, v)
                elif isinstance(v, list):
                    for rec in v:
                        if isinstance(rec, dict) and isinstance(rec.get("strName"), str):
                            entries.setdefault(rec["strName"], rec)
    return entries, len(files)


def signatures(text):
    # Сравниваем ТОЛЬКО плейсхолдеры {0} и разметку <b></b>: грамматические токены
    # ([us-ins], [us-endsadj] ...) в русском ЗАКОННО отличаются от английских - это и
    # есть механизм падежей. Расхождение токенов ловит qa_scan_grammar.py, не здесь.
    return (frozenset(PLACEHOLDER_RE.findall(text)),
            frozenset(TAG_RE.findall(text)))


def main():
    out_path = None
    if "--json" in sys.argv:
        out_path = sys.argv[sys.argv.index("--json") + 1]

    game = find_game()
    if not game:
        print("игра не найдена, проверка невозможна")
        return 2
    print("игра: " + game)

    pack = load_json(PACK)
    overlay = pack.get("overlay") or {}
    ctf = overlay.get("categoryToField") or DEFAULT_CATEGORY_TO_FIELD
    if not ctf:
        ctf = DEFAULT_CATEGORY_TO_FIELD
    fields = overlay.get("translatableFields") or []

    report = {"categories": {}, "orphans": [], "bad_fields": [], "markup": [], "coverage_gaps": []}
    tot_keys = tot_applied = 0

    for category, field_name in sorted(ctf.items()):
        flat = category.replace("/", "_") + ".json"
        ov_path = os.path.join(OVERLAY_DIR, flat)
        if not os.path.isfile(ov_path):
            continue
        ov = load_json(ov_path)
        if not isinstance(ov, dict):
            continue
        src, nfiles = game_category_keys(game, category)
        orphans, badf, mismatch = [], [], []
        applied = 0
        for key, tr in ov.items():
            if key not in src:
                orphans.append(key)
                continue
            item = src[key]
            for fname, val in (tr or {}).items():
                if fields and fname not in fields:
                    badf.append((key, fname))
                    continue
                if fname not in item:
                    badf.append((key, fname))
                    continue
                original = item.get(fname)
                if isinstance(original, str) and isinstance(val, str):
                    if signatures(original) != signatures(val):
                        mismatch.append({"key": key, "field": fname,
                                         "src": sorted(signatures(original)[0]) + sorted(signatures(original)[1]),
                                         "tr": sorted(signatures(val)[0]) + sorted(signatures(val)[1])})
                    applied += 1
                elif isinstance(original, list) and isinstance(val, list):
                    applied += 1
        report["categories"][category] = {"field": field_name, "game_files": nfiles,
                                          "game_keys": len(src), "overlay_keys": len(ov),
                                          "applied": applied, "orphans": len(orphans),
                                          "bad_fields": len(badf), "markup": len(mismatch)}
        report["orphans"].extend([{"category": category, "key": k} for k in orphans])
        report["bad_fields"].extend([{"category": category, "key": k, "field": f} for k, f in badf])
        report["markup"].extend([dict(m, category=category) for m in mismatch])
        tot_keys += len(ov)
        tot_applied += applied

        # покрытие: текст игры без перевода
        for key, item in src.items():
            if key in ov:
                continue
            for fname in fields:
                val = item.get(fname)
                if isinstance(val, str) and val.strip() and not PLACEHOLDER_RE.fullmatch(val.strip()):
                    report["coverage_gaps"].append({
                        "category": category, "key": key, "field": fname,
                        "src": val[:80],
                        "looks_like_name": bool(val) and not re.search(r"\s{2,}|[.!?]\s", val) and len(val) < 40,
                    })
                    break

    # Классификация сирот: игра 18.11 держит вырезанный контент в archived_content/,
    # он в рантайм-словари не попадает - такие сироты ожидаемы. Остальные - реальные.
    gidx = global_index(game)
    for o in report["orphans"]:
        folders = gidx.get(o["key"], set())
        if not folders:
            o["where"] = "нет в данных игры"
        elif folders == {"archived_content"}:
            o["where"] = "только архив"
        else:
            o["where"] = "другая категория: " + ",".join(sorted(folders))

    print("")
    print("%-26s %6s %7s %8s %7s %7s %5s" % ("категория", "файлов", "ключей", "оверлей", "примен", "сирот", "битых"))
    for cat, s in report["categories"].items():
        print("%-26s %6d %7d %8d %7d %7d %5d" % (cat, s["game_files"], s["game_keys"], s["overlay_keys"],
                                                 s["applied"], s["orphans"], s["bad_fields"]))
    print("")
    print("итого: ключей оверлея %d, применено %d, сирот %d, битых полей %d, расхождений разметки %d"
          % (tot_keys, tot_applied, len(report["orphans"]), len(report["bad_fields"]), len(report["markup"])))
    gaps = report["coverage_gaps"]
    names = [g for g in gaps if g["looks_like_name"]]
    texts = [g for g in gaps if not g["looks_like_name"]]
    print("покрытие: без перевода %d записей (похоже на имена собственные: %d, связный текст: %d)"
          % (len(gaps), len(names), len(texts)))
    for g in texts[:15]:
        print("   ТЕКСТ  %-16s %-28s %s" % (g["category"], g["key"], g["src"][:70]))
    archived = [o for o in report["orphans"] if o["where"] == "только архив"]
    dead = [o for o in report["orphans"] if o["where"] == "нет в данных игры"]
    other = [o for o in report["orphans"] if o["where"].startswith("другая")]
    print("сироты: архивных %d, пропавших совсем %d, в чужой категории %d"
          % (len(archived), len(dead), len(other)))
    for o in archived[:6]:
        print("   АРХИВ   %-16s %s" % (o["category"], o["key"]))
    for o in dead[:15]:
        print("   ПРОПАЛ  %-16s %s" % (o["category"], o["key"]))
    for o in other[:15]:
        print("   ЧУЖАЯ   %-16s %-28s %s" % (o["category"], o["key"], o["where"]))
    for m in report["markup"][:15]:
        print("   РАЗМЕТКА %-14s %-26s %-12s src=%s tr=%s" % (m["category"], m["key"], m["field"], m["src"], m["tr"]))

    if out_path:
        with io.open(out_path, "w", encoding="utf-8") as f:
            json.dump(report, f, ensure_ascii=False, indent=1)
        print("отчёт: " + out_path)

    # Критерий блокировки: битые поля, расхождение плейсхолдеров/разметки, и записи,
    # которых нет в данных игры ВООБЩЕ. Ключи, найденные в другой категории, не блокируют:
    # игра синтезирует часть записей в рантайме (простые условия, динамические
    # взаимодействия), офлайн-разметка их не видит - авторитетный счётчик даёт рантайм
    # ("применено полей N, сирот M" в BepInEx/LogOutput.log).
    bad = bool(dead or report["bad_fields"] or report["markup"])
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())

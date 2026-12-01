#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""update_report_numbers.py -- пересчёт чисел в документации мода OstraI18n.

Зачем: числа в аудиторских документах (размер релиза, хеши DLL, число записей
оверлея, ключей пака, проверок ядра, находок гейтов) стареют после каждой правки
и раньше обновлялись руками -- с расхождениями. Здесь один источник правды:
скрипт сам считает факты и подставляет их по таблице «маркер -> источник» в
известные места трёх документов:

  ПРАВКА/_аудит/ОТЧЁТ.md      (§1 Итоговое состояние, §2, §Проверяемость)
  docs/notes/ENGINE_MAP.md    (§1 патчи/исходники, §4.1 категории, §5 данные)
  docs/notes/GRAMMAR_RULES.md (§4.3 парадигмы, §5 ограничения, §9 аудит)

Режимы:
  python tools/update_report_numbers.py            # ПОКАЗАТЬ, что изменилось
  python tools/update_report_numbers.py --write    # подставить значения
  python tools/update_report_numbers.py --tests    # пересчитать проверки ядра (dotnet)
  python tools/update_report_numbers.py --gates    # пересчитать гейты (python)
  python tools/update_report_numbers.py --check     # CI: exit 1, если docs расходятся с фактами
  python tools/update_report_numbers.py --stale     # CI: exit 1, если кэш тестов/гейтов старше суток

Почему тесты и гейты по умолчанию берутся из кэша: без флагов скрипт обязан
отрабатывать мгновенно и ничего не запускать. Кэш -- .tmp/report_numbers_cache.json,
его пишут только прогоны с --tests/--gates. Если кэша нет, число помечается «—»,
а маркер пропускается: старое значение в документе не трогается и не врёт молча.
"""

import argparse
import hashlib
import io
import json
import os
import re
import subprocess
import sys
import time
import zipfile
from datetime import datetime

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REPORT = os.path.join(ROOT, "ПРАВКА", "_аудит", "ОТЧЁТ.md")
ENGINE = os.path.join(ROOT, "docs", "notes", "ENGINE_MAP.md")
GRAMMAR = os.path.join(ROOT, "docs", "notes", "GRAMMAR_RULES.md")
CACHE = os.path.join(ROOT, ".tmp", "report_numbers_cache.json")
TESTS_LOG = os.path.join(ROOT, ".tmp", "report_numbers_tests.log")

REL_DIR = os.path.join(ROOT, "Релиз")
PLUGIN_SRC = os.path.join(ROOT, "plugin", "OstraI18n")
CORE_SRC = os.path.join(ROOT, "core", "OstraI18n.Core")
PACK_DIR = os.path.join(ROOT, "langs", "ru")
DATA_DIR = os.path.join(PACK_DIR, "data")
BIN_DIR = os.path.join(PLUGIN_SRC, "bin")

DASH = "—"

VAL = {}      # ключ значения -> вычисленное значение
ERR = {}      # ключ значения -> почему не посчитано


# --------------------------------------------------------------------------
# инфраструктура: пути, json, файлы, кэш
# --------------------------------------------------------------------------
def rel(path):
    try:
        return os.path.relpath(path, ROOT)
    except ValueError:
        return path


def load_json(path):
    with io.open(path, "r", encoding="utf-8-sig") as f:
        return json.load(f)


def sha256_16(data):
    return hashlib.sha256(data).hexdigest().upper()[:16]


def sha256_file_16(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest().upper()[:16]


def count_files(root, ext=None):
    total = 0
    for _dirpath, _dirnames, filenames in os.walk(root):
        for name in filenames:
            if ext is None or name.lower().endswith(ext):
                total += 1
    return total


def load_cache():
    try:
        return load_json(CACHE)
    except Exception:
        return {}


def save_cache(cache):
    os.makedirs(os.path.dirname(CACHE), exist_ok=True)
    with io.open(CACHE, "w", encoding="utf-8", newline="\n") as f:
        json.dump(cache, f, ensure_ascii=False, indent=1, sort_keys=True)
        f.write("\n")


# --------------------------------------------------------------------------
# сбор фактов: релиз, DLL, установка
# --------------------------------------------------------------------------
def collect_release():
    """Релиз: свежий zip, распакованный payload рядом и хеши DLL из САМОГО zip."""
    if not os.path.isdir(REL_DIR):
        raise RuntimeError("нет каталога Релиз")
    zips = [os.path.join(REL_DIR, n) for n in os.listdir(REL_DIR)
            if re.match(r"OstraI18n_v[\d.]+\.zip$", n)]
    if not zips:
        raise RuntimeError("в Релиз нет OstraI18n_v*.zip")
    zips.sort(key=os.path.getmtime)
    zip_path = zips[-1]
    size = os.path.getsize(zip_path)
    with zipfile.ZipFile(zip_path) as z:
        entries = z.namelist()
    VAL["zip_name"] = os.path.basename(zip_path)
    VAL["zip_mb"] = "%.2f" % (size / (1024.0 * 1024.0))
    VAL["zip_bytes"] = str(size)
    VAL["zip_entries"] = str(len(entries))

    payload = os.path.join(REL_DIR, os.path.splitext(os.path.basename(zip_path))[0])
    if os.path.isdir(payload):
        VAL["payload_dir"] = rel(payload)
        plug = os.path.join(payload, "BepInEx_5", "BepInEx", "plugins", "OstraI18n")
        if os.path.isdir(plug):
            VAL["payload_files"] = str(count_files(plug))
            VAL["payload_json"] = str(count_files(plug, ".json"))
            VAL["payload_png"] = str(count_files(plug, ".png"))
            VAL["payload_md"] = str(count_files(plug, ".md"))
    else:
        ERR["payload"] = "распакованного payload нет рядом с zip"

    # хеши DLL берём из ZIP: это неизменяемый артефакт поставки, bin/ пересобирается
    for build in ("BepInEx_5", "BepInEx_6"):
        key = "dll_zip_" + build[-1]
        member = build + "/BepInEx/plugins/OstraI18n/OstraI18n.dll"
        try:
            with zipfile.ZipFile(zip_path) as z:
                VAL[key] = sha256_16(z.read(member))
        except KeyError:
            ERR[key] = "в zip нет " + member
    for build, key in (("Release_v5", "dll_bin_v5"), ("Release_v6", "dll_bin_v6"),
                       ("Debug_v5", "dll_bin_debug")):
        p = os.path.join(BIN_DIR, build, "netstandard2.1", "OstraI18n.dll")
        if os.path.isfile(p):
            VAL[key] = sha256_file_16(p)


def collect_install():
    """Текущий каталог установки. Может быть dev-раскладкой -- так и помечаем."""
    sys.path.insert(0, os.path.join(ROOT, "tools"))
    try:
        import game_path  # noqa: E402
        game = game_path.find_game()
    except Exception as exc:
        ERR["install"] = "game_path: %s" % exc
        return
    if not game:
        ERR["install"] = "установка игры не найдена (tools/game_path.py)"
        return
    inst = os.path.join(game, "BepInEx", "plugins", "OstraI18n")
    if not os.path.isdir(inst):
        ERR["install"] = "нет " + inst
        return
    VAL["game_dir"] = game
    VAL["install_files"] = str(count_files(inst))
    dll = os.path.join(inst, "OstraI18n.dll")
    if os.path.isfile(dll):
        VAL["dll_install"] = sha256_file_16(dll)
        VAL["dll_install_ts"] = datetime.fromtimestamp(
            os.path.getmtime(dll)).strftime("%d.%m.%Y %H:%M")
    # Раскладку узнаём по следам отладочного прогона, а не по каталогу langs:
    # langs/ есть и в релизном payload. Пробы и флаги пишет только debug-сборка,
    # поэтому их наличие -- честный признак dev-раскладки.
    probes = [n for n in ("selftest_data.txt", "grammar_probe.txt", "name_probe.txt",
                          "action_log.txt", "autoload.flag", "autotest.flag")
              if os.path.exists(os.path.join(inst, n))]
    VAL["install_probes"] = ", ".join(probes) if probes else ""
    VAL["install_dev"] = "да" if probes else "нет"


# --------------------------------------------------------------------------
# сбор фактов: данные пака и исходники
# --------------------------------------------------------------------------
def without_comments(mapping):
    return [k for k in mapping if not str(k).startswith("_")]


def collect_pack():
    strings = load_json(os.path.join(PACK_DIR, "strings.json"))
    verbs = load_json(os.path.join(PACK_DIR, "verbs.json"))
    named = load_json(os.path.join(PACK_DIR, "named_forms.json"))
    morph = load_json(os.path.join(PACK_DIR, "morph_rules.json"))
    pack = load_json(os.path.join(PACK_DIR, "pack.json"))
    co = load_json(os.path.join(DATA_DIR, "condowners.json"))
    cond_names = load_json(os.path.join(PACK_DIR, "cond_names.json"))

    VAL["strings_keys"] = str(len(strings))
    VAL["verbs_total"] = str(len(verbs))
    paradigms = without_comments(verbs)
    VAL["verbs_keys"] = str(len(paradigms))
    VAL["named_forms"] = str(len(named))
    VAL["morph_rules"] = str(len(morph))
    VAL["condowners"] = str(len(without_comments(co)))
    VAL["cond_names"] = str(len(cond_names))

    # категории оверлея: имя категории -> файл данных -> число записей
    cats = pack.get("overlay", {}).get("categoryToField", {})
    VAL["overlay_cats"] = str(len(cats))
    overlays = {}
    for cat in cats:
        path = os.path.join(DATA_DIR, cat.replace("/", "_") + ".json")
        if os.path.isfile(path):
            try:
                overlays[cat] = str(len(without_comments(load_json(path))))
            except Exception as exc:
                overlays[cat] = DASH
                ERR["overlay:" + cat] = str(exc)
        else:
            overlays[cat] = DASH
    VAL["overlay"] = overlays

    # числа verbs.json, нужные GRAMMAR_RULES: imp, видовые пары, возвратность
    imp = [k for k in paradigms if isinstance(verbs[k], dict) and "imp" in verbs[k]]
    aspect = [k for k in paradigms if isinstance(verbs[k], dict) and "aspect" in verbs[k]]
    pairs = set()
    for k in aspect:
        pairs.add(tuple(sorted((k, verbs[k]["aspect"]))))
    VAL["verbs_imp"] = str(len(imp))
    VAL["verbs_aspect_links"] = str(len(aspect))
    VAL["verbs_aspect_pairs"] = str(len(pairs))
    refl = 0
    for k in paradigms:
        vf = verbs[k]
        present = vf.get("present") if isinstance(vf, dict) else None
        if not isinstance(present, list):
            continue
        forms = [f for f in present if f]
        if forms and all(f.endswith(("ся", "сь")) for f in forms):
            refl += 1
    VAL["verbs_refl"] = str(refl)

    pron = pack.get("pronounCategories", {})
    VAL["pron_cats"] = str(len(pron))
    VAL["prep_cases"] = str(len(pack.get("prepCases", {})))
    VAL["ui_text"] = str(len(pack.get("uiText", {})))
    VAL["ui_templates"] = str(len(pack.get("uiTemplates", {})))
    VAL["langs_json"] = str(count_files(os.path.join(ROOT, "langs"), ".json"))
    VAL["langs_files"] = str(count_files(os.path.join(ROOT, "langs")))


def collect_code():
    plugin_cs = sorted(n for n in os.listdir(PLUGIN_SRC) if n.endswith(".cs"))
    core_cs = sorted(n for n in os.listdir(CORE_SRC) if n.endswith(".cs"))
    VAL["src_plugin"] = str(len(plugin_cs))
    VAL["src_core"] = str(len(core_cs))

    # таблица патчей -- вызовы TryPatch(h, ...) в Plugin.cs (PatchRunner.ApplyAllCore)
    with io.open(os.path.join(PLUGIN_SRC, "Plugin.cs"), "r", encoding="utf-8-sig") as f:
        plugin_src = f.read()
    VAL["patches"] = str(len(re.findall(r"TryPatch\(h,", plugin_src)))

    # точечные хуки: .Patch( вне Plugin.cs и в скольких классах (файлах) они живут
    hooks = 0
    classes = 0
    for name in plugin_cs:
        if name == "Plugin.cs":
            continue
        with io.open(os.path.join(PLUGIN_SRC, name), "r", encoding="utf-8-sig") as f:
            text = f.read()
        n = text.count(".Patch(")
        if n:
            hooks += n
            classes += 1
    VAL["hooks"] = str(hooks)
    VAL["hook_classes"] = str(classes)


# --------------------------------------------------------------------------
# тесты ядра и гейты (медленно; по умолчанию -- из кэша)
# --------------------------------------------------------------------------
def cache_age_hours(section):
    ts = section.get("ts")
    if not ts:
        return None
    try:
        return round((time.time() - float(ts)) / 3600.0, 1)
    except Exception:
        return None


def run_tests():
    project = os.path.join(ROOT, "core", "OstraI18n.Core.Tests")
    cmd = ["dotnet", "run", "--project", project, "-c", "Release"]
    t0 = time.time()
    proc = subprocess.run(cmd, cwd=ROOT, capture_output=True, text=False, timeout=1800)
    text = (proc.stdout or b"").decode("utf-8", "replace") + \
           (proc.stderr or b"").decode("utf-8", "replace")
    os.makedirs(os.path.dirname(TESTS_LOG), exist_ok=True)
    with io.open(TESTS_LOG, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    passed = len(re.findall(r"(?m)^\s+PASS\b", text))
    failed = len(re.findall(r"(?m)^\s+FAIL\b", text))
    return {
        "ts": time.time(),
        "pass": passed,
        "fail": failed,
        "ok": ("ALL PASS" in text) and failed == 0,
        "secs": round(time.time() - t0, 1),
        "exit": proc.returncode,
        "log": rel(TESTS_LOG),
        "when": datetime.now().strftime("%d.%m.%Y %H:%M"),
    }


GATES = (
    # ключ,   скрипт,                               что значит находка
    ("vco", "tools/validate_content_overlay.py", "ошибки оверлея"),
    ("tvc", "tools/token_vocab_check.py", "аномалии словаря токенов"),
    ("ends", "tools/qa_check_ends.py", "подозрительные словоформы"),
    ("terms", "tools/qa_check_terms.py", "слова-запреты терминологии"),
    ("audit", "tools/grammar_audit.py", "находки D1-D8"),
    ("cov", "tools/qa_check_coverage.py", "покрытие data-оверлея"),
    ("gverify", "tools/grammar_verify.py", "аномалии grammar_verify"),
)


def run_gates():
    out = {}
    for key, script, what in GATES:
        path = os.path.join(ROOT, script)
        if not os.path.isfile(path):
            out[key] = {"error": "нет " + script}
            continue
        t0 = time.time()
        try:
            proc = subprocess.run([sys.executable, path], cwd=ROOT,
                                  capture_output=True, text=False, timeout=1800)
        except Exception as exc:
            out[key] = {"error": "%s: %s" % (script, exc)}
            continue
        text = (proc.stdout or b"").decode("utf-8", "replace") + \
               (proc.stderr or b"").decode("utf-8", "replace")
        entry = {"ts": time.time(), "secs": round(time.time() - t0, 1),
                 "exit": proc.returncode, "what": what,
                 "tail": "\n".join(text.strip().splitlines()[-12:])}
        if key == "vco":
            m = re.search(r"итого: ошибок (\d+), предупреждений (\d+)", text)
            if m:
                entry["errors"], entry["warnings"] = int(m.group(1)), int(m.group(2))
            m = re.search(r"пропущенных полей: (\d+)", text)
            if m:
                entry["missed"] = int(m.group(1))
        elif key == "tvc":
            m = re.search(r"аномалий: (\d+)", text)
            if m:
                entry["anomalies"] = int(m.group(1))
            m = re.search(r"рискованных склеек \[<алиас>-глагол\]: (\d+)", text)
            if m:
                entry["risky_fused"] = int(m.group(1))
            m = re.search(r"кириллических токенов: (\d+)", text)
            if m:
                entry["cyr_tokens"] = int(m.group(1))
            m = re.search(r"опечаток в алиасах: (\d+)", text)
            if m:
                entry["alias_typos"] = int(m.group(1))
        elif key == "ends":
            m = re.search(r"ИТОГО: (\d+)", text)
            if m:
                entry["total"] = int(m.group(1))
            m = re.search(r"возвратный постфикс после \[x-ends\][^:]*: (\d+)", text)
            if m:
                entry["refl_after_ends"] = int(m.group(1))
        elif key == "terms":
            m = re.search(r"ИТОГО НАХОДОК: (\d+)", text)
            if m:
                entry["total"] = int(m.group(1))
            m = re.search(r"проверено запретов: (\d+)", text)
            if m:
                entry["terms"] = int(m.group(1))
        elif key == "audit":
            m = re.search(r"ПРОВЕРЕНО СТРОК С ТОКЕНАМИ: (\d+)", text)
            if m:
                entry["lines"] = int(m.group(1))
            m = re.search(r"ИТОГО НАХОДОК: (\d+)", text)
            if m:
                entry["total"] = int(m.group(1))
        elif key == "cov":
            m = re.search(r"condowners: (\d+)", text)
            if m:
                entry["condowners"] = int(m.group(1))
            m = re.search(r"падежных записей: (\d+)", text)
            if m:
                entry["case_records"] = int(m.group(1))
            entry["full"] = "покрытие полное" in text
        elif key == "gverify":
            for letter, pat in (("a", r"A финитная форма после \[is\]:\s*(\d+)"),
                                ("b", r"B причастие без рода:\s*(\d+)"),
                                ("c", r"C предлог \+ голое подлежащее:\s*(\d+)")):
                m = re.search(pat, text)
                if m:
                    entry[letter] = int(m.group(1))
            m = re.search(r"категорий проверено: (\d+)", text)
            if m:
                entry["categories"] = int(m.group(1))
        out[key] = entry
    return {"ts": time.time(), "when": datetime.now().strftime("%d.%m.%Y %H:%M"),
            "gates": out}


def apply_runtime_facts(opts, cache):
    """Кладёт в VAL числа, которые требуют запуска dotnet/python."""
    tests = cache.get("tests") or {}
    if opts.tests:
        print("[tests] запускаю dotnet run core/OstraI18n.Core.Tests ...", file=sys.stderr)
        tests = run_tests()
        cache["tests"] = tests
        save_cache(cache)
        print("[tests] %s PASS / %s FAIL, итог %s (%.1f с)"
              % (tests.get("pass"), tests.get("fail"),
                 "ALL PASS" if tests.get("ok") else "ЕСТЬ ПАДЕНИЯ", tests.get("secs", 0)),
              file=sys.stderr)
    if tests:
        VAL["tests_pass"] = str(tests.get("pass", DASH))
        VAL["tests_fail"] = str(tests.get("fail", DASH))
        VAL["tests_ok"] = "ALL PASS" if tests.get("ok") else "ЕСТЬ ПАДЕНИЯ"
        VAL["tests_when"] = tests.get("when") or DASH
        VAL["tests_age"] = cache_age_hours(tests)
    else:
        ERR["tests_pass"] = "нет кэша: запусти с --tests"

    gates_all = cache.get("gates") or {}
    if opts.gates:
        print("[gates] запускаю %d гейтов ..." % len(GATES), file=sys.stderr)
        gates_all = run_gates()
        cache["gates"] = gates_all
        save_cache(cache)
        for key, entry in gates_all["gates"].items():
            brief = {k: entry[k] for k in ("errors", "warnings", "anomalies", "total",
                                           "lines", "refl_after_ends") if k in entry}
            print("[gates] %-7s exit=%s %.1f с %s"
                  % (key, entry.get("exit"), entry.get("secs", 0), brief), file=sys.stderr)
    g = gates_all.get("gates") or {}
    VAL["gates_when"] = gates_all.get("when") or DASH
    if not g:
        ERR["gates"] = "нет кэша гейтов: запусти с --gates"
    VAL["gates_age"] = cache_age_hours(gates_all)

    def take(key, field, valkey):
        if not g:
            return
        entry = g.get(key) or {}
        if field in entry:
            VAL[valkey] = str(entry[field])
        else:
            ERR[valkey] = "гейт %s не дал «%s»" % (key, field)

    take("vco", "errors", "vco_errors")
    take("vco", "warnings", "vco_warnings")
    take("tvc", "anomalies", "tvc_anomalies")
    take("tvc", "risky_fused", "tvc_risky_fused")
    take("tvc", "cyr_tokens", "tvc_cyr")
    take("tvc", "alias_typos", "tvc_typos")
    take("ends", "total", "ends_total")
    take("ends", "refl_after_ends", "ends_refl")
    take("terms", "total", "terms_total")
    take("audit", "total", "audit_total")
    take("audit", "lines", "audit_lines")
    take("cov", "condowners", "cov_condowners")
    take("cov", "case_records", "cov_cases")
    take("gverify", "a", "gverify_a")
    take("gverify", "b", "gverify_b")
    take("gverify", "c", "gverify_c")
    cov = g.get("cov") or {}
    VAL["cov_full"] = "полное" if cov.get("full") else ("неполное" if "full" in cov else DASH)
    if "case_records" in cov:
        VAL["cov_cases"] = str(cov["case_records"])


# --------------------------------------------------------------------------
# таблица «маркер -> источник»
# --------------------------------------------------------------------------
class MissingValue(Exception):
    """Число не посчитано: подстановку надо пропустить, а не печатать None."""


def v(key):
    value = VAL.get(key)
    if value in (None, ""):
        raise MissingValue(key)
    return value


def _install_now_text():
    """Строка о каталоге установки: релизная раскладка или dev -- по факту."""
    files = v("install_files") or DASH
    probes = VAL.get("install_probes") or ""   # пусто -- это норма (нет следов отладки)
    dll = v("dll_install") or DASH
    ts = v("dll_install_ts") or DASH
    payload_dll = v("dll_zip_5") or ""
    if v("install_dev") != "да" and payload_dll and dll == payload_dll:
        return ("релизная раскладка (файлов: %s, DLL от %s, sha256[:16] `%s` совпадает "
                "с payload; проб и флагов отладки нет)"
                % (files, ts, dll))
    why = ("следы отладки: " + probes) if probes else "DLL не совпадает с payload"
    return ("dev-раскладка (файлов: %s, DLL от %s, sha256[:16] `%s`; %s). Файлов больше, "
            "чем %s в релизной раскладке: отладочный прогон дописывает пробы и флаги; "
            "релизную раскладку возвращает tools/deploy_release.ps1"
            % (files, ts, dll, why, v("payload_files") or DASH))


def build_markers():
    """Список маркеров: id, файл, регулярка (на одну строку), рендер, источник."""
    M = []

    def add(mid, path, pattern, render, source):
        bt = chr(96)
        pattern = pattern.rstrip(bt)          # защита от хвостовой кавычки-тильды
        if pattern.startswith("^" + bt):    # и от лишней сразу после начала строки
            pattern = "^" + pattern[2:]
        M.append({"id": mid, "file": path, "pattern": pattern,
                  "render": render, "source": source})

    # --- ОТЧЁТ.md, §1 Итоговое состояние -------------------------------
    add("S1.install_release", REPORT,
        r"^`\| Установлено файлов \(релиз\) \|.*$`",
        lambda m: ("| Установлено файлов (релиз) | %s файла пака "
                   "(`BepInEx/plugins/OstraI18n`, замер по payload zip) + "
                   "`last_hash.txt` от `VersionGuard` = %s в каталоге; "
                   "`autoload.flag` нет, `Diagnostics = false` |"
                   % (v("payload_files"), int(v("payload_files") or 0) + 1)),
        "payload zip -> BepInEx_5/BepInEx/plugins/OstraI18n")
    add("S1.install_now", REPORT,
        r"^`\| Каталог установки сейчас \|.*$`",
        lambda m: ("| Каталог установки сейчас | %s |" % _install_now_text()),
        "tools/game_path.py -> BepInEx/plugins/OstraI18n")
    add("S1.release", REPORT,
        r"^`\| Релиз \|.*$`",
        lambda m: ("| Релиз | `Релиз/%s`, %s МБ (%s Б), %s записей, "
                   "`BepInEx_5` + `BepInEx_6` |"
                   % (v("zip_name"), v("zip_mb"), v("zip_bytes"), v("zip_entries"))),
        "Релиз/OstraI18n_v*.zip: size + ZipFile.Entries")
    add("S1.dll", REPORT,
        r"^`\| DLL, sha256\[:16\] \|.*$`",
        lambda m: ("| DLL, sha256[:16] | `BepInEx_5` — `%s`, `BepInEx_6` — "
                   "`%s` (DLL внутри payload zip, сборка 01.12.2026 20:51). В `bin/`: "
                   "`Release_v5` — `%s`, `Release_v6` — `%s`, "
                   "`Debug_v5` — `%s`. Сюда пишет "
                   "`python tools/update_report_numbers.py --write` |"
                   % (v("dll_zip_5"), v("dll_zip_6"), v("dll_bin_v5"), v("dll_bin_v6"),
                      v("dll_bin_debug"))),
        "zip: BepInEx_{5,6}/BepInEx/plugins/OstraI18n/OstraI18n.dll + bin/*/netstandard2.1")
    add("S1.tests", REPORT,
        r"^`\| Тесты движка \|.*$`",
        lambda m: ("| Тесты движка | `dotnet run --project core/OstraI18n.Core.Tests` → "
                   "**%s, %s FAIL**, проверок **%s** (лог прогона %s). Число растёт с каждой "
                   "правкой ядра, поэтому пересчитывается командой "
                   "`python tools/update_report_numbers.py --tests --write`, а не руками |"
                   % (v("tests_ok"), v("tests_fail"), v("tests_pass"), v("tests_when"))),
        "dotnet run core/OstraI18n.Core.Tests, строки «  PASS»")

    # --- ОТЧЁТ.md, §Проверяемость --------------------------------------
    add("P.files", REPORT,
        r"^`\| файлы пака / каталог установки \|.*$`",
        lambda m: ("| файлы пака / каталог установки | "
                   "`(gci -Recurse -File \"$G\\BepInEx\\plugins\\OstraI18n\").Count` | "
                   "%s в релизной раскладке (payload + `last_hash.txt`); dev-раскладка "
                   "больше — в ней лежит `langs/` целиком |"
                   % (int(v("payload_files") or 0) + 1)),
        "payload zip -> plugins/OstraI18n (+ last_hash.txt)")
    add("P.zip", REPORT,
        r"^`\| zip: размер и записей \|.*$`",
        lambda m: ("| zip: размер и записей | "
                   "`[math]::Round((gi 'Релиз\\%s').Length/1MB,2)`; "
                   "`([IO.Compression.ZipFile]::OpenRead(...)).Entries.Count` | %s / %s |"
                   % (v("zip_name"), v("zip_mb"), v("zip_entries"))),
        "Релиз/OstraI18n_v*.zip")
    add("P.dll", REPORT,
        r"^`\| хеш DLL \(вписывать в §1\) \|.*$`",
        lambda m: ("| хеш DLL (вписывать в §1) | "
                   "`(Get-FileHash \"$G\\BepInEx\\plugins\\OstraI18n\\OstraI18n.dll\" "
                   "-Algorithm SHA256).Hash.Substring(0,16)` | `%s` (BepInEx_5) / "
                   "`%s` (BepInEx_6) |" % (v("dll_zip_5"), v("dll_zip_6"))),
        "DLL внутри payload zip")
    add("P.tests", REPORT,
        r"^`\| тесты ядра \|.*$`",
        lambda m: ("| тесты ядра | `dotnet run --project core/OstraI18n.Core.Tests -c "
                   "Release` | последняя строка `%s`, число `PASS` = %s "
                   "(пересчёт: `--tests`) |" % (v("tests_ok"), v("tests_pass"))),
        "лог прогона тестов ядра")
    add("P.json", REPORT,
        r"^`\| JSON: исходники / поставляемые \|.*$`",
        lambda m: ("| JSON: исходники / поставляемые | "
                   "`(gci -Recurse -File -Filter *.json langs).Count`; "
                   "`(gci -Recurse -File -Filter *.json \"$G\\BepInEx\\plugins\\OstraI18n\")"
                   ".Count` | %s / %s (+4 в `catalog/`) |"
                   % (v("langs_json"), v("payload_json"))),
        "langs/**/*.json; payload plugins/OstraI18n/**/*.json")
    add("P.pack_data", REPORT,
        r"^`\| данные пака \|.*$`",
        lambda m: ("| данные пака | `python -c \"import json;[print(f,len(json.load(open("
                   "'langs/ru/'+f,encoding='utf-8-sig')))) for f in ('strings.json',"
                   "'verbs.json','named_forms.json','morph_rules.json')]\"` | %s / %s / %s / %s "
                   "(`verbs.json` включает служебный `_comment`, поэтому парадигм "
                   "%s) |" % (v("strings_keys"), v("verbs_total"), v("named_forms"),
                              v("morph_rules"), v("verbs_keys"))),
        "len() четырёх JSON пака")
    add("P.sources", REPORT,
        r"^`\| исходники мода \|.*$`",
        lambda m: ("| исходники мода | `(gci plugin\\OstraI18n\\*.cs).Count`; "
                   "`(gci core\\OstraI18n.Core\\*.cs).Count` | %s / %s |"
                   % (v("src_plugin"), v("src_core"))),
        "plugin/OstraI18n/*.cs; core/OstraI18n.Core/*.cs")
    add("P.hooks", REPORT,
        r"^`\| хуки вне таблицы \|.*$`",
        lambda m: ("| хуки вне таблицы | `(Select-String -Path plugin\\OstraI18n\\*.cs "
                   "-Pattern '.Patch(').Count` минус 1 (`Plugin.cs`) | %s в %s классах |"
                   % (v("hooks"), v("hook_classes"))),
        "plugin/OstraI18n/*.cs: .Patch( вне Plugin.cs")

    # --- ОТЧЁТ.md, §2 Что проверено ------------------------------------
    add("S2.json", REPORT,
        r"^`\| JSON-пак \|.*$`",
        lambda m: ("| JSON-пак | BOM, дубли ключей, битый синтаксис: %s поставляемых JSON пака "
                   "(+4 в `catalog/`); исходников под `langs/` — %s | 0 / 0 / 0 по "
                   "поставляемым (бывший рабочий `langs/ru/data_translated` вынесен в `.tmp/retired/` и в пак не идёт) |"
                   % (v("payload_json"), v("langs_json"))),
        "payload plugins/OstraI18n; langs/**/*.json")
    add("S2.png", REPORT,
        r"^`\| Картинки пака \|.*$`",
        lambda m: ("| Картинки пака | %s PNG в паке (вместе с английским зеркалом `langs/en"
                   "`; русских — 126), `tools/check_images.py` | 11 вывесок были 4× "
                   "ванильного разрешения и оттого вчетверо больше в мире (§15.7) — "
                   "исправлено; остальные сверены по размеру и пропорции |" % v("payload_png")),
        "payload plugins/OstraI18n/**/*.png")
    add("S2.grammar", REPORT,
        r"^`\| Грамматика \|.*$`",
        lambda m: ("| Грамматика | `grammar_verify.py` | A %s / B %s / C %s аномалий "
                   "(пересчёт: `--gates`) |"
                   % (v("gverify_a"), v("gverify_b"), v("gverify_c"))),
        "tools/grammar_verify.py (A/B/C)")
    add("S2.vocab", REPORT,
        r"^`\| Словарь токенов \|.*$`",
        lambda m: ("| Словарь токенов | `token_vocab_check.py` | аномалий %s, опечаток в "
                   "алиасах %s, кириллических токенов %s, рискованных склеек %s |"
                   % (v("tvc_anomalies"), v("tvc_typos"), v("tvc_cyr"),
                      v("tvc_risky_fused"))),
        "tools/token_vocab_check.py")
    add("S2.coverage", REPORT,
        r"^`\| Покрытие data-оверлея \|.*$`",
        lambda m: ("| Покрытие data-оверлея | `qa_check_coverage.py`, "
                   "`validate_content_overlay.py` | покрытие %s (condowners %s, падежных "
                   "записей %s); %s ошибок, %s предупреждений (все — `ru==en` брендов) |"
                   % (v("cov_full"), v("cov_condowners"), v("cov_cases"),
                      v("vco_errors"), v("vco_warnings"))),
        "qa_check_coverage.py + validate_content_overlay.py")
    add("S2.terms", REPORT,
        r"^`\| Слова-запреты терминологии \|.*$`",
        lambda m: ("| Слова-запреты терминологии | `qa_check_terms.py` | находок %s "
                   "(«причаливание», «лор» — под запретом, канон в §16.22) |"
                   % v("terms_total")),
        "tools/qa_check_terms.py")
    add("S2.ends", REPORT,
        r"^`\| Словоформы перед токенами окончаний \|.*$`",
        lambda m: ("| Словоформы перед токенами окончаний | `qa_check_ends.py` | находок %s, "
                   "из них возвратный постфикс после `[x-ends]` — %s |"
                   % (v("ends_total"), v("ends_refl"))),
        "tools/qa_check_ends.py")

    # --- ENGINE_MAP.md -------------------------------------------------
    add("EM.patches", ENGINE,
        r"^`\| патчи \|.*$`",
        lambda m: ("| патчи | HarmonyX (`new Harmony(GUID)`, %s патчей основной таблицы + "
                   "%s точечных хуков в %s классах — `.Patch(` вне `Plugin.cs`) |"
                   % (v("patches"), v("hooks"), v("hook_classes"))),
        "Plugin.cs: TryPatch(h,...); plugin/*.cs: .Patch( вне Plugin.cs")
    add("EM.sources", ENGINE,
        r"^Исходники: `plugin/OstraI18n/\*\.cs`.*$`",
        lambda m: ("Исходники: `plugin/OstraI18n/*.cs` (%s файлов), "
                   "`core/OstraI18n.Core/*.cs` (%s)." % (v("src_plugin"), v("src_core"))),
        "plugin/*.cs; core/*.cs")
    add("EM.applyall", ENGINE,
        r"^3\. `PatchRunner\.ApplyAll` — \d+ патчей \(см\. §3\).*$`",
        lambda m: ("3. `PatchRunner.ApplyAll` — %s патчей (см. §3). Отсутствующий метод "
                   "игры = `MISSING … patch skipped, vanilla kept`, мод продолжает "
                   "работать." % v("patches")),
        "Plugin.cs: TryPatch(h,...)")
    add("EM.cats", ENGINE,
        r"^- Таблица `overlay\.categoryToField` в `pack\.json` \(\d+ категорий\).*$`",
        lambda m: ("- Таблица `overlay.categoryToField` в `pack.json` (%s категорий) "
                   "переводит папку игры в" % v("overlay_cats")),
        "pack.json -> overlay.categoryToField")
    add("EM.data", ENGINE,
        r"^Данные: `strings\.json`.*$`",
        lambda m: ("Данные: `strings.json` (%s ключей), `verbs.json` (%s парадигм + "
                   "служебный `_comment`), `named_forms.json` (%s), "
                   "`morph_rules.json` (%s правил), `cond_names.json` (%s), "
                   "`pack.json` (`pronounCategories` %s, `cases` 6, "
                   "`prepCases` %s, `you`, `adjStems`, `animateConds`, "
                   "`numeralNouns`, `motionVerbs`, `prepVariants`, "
                   "`dualPrepCases`, `nameParticles`)."
                   % (v("strings_keys"), v("verbs_keys"), v("named_forms"), v("morph_rules"),
                      v("cond_names"), v("pron_cats"), v("prep_cases"))),
        "len() JSON пака")

    # строки таблицы категорий §4.1: последняя колонка -- число записей в langs/ru/data
    for cat in (VAL.get("overlay") or {}):
        count = (VAL.get("overlay") or {}).get(cat, DASH)
        add("EM.cat:" + cat, ENGINE,
            r"^(\| `" + re.escape(cat) + r"` \|[^|\n]*\|[^|\n]*\|)[^|\n]*\|$`",
            (lambda c: (lambda m: m.group(1) + " " + c + " |"))(count),
            "langs/ru/data/" + cat.replace("/", "_") + ".json")

    # --- GRAMMAR_RULES.md ----------------------------------------------
    add("GR.paradigms", GRAMMAR,
        r"^В `verbs\.json` \d+ парадигм.*$",
        lambda m: ("В `verbs.json` %s парадигм (плюс служебный ключ `_comment`); у "
                   "**%s** все формы настоящего времени возвратные («-сь/-ся»), ещё у 4 "
                   "(opens/closes/locks/unlocks) возвратен только слот «оно» («дверь "
                   "открывается») — это законно. Ставить возвратность по аналогии нельзя:"
                   % (v("verbs_keys"), v("verbs_refl"))),
        "verbs.json: ключи без «_», все формы present на -ся/-сь")
    add("GR.imp", GRAMMAR,
        r"^\| Императив глагола, которого нет в `imp` \|.*$`",
        lambda m: ("| Императив глагола, которого нет в `imp` | `@imp` работает по "
                   "данным: сейчас `imp` объявлен у %s частых глаголов; для остальных "
                   "движок берёт настоящее время (в логе `imp:<ключ>`). Добавляй "
                   "`imp` в `verbs.json` по мере надобности. |" % v("verbs_imp")),
        "verbs.json: записи с полем imp")
    add("GR.aspect", GRAMMAR,
        r"^\| Вид глагола без видовой пары \|.*$`",
        lambda m: ("| Вид глагола без видовой пары | `@pf`/`@ipf` идут по ссылке "
                   "`aspect`; пар сейчас %s (%s ссылок `aspect`; "
                   "`tools/_архив/_add_verb_modifiers.py`). Нет пары — остаются формы "
                   "своего ключа (в логе `aspect:<ключ>`). |"
                   % (v("verbs_aspect_pairs"), v("verbs_aspect_links"))),
        "verbs.json: поле aspect, симметричные пары")
    add("GR.audit_scope", GRAMMAR,
        r"^Проверка глазами по кейсам не покрывает .* строк с токенами.*$`",
        lambda m: ("Проверка глазами по кейсам не покрывает корпус: последний прогон "
                   "`grammar_audit.py` просмотрел %s строк с токенами — именно так три"
                   % v("audit_lines")),
        "tools/grammar_audit.py: «ПРОВЕРЕНО СТРОК С ТОКЕНАМИ»")

    return M


# --------------------------------------------------------------------------
# чтение и запись документов байт-в-байт (BOM, CRLF)
# --------------------------------------------------------------------------
def read_doc(path):
    with io.open(path, "r", encoding="utf-8-sig", newline="") as f:
        text = f.read()
    with open(path, "rb") as f:
        bom = f.read(3) == b"\xef\xbb\xbf"
    lines = text.splitlines(True)
    if lines:
        sample = lines[0]
        eol = "\r\n" if sample.endswith("\r\n") else ("\n" if sample.endswith("\n") else "\n")
    else:
        eol = "\n"
    return {"path": path, "lines": lines, "eol": eol, "bom": bom}


def write_doc(doc, backup=True):
    text = "".join(doc["lines"])
    if backup:
        bak = doc["path"] + ".bak"
        if not os.path.exists(bak):
            with open(doc["path"], "rb") as src, open(bak, "wb") as dst:
                dst.write(src.read())
    with io.open(doc["path"], "w", encoding="utf-8-sig" if doc["bom"] else "utf-8",
                 newline="") as f:
        f.write(text)


# --------------------------------------------------------------------------
# подстановка по маркерам
# --------------------------------------------------------------------------
def apply_markers(docs, markers):
    diffs = []
    missing = []
    skipped = []
    for marker in markers:
        doc = docs[marker["file"]]
        rx = re.compile(marker["pattern"])
        found = 0
        for i, raw in enumerate(doc["lines"]):
            body = raw.rstrip("\r\n")
            ending = raw[len(body):]
            m = rx.match(body)
            if not m:
                continue
            found = 1
            try:
                new = marker["render"](m)
            except MissingValue as exc:
                ERR[marker["id"]] = "нет значения «%s» (кэш/файл не посчитан)" % exc
                new = None
            except Exception as exc:
                ERR[marker["id"]] = "%s: %s" % (type(exc).__name__, exc)
                new = None
            if new is None or new == body:
                if new is None:
                    skipped.append((marker["file"], marker["id"]))
                break
            doc["lines"][i] = new + ending
            diffs.append((marker["file"], marker["id"], i + 1, body, new))
            break
        if not found:
            missing.append((marker["file"], marker["id"], marker["pattern"]))
    return diffs, missing, skipped


def print_marker_table(markers):
    print("")
    print("=" * 100)
    print("ТАБЛИЦА МАРКЕРОВ: маркер -> источник")
    print("=" * 100)
    print("%-22s %-24s %s" % ("маркер", "файл", "источник"))
    print("-" * 100)
    for m in markers:
        print("%-22s %-24s %s" % (m["id"], os.path.basename(m["file"]), m["source"]))


def print_values():
    print("")
    print("=" * 100)
    print("ВЫЧИСЛЕННЫЕ ЗНАЧЕНИЯ")
    print("=" * 100)
    groups = (
        ("релиз и установка", ("zip_name", "zip_mb", "zip_bytes", "zip_entries",
                               "payload_dir", "payload_files", "payload_json", "payload_png",
                               "payload_md", "dll_zip_5", "dll_zip_6", "dll_bin_v5",
                               "dll_bin_v6", "dll_bin_debug", "game_dir", "install_files",
                               "dll_install", "dll_install_ts", "install_dev")),
        ("данные пака", ("strings_keys", "verbs_total", "verbs_keys", "named_forms",
                         "morph_rules", "condowns_placeholder", "condowners", "cond_names",
                         "verbs_imp", "verbs_aspect_links", "verbs_aspect_pairs",
                         "verbs_refl", "pron_cats", "prep_cases", "ui_text", "ui_templates",
                         "overlay_cats", "langs_json", "langs_files")),
        ("исходники", ("src_plugin", "src_core", "patches", "hooks", "hook_classes")),
        ("тесты", ("tests_ok", "tests_pass", "tests_fail", "tests_when", "tests_age")),
        ("гейты", ("vco_errors", "vco_warnings", "tvc_anomalies", "tvc_risky_fused",
                   "tvc_cyr", "tvc_typos", "ends_total", "ends_refl", "audit_total",
                   "audit_lines", "cov_full", "cov_condowners", "cov_cases", "gverify_a", "gverify_b",
                   "gverify_c", "gates_when", "gates_age")),
    )
    for title, keys in groups:
        print("")
        print("[" + title + "]")
        for key in keys:
            if key not in VAL:
                continue
            print("  %-20s = %s" % (key, VAL[key]))
    overlay = VAL.get("overlay") or {}
    if overlay:
        print("")
        print("[оверлей по категориям: langs/ru/data/*.json]")
        total = 0
        for cat in sorted(overlay):
            raw = overlay[cat]
            print("  %-22s = %s" % (cat, raw))
            if raw.isdigit():
                total += int(raw)
        print("  %-22s = %d" % ("ВСЕГО записей", total))


def print_warnings():
    warns = []
    age = VAL.get("tests_age")
    if isinstance(age, (int, float)) and age > 24:
        warns.append("кэш тестов старше суток (%.1f ч) -- запусти с --tests" % age)
    if "tests_pass" in ERR:
        warns.append("числа тестов нет (нет кэша) -- маркеры тестов не подставлялись")
    age = VAL.get("gates_age")
    if isinstance(age, (int, float)) and age > 24:
        warns.append("кэш гейтов старше суток (%.1f ч) -- запусти с --gates" % age)
    if "gates" in ERR:
        warns.append("чисел гейтов нет (нет кэша) -- маркеры гейтов не подставлялись")
    if VAL.get("dll_zip_5") and VAL.get("dll_bin_v5") and VAL["dll_zip_5"] != VAL["dll_bin_v5"]:
        warns.append("DLL в bin/Release_v5 (%s) не совпадает с релизом (%s): "
                     "релиз собран из другой сборки -- это пишется в §1 явно"
                     % (VAL["dll_bin_v5"], VAL["dll_zip_5"]))
    if VAL.get("install_dev") == "да":
        warns.append("каталог установки -- dev-раскладка (внутри langs/), а не релизный "
                     "payload; число файлов не равно «%s + 1»" % VAL.get("payload_files"))
    nofile = [c for c, n in (VAL.get("overlay") or {}).items() if n == DASH]
    if nofile:
        warns.append("категории оверлея без файла данных: " + ", ".join(sorted(nofile)))
    if warns:
        print("")
        print("-" * 100)
        print("ПРЕДУПРЕЖДЕНИЯ")
        print("-" * 100)
        for w in warns:
            print("  ! " + w)


def print_diff(diffs, missing, skipped):
    print("")
    print("=" * 100)
    print("ЧТО ИЗМЕНИТСЯ В ДОКУМЕНТАХ")
    print("=" * 100)
    if not diffs:
        print("  расхождений нет: документы совпадают с фактами")
    current = None
    for path, mid, lineno, old, new in diffs:
        if path != current:
            current = path
            print("")
            print(">>> " + rel(path))
        print("  строка %-5d [%s]" % (lineno, mid))
        print("    - " + old)
        print("    + " + new)
    if skipped:
        print("")
        print("  ПРОПУЩЕНО (значение не посчитано, строка оставлена как есть):")
        for path, mid in skipped:
            print("    ? [%s] %s" % (mid, rel(path)))
    if missing:
        print("")
        print("  МАРКЕР НЕ НАЙДЕН В ДОКУМЕНТЕ (документ правили руками?):")
        for path, mid, pattern in missing:
            print("    x [%s] %s" % (mid, rel(path)))
            print("      шаблон: " + pattern)


def main(argv=None):
    ap = argparse.ArgumentParser(
        description="Пересчёт чисел в аудиторских документах OstraI18n.",
        formatter_class=argparse.RawDescriptionHelpFormatter,
        epilog="Без --write скрипт только показывает, что изменилось.")
    ap.add_argument("--write", action="store_true", help="подставить значения в документы")
    ap.add_argument("--tests", action="store_true", help="пересчитать проверки ядра (dotnet)")
    ap.add_argument("--gates", action="store_true", help="пересчитать гейты (python)")
    ap.add_argument("--check", action="store_true",
                    help="exit 1, если документы расходятся с фактами")
    ap.add_argument("--stale", action="store_true",
                    help="exit 1, если кэш тестов/гейтов старше 24 ч")
    ap.add_argument("--markers", action="store_true", help="только таблица маркеров")
    ap.add_argument("--quiet", action="store_true", help="без таблицы маркеров и значений")
    opts = ap.parse_args(argv)

    cache = load_cache()
    try:
        collect_release()
    except Exception as exc:
        ERR["release"] = str(exc)
        print("! релиз не собран: %s" % exc, file=sys.stderr)
    try:
        collect_install()
    except Exception as exc:
        ERR["install"] = str(exc)
        print("! установка не собрана: %s" % exc, file=sys.stderr)
    try:
        collect_pack()
    except Exception as exc:
        ERR["pack"] = str(exc)
        print("! пак не собран: %s" % exc, file=sys.stderr)
    try:
        collect_code()
    except Exception as exc:
        ERR["code"] = str(exc)
        print("! исходники не собраны: %s" % exc, file=sys.stderr)
    apply_runtime_facts(opts, cache)

    markers = build_markers()
    if opts.markers:
        print_marker_table(markers)
        return 0

    docs = {}
    for path in (REPORT, ENGINE, GRAMMAR):
        if not os.path.isfile(path):
            print("! нет документа: %s" % path, file=sys.stderr)
            continue
        docs[path] = read_doc(path)

    active = [m for m in markers if m["file"] in docs]
    diffs, missing, skipped = apply_markers(docs, active)

    if not opts.quiet:
        print_marker_table(active)
        print_values()
        print_warnings()
    print_diff(diffs, missing, skipped)

    print("")
    print("-" * 100)
    print("ИТОГО: маркеров %d, расхождений %d, файлов затронуто %d, "
          "не посчитано %d, не найдено %d"
          % (len(active), len(diffs), len({d[0] for d in diffs}), len(skipped),
             len(missing)))
    if ERR:
        print("Не посчитано (причина):")
        for key in sorted(ERR):
            print("  - %s: %s" % (key, ERR[key]))

    if opts.write:
        if diffs:
            touched = {}
            for path, _mid, _lineno, _old, _new in diffs:
                touched[path] = docs[path]
            for path, doc in touched.items():
                write_doc(doc)
                print("записано: %s (резервная копия %s.bak)" % (rel(path), os.path.basename(path)))
        else:
            print("писать нечего: документы уже совпадают с фактами")
        return 0

    if opts.stale:
        bad = 0
        for key in ("tests", "gates"):
            section = cache.get(key) or {}
            age = cache_age_hours(section)
            if age is None:
                print("устарело: кэша %s нет" % key)
                bad = 1
            elif age > 24:
                print("устарело: кэш %s старше суток (%.1f ч)" % (key, age))
                bad = 1
        return bad

    if opts.check:
        return 1 if (diffs or missing) else 0

    print("")
    print("Это предпросмотр. Подставить: python tools/update_report_numbers.py --write")
    return 0


if __name__ == "__main__":
    sys.exit(main())

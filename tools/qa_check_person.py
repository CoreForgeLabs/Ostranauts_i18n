# -*- coding: utf-8 -*-
"""
QA-гейт лица: подлежащее-токен не должен стоять перед захардкоженным 2-м лицом.

Зачем. Строку взаимодействия игра рендерит для двух разных подлежащих: игрока
("[us]" -> «вы») и названного персонажа ("[us]" -> «Спенсер Лове»). Если глагол
вписан в текст вторым лицом («[us] выключаете питание»), то у игрока всё верно,
а у любого NPC получается «Спенсер Лове выключаете питание». Поэтому глагол
обязан быть токеном ("[us] [switchesOff] питание"): парадигму из verbs.json
движок склоняет сам, и лицо берётся у того, кто реально действует.

Что считается находкой: любой маркер подлежащего ([us], [us-subj], [them],
[them-subj], [3rd], [3rd-subj]) через пробел(ы) перед русской формой 2-го лица.
Формы берутся из verbs.json (present[1], то есть слот «you»), плюс грубое
окончание -ете/-ите/-ёте для парадигм, которых в таблице ещё нет.

Запуск: python tools/qa_check_person.py   (код возврата 1 при находках)
"""
import io, json, os, re, sys, glob

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RU = os.path.join(ROOT, "langs", "ru")
TECH = {"verbs.json", "pack.json", "named_forms.json", "morph_rules.json",
        "glossary.json", "meta.json", "baseline.json", "names_first.json",
        "names_last.json"}

SUBJECTS = r"\[(?:us|us-subj|them|them-subj|3rd|3rd-subj)\]"
MARK = re.compile(SUBJECTS + r"\s+([А-Яа-яЁё-]+)")
SECOND_SUFFIX = re.compile(r"[А-Яа-яЁё-]+(?:ете|ите|ёте)$")


def second_person_forms():
    """Словоформы 2-го лица из verbs.json (слот present[1])."""
    forms = set()
    try:
        with io.open(os.path.join(RU, "verbs.json"), encoding="utf-8-sig") as f:
            verbs = json.load(f, strict=False)
    except Exception:
        return forms
    for key, val in verbs.items():
        if key.startswith("_") or not isinstance(val, dict):
            continue
        present = val.get("present") or []
        if len(present) > 1 and isinstance(present[1], str):
            form = present[1].strip()
            # "не" у отрицаний ("isn't"/"doesn't") -- не глагол: по такой форме
            # гейт ловил «[us] не ...» и выдавал ложные находки.
            if len(form) >= 4 and key not in ("isn't", "doesn't"):
                forms.add(form)
    return forms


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
    forms = second_person_forms()
    hits = []
    for path in sorted(glob.glob(os.path.join(RU, "**", "*.json"), recursive=True)):
        name = os.path.basename(path)
        if name in TECH or "data_archived" in path.replace("\\", "/"):
            continue
        try:
            with io.open(path, encoding="utf-8-sig") as f:
                data = json.load(f, strict=False)
        except Exception:
            continue
        rel = os.path.relpath(path, ROOT).replace("\\", "/")
        for key, value in walk(data):
            for m in MARK.finditer(value):
                word = m.group(1)
                if word in forms or SECOND_SUFFIX.match(word):
                    hits.append((rel, key, m.group(0), value))
    if not hits:
        print("захардкоженное 2-е лицо после маркера подлежащего: 0")
        print("проверено форм 2-го лица в таблице глаголов: %d" % len(forms))
        print("ИТОГО: 0")
        return 0
    print("захардкоженное 2-е лицо после маркера подлежащего: %d" % len(hits))
    seen = set()
    for rel, key, frag, value in hits:
        if (rel, key) in seen:
            continue
        seen.add((rel, key))
        print("  %s :: %s" % (rel, key))
        print("     %s" % frag)
        print("     %s" % value.strip().replace("\n", " ")[:160])
    print("")
    print("Чинить так: '[us] выключаете питание' -> '[us] [switchesOff] питание'")
    print("(глагол-токен из verbs.json; лицо движок возьмёт у подлежащего).")
    print("ИТОГО НАХОДОК: %d" % len(seen))
    return 1


if __name__ == "__main__":
    sys.exit(main())

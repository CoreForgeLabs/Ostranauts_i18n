# -*- coding: utf-8 -*-
"""
QA-скан качества RU-перевода по шаблонам взаимодействий.

Шаблон -- это не текст, а программа: [us]/[them] подставляют сущность в нужном
падеже, [verb] спрягается по лицу и роду через verbs.json. Поэтому дефект
качества здесь -- это не "коряво звучит", а "переводчик выкинул токен и вписал
русское слово намертво", после чего строка перестаёт согласовываться.

Классы (по убыванию тяжести):
  FROZEN_AUX   -- [is] + вписанное "собирается": лицо застыло в 3-м ("Ты собирается")
  FROZEN_VERB  -- глагольный токен EN потерян, вместо него намертво вписан глагол
  BAD_TOKEN    -- в RU выдуман токен, которого движок не знает -> в игру уйдёт как есть
  BAD_PREP     -- @-сахар с предлогом не из pack.json prepCases ("[us@вжух]")
  POSSESSIVE_LOST -- EN "[X]'s" -> RU оставил [X] в именительном ("панель обогреватель")
  POS_TOKEN    -- [*-pos] даёт "твой/его" без согласования с предметом обладания
  UNTRANSLATED -- в строке есть переводимый текст, но она совпала с оригиналом

Выход: docs/qa_grammar_report.json + сводка в stdout.
"""
import json, io, os, re, sys, collections, glob as glob_mod

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
# Единый разбор токена (алиас / алиас-категория / алиас@предлог) — см.
# tools/token_spec.py; повторяет core/OstraI18n.Core/PrepositionCase.cs.
import token_spec as TS

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EN_DIR = os.path.join(ROOT, "langs", "en", "data")
RU_DIR = os.path.join(ROOT, "langs", "ru", "data")
VERBS = os.path.join(ROOT, "langs", "ru", "verbs.json")
OUT = os.path.join(ROOT, "docs", "qa_grammar_report.json")
# POS_TOKEN-исключения: находки, где личное притяжательное верно по-русски
# (обладатель сам является подлежащим своей клаузы, либо идиома). Список
# собран ручным разбором всех находок, см. docs/qa_pos_allowlist.json.
ALLOW_POS = os.path.join(ROOT, "tools", "qa_pos_allowlist.json")
ALLOW_POS_LEGACY = os.path.join(ROOT, "docs", "qa_pos_allowlist.json")

# tools/* в .gitignore -- файл добавлен в git принудительно (git add -f).
# Второй путь оставлен на случай, если список положат рядом с POS-списком.
ALLOW_VERB = (os.path.join(ROOT, "tools", "qa_verb_allowlist.json"),
              os.path.join(ROOT, "docs", "qa_verb_allowlist.json"))

def _verb_allowlist():
    for path in ALLOW_VERB:
        try:
            with io.open(path, encoding="utf-8-sig") as f:
                return set(json.load(f).get("allow", {}).keys())
        except Exception:
            continue
    return set()

def _pos_allowlist():
    for path in (ALLOW_POS, ALLOW_POS_LEGACY):
        try:
            with io.open(path, encoding="utf-8-sig") as f:
                return set(json.load(f).get("allow", {}).keys())
        except Exception:
            continue
    return set()

# UNTRANSLATED-исключения: имена собственные, которые по политике проекта
# остаются латиницей (Van Hummel, Van Buren). Совпадение RU с EN у них -- не
# «забыли перевести», а намеренное сохранение бренда: так же в ships.make
# латиницей стоят Ryokka/Testudo/ASC. Список с причинами --
# tools/qa_untranslated_allowlist.json.
ALLOW_BRAND = (os.path.join(ROOT, "tools", "qa_untranslated_allowlist.json"),
               os.path.join(ROOT, "docs", "qa_untranslated_allowlist.json"))

def _brand_dict():
    """{значение латиницей (в нижнем регистре): причина} из allowlist."""
    for path in ALLOW_BRAND:
        try:
            with io.open(path, encoding="utf-8-sig") as f:
                allow = json.load(f).get("allow") or {}
        except Exception:
            continue
        # формат: {"allow": {"Van Hummel": "причина", ...}}
        if isinstance(allow, dict):
            return dict((k.strip().lower(), v) for k, v in allow.items()
                        if not k.startswith("_"))
        # формат: {"allow": ["Van Hummel", ...]}
        return dict((x.strip().lower(), "") for x in allow if isinstance(x, str))
    return {}

# Снятые по списку брендов значения: печатаются отдельным счётчиком.
BRAND_SKIPPED = []
BRANDS = {}          # заполняется в main() из _brand_dict()

TOKEN_RE = re.compile(r"\[([^\[\]]+)\]")
CYR_RE = re.compile(r"[А-Яа-яЁё]")
# Спрягаемое русское слово, вписанное намертво вместо токена.
RU_VERB3_RE = re.compile(r"\b\w+(?:ет|ёт|ит|ает|яет|ует|ются|ется|ается|аются)\b")
# прошедшее время: им закрывается английский перфект ("[us] has taken" -> "[us] принял")
RU_PAST_RE = re.compile(r"\b\w+(?:л|ла|ло|ли|лся|лась|лось|лись)\b")
AUX_FROZEN_RE = re.compile(r"\bсобира(?:ется|ются|ешься|юсь|емся|етесь)\b")

def load(p):
    with io.open(p, encoding="utf-8-sig") as f:
        return json.load(f)

VERB_KEYS = set(k for k in load(VERBS) if not k.startswith("_"))

def _harvest_en_tokens():
    """Словарь валидных токенов берём из английского корпуса, а не из головы:
    что игра печатает по-английски, то движок и умеет резолвить."""
    seen = set()
    for n in os.listdir(EN_DIR):
        if not n.endswith(".json"):
            continue
        try:
            data = load(os.path.join(EN_DIR, n))
        except Exception:
            continue
        for _id, _f, val in str_fields(data):
            seen.update(TOKEN_RE.findall(val))
    return seen

EN_TOKENS = None  # заполняется в main(), после объявления str_fields

# Суффиксы токенов, которые умеет мод. Берём их из pack.json, а не из списка в
# коде: категории объявляются там, и сканер обязан узнавать о новых оттуда же,
# иначе он объявит ошибкой то, что сам же язык-пак и добавил.
def _mod_suffixes():
    base = {"gen", "dat", "acc", "ins", "prep", "subj", "obj", "pos"}
    try:
        pack = load(os.path.join(ROOT, "langs", "ru", "pack.json"))
        base.update(pack.get("pronounCategories", {}).keys())
    except Exception:
        pass
    return tuple(base)

MOD_SUFFIXES = _mod_suffixes()

# Алиасы, для которых мод умеет склейку [<алиас>-<глагол>] с выводом лица
# (plugin/OstraI18n/Patches.cs, FusedVerbAlias): us -> 2-е лицо, them/3rd ->
# 3-е лицо по роду владельца. Остальные алиасы лица не задают, склейка с ними
# остаётся подозрительной и уходит в отчёт как раньше.
FUSED_ALIASES = {"us", "them", "3rd", "they", "it"}

def token_problem(t):
    """Внятная причина, почему движок не поймёт @-токен, либо None.

    "[us@у]" -- не «выдуманный токен»: предлог внутри токена сам задаёт падеж
    из pack.json -> "prepCases", поэтому отдельного суффикса у него нет и
    дефисный разбор к нему не применяется. Отдельно от BAD_TOKEN, чтобы
    сообщение говорило про предлог, а не про алиас."""
    spec = TS.parse_token(t)
    if spec is None or not spec.has_preposition or not spec.alias_known:
        return None
    if not spec.case_known:
        return ("неизвестный предлог @%s в токене [%s] (нет в pack.json prepCases: "
                "падеж не определится)" % (spec.preposition, t))
    return None


def known_token(t):
    spec = TS.parse_token(t)
    if spec is not None and spec.has_preposition and spec.alias_known:
        return spec.case_known          # известный предлог -> падеж детерминирован
    if t in EN_TOKENS or t in VERB_KEYS or t.split(".")[0] in VERB_KEYS:
        return True
    # [them-gen] и подобные: базу знаем из EN, падеж добавлен модом.
    # [us-custom-characterGenderCond|его|ее|их] -- штатный механизм игры
    # (GrammarUtils.Custom): подставляет вариант по полу персонажа. Локализуются
    # сами варианты, имя токена остаётся английским.
    if "-custom-" in t:
        return True
    if "-" in t:
        base, suffix = t.rsplit("-", 1)
        # Склейка "[<алиас>-<глагол>]": [them-agrees], [us-looks], [3rd-knows].
        # Лицо движок выводит из самого алиаса (Patches.FusedVerbAlias), поэтому
        # такой токен валиден, если ключ есть в verbs.json. Без этой ветки сканер
        # объявлял BAD_TOKEN'ом рабочий синтаксис мода -- [them-agrees] ли [them].
        # Пометка вида/наклонения после ключа: [us-buys@pf], [them-goes@imp].
        # Движок снимает её в VerbModifiers.SplitKey до поиска парадигмы, поэтому
        # склейка с пометкой -- рабочий синтаксис (проверено рендером: [us-buys@pf]
        # -> «купят всё золото»). Без этой ветки сканер давал BAD_TOKEN.
        fused_key = suffix
        if "@" in fused_key:
            fused_key, fused_mod = fused_key.split("@", 1)
            if fused_mod not in ("pf", "ipf", "imp"):
                fused_key = suffix
        if base in FUSED_ALIASES and (fused_key in VERB_KEYS or fused_key.split(".")[0] in VERB_KEYS):
            return True
        if suffix in MOD_SUFFIXES and (base in EN_TOKENS or any(
                x == base or x.startswith(base + "-") for x in EN_TOKENS)):
            return True
    return False

def str_fields(obj):
    for rec_id, rec in obj.items():
        if isinstance(rec, dict):
            for field, val in rec.items():
                if isinstance(val, str) and val.strip():
                    yield rec_id, field, val

def strip_tokens(s):
    return TOKEN_RE.sub(" ", s)

def scan_file(name):
    en_p, ru_p = os.path.join(EN_DIR, name), os.path.join(RU_DIR, name)
    if not (os.path.exists(en_p) and os.path.exists(ru_p)):
        return []
    en, ru = load(en_p), load(ru_p)
    out = []
    for rec_id, field, ru_val in str_fields(ru):
        en_rec = en.get(rec_id)
        en_val = en_rec.get(field) if isinstance(en_rec, dict) else None
        if not isinstance(en_val, str) or not en_val.strip():
            continue
        en_tokens, ru_tokens = TOKEN_RE.findall(en_val), TOKEN_RE.findall(ru_val)

        def add(kind, note):
            out.append({"file": name, "id": rec_id, "field": field, "kind": kind,
                        "note": note, "en": en_val, "ru": ru_val})

        # 1. [is] + намертво вписанное "собирается" -- лицо застыло в 3-м.
        if "is" in ru_tokens and AUX_FROZEN_RE.search(ru_val):
            add("FROZEN_AUX", "[is] + вписанное 'собирается' -> нужен токен [is.aux]")

        # 2. Глагольный токен EN потерян, а в RU на его месте спрягаемый глагол.
        # Служебные английские глаголы (связка и вспомогательные) в русском
        # выражаются не токеном, а самим смысловым глаголом: "[us] is feeling"
        # -> "[us] [feels]", "[us] has taken" -> "[us] принял". Поэтому их потеря
        # дефектом не считается, если перевод всё же содержит глагольный токен
        # или прошедшее время.
        AUX = {"is", "is.cop", "is.aux", "was", "has", "had", "does", "will",
               "isn't", "doesn't", "hasn't", "hasn't"}
        ru_has_verb = any(t in VERB_KEYS for t in ru_tokens) or RU_PAST_RE.search(strip_tokens(ru_val))
        lost_verbs = [t for t in en_tokens
                      if t in VERB_KEYS and t not in ru_tokens]
        if ru_has_verb:
            lost_verbs = [t for t in lost_verbs if t not in AUX]
        # Именное сказуемое через тире ("[us] — предмет бренда X") -- законный
        # русский перевод английской связки, а не застывший глагол. Без этой
        # оговорки RU_VERB3_RE ловит существительные на "-ет" ("предмет", "билет").
        nominal_predicate = re.search(r"\]\s*—\s", ru_val) is not None
        if lost_verbs and RU_VERB3_RE.search(strip_tokens(ru_val)) and not nominal_predicate:
            add("FROZEN_VERB", "потерян глагольный токен %s; глагол вписан текстом"
                % ", ".join("[%s]" % t for t in sorted(set(lost_verbs))[:3]))

        # 3. Выдуманные токены: движок их не резолвит, уйдут в игру как есть.
        #    @-сахар с предлогом не из prepCases -- отдельный вид находки:
        #    токен легален по синтаксису, но падеж не выведется.
        bad_prep = []
        bad = []
        for t in ru_tokens:
            problem = token_problem(t)
            if problem:
                bad_prep.append(problem)
            elif not known_token(t):
                bad.append(t)
        if bad_prep:
            add("BAD_PREP", "; ".join(sorted(set(bad_prep))[:3]))
        if bad:
            add("BAD_TOKEN", "движок не знает: %s"
                % ", ".join("[%s]" % t for t in sorted(set(bad))[:3]))

        # 4. EN "[X]'s" -> RU обязан ставить [X-gen].
        for owner in set(re.findall(r"\[([^\[\]]+)\]'s", en_val)):
            if re.search(r"\bсво(?:й|я|ё|е|и|его|ей|ему|им|их|ими|ю|ём|ем)\b", ru_val, re.I):
                continue          # возвратное уже стоит -- падеж токену не нужен
            if owner in ru_tokens and (owner + "-gen") not in ru_tokens:
                add("POSSESSIVE_LOST",
                    "EN [%s]'s -> RU [%s] в именительном; нужен [%s-gen]" % (owner, owner, owner))

        # 5. Притяжательное местоимение без согласования с предметом обладания.
        #    Помечаем не любой [*-pos], а только тот, чей обладатель совпадает с
        #    подлежащим строки: именно там по-русски обязано стоять возвратное
        #    "свой". Если обладатель другой ("[us] чинит [them-pos] костюм"),
        #    личное местоимение уместно, и находка была бы ложной.
        subject = None
        m_subj = re.match(r"\s*(?:У\s+)?\[([a-zA-Z0-9]+)(?:-(?:subj|gen))?\]", ru_val)
        if m_subj:
            subject = m_subj.group(1)
        if subject and (subject + "-pos") in ru_tokens:
            add("POS_TOKEN", "[%s-pos] при подлежащем [%s]: нужно возвратное 'свой'"
                % (subject, subject))

        # 5b. Подменён глагол: в оригинале [repeats], в переводе [checks].
        #     Токены оба легальные, поэтому проверка токенов такое пропускает,
        #     а смысл при этом другой -- обычно это перевод чужой реплики,
        #     заехавший при массовом прогоне.
        en_verbs = set(t for t in en_tokens if t in VERB_KEYS)
        ru_verbs = set(t for t in ru_tokens if t in VERB_KEYS)
        swapped_in = ru_verbs - en_verbs
        swapped_out = en_verbs - ru_verbs
        # Законные замены: английское "is going to" по-русски передаётся
        # вспомогательным [is.aux] ("собирается"), а не связкой.
        if swapped_out == {"is"} and swapped_in <= {"is.aux", "is.cop"}:
            swapped_in = swapped_out = set()
        # Вторая законная замена: в оригинале только связка/вспомогательный
        # глагол, а по-русски обязателен смысловой ("[us] is skilled at ..." ->
        # "[us] [can] ..."). Английской связке в настоящем времени соответствует
        # пустая строка, поэтому без смыслового глагола русское предложение
        # осталось бы без сказуемого.
        # Третья законная замена -- любой служебный глагол, а не только связка.
        # "[us] hasn't completed the tutorial" по-русски пишется литеральным
        # прошедшим с родовым окончанием: "Вы ещё не завершили обучение"
        # (GRAMMAR_RULES §7: смысловой глагол вписывается текстом, родовое
        # окончание ставит токен). Ограничивать набор одной связкой нельзя:
        # тогда 59 строк с [hasn't] попадали в находки как подмена глагола.
        if swapped_out and swapped_out <= AUX:
            swapped_in = swapped_out = set()
        if swapped_in and swapped_out:
            add("VERB_SWAPPED", "в оригинале %s, в переводе %s"
                % (", ".join("[%s]" % t for t in sorted(swapped_out)[:3]),
                   ", ".join("[%s]" % t for t in sorted(swapped_in)[:3])))

        # 6. Строка не переведена -- но только если в ней есть что переводить
        #    помимо токенов и служебных идентификаторов.
        if ru_val.strip() == en_val.strip():
            payload = strip_tokens(en_val)
            if re.search(r"[A-Za-z]{3,}", payload) and " " in payload.strip():
                # Бренд/марка латиницей: оба поля совпали, потому что имя
                # собственное и не переводится.
                if en_val.strip().lower() in BRANDS:
                    BRAND_SKIPPED.append({"file": name, "id": rec_id,
                                          "field": field, "value": en_val.strip(),
                                          "reason": BRANDS[en_val.strip().lower()]})
                else:
                    add("UNTRANSLATED", "совпадает с оригиналом, есть непереведённый текст")
    return out


# --- «ё» в словарных словах -------------------------------------------------
# Список только тех слов, где «ё» обязательна и форма однозначна. Слова с
# омонимией («все»/«всё», «черт»/«чёрт» — родительный падеж мн. числа от
# «черта») сюда НЕ входят: их нельзя решать сканером. Краткие причастия — только
# мужской род: «истощён», но «истощена́/истощены́» без «ё» (ударение ушло на
# окончание), поэтому «завершена», «лишена», «решены» — правильные формы. Позиция перед токеном
# окончания («истощен[us-endsadj]») пропускается: движок добавит окончание к
# основе, и «ё» там сломает форму («истощёны»).
YO_SAFE = [  # формы, которые обязаны писаться через «ё»: находка = «ё» забыли
    "берет", "боксерский", "быстросъемный", "веселая", "веселое", "веселый",
    "включен", "войдет", "вошел", "грузоподъемности", "грузоподъемность",
    "грузоподъемностью", "дает", "далекой", "дойдет", "дошел", "ее", "еще",
    "желтая", "желтое", "желтый", "жесткая", "жесткие", "жесткий", "жесткое",
    "завершен", "зайдет", "займет", "замерзшими", "заостренные",
    "захлебывается", "зашел", "идет", "истощен", "легкую", "лишен", "мертвая",
    "мертвое", "мертвый", "найдет", "нанесен", "начнет", "нашел",
    "обреченной", "определенные", "освещен", "остается", "острие", "отнесен",
    "отойдет", "отошел", "партнер", "партнером", "перенесен", "пес", "поджег",
    "подойдет", "подошел", "пойдет", "поймет", "полутвердого", "помещен",
    "пошел", "привезен", "придет", "приемлемо", "приемлемую", "приемлемые",
    "приемлемый", "приемлемым", "признает", "принесенные", "пришел",
    "проведен", "проведенное", "проведенный", "пройдет", "прошел", "пятерки",
    "развертывает", "разделен", "распространенные", "распространенный",
    "расчет", "расчетную", "ребенка", "решен", "сдает", "серьезной", "сожжен",
    "создает", "счет", "съемной", "темношерстного", "теплая", "теплое",
    "теплый", "трехнедельного", "тяжелом", "удален", "удаленностью", "узнает",
    "уйдет", "учеба", "учет", "ушел", "четкая", "четкие", "четкий", "четкое",
    "четырем", "шахтера", "шахтерами", "шахтеры", "щетка",
]
YO_RE = re.compile(r"(?<![А-Яа-яЁёA-Za-z])(%s)(?![А-Яа-яЁёA-Za-z])" % "|".join(YO_SAFE), re.I)
YO_TECH = {"verbs.json", "pack.json", "named_forms.json", "morph_rules.json",
           "glossary.json", "meta.json", "baseline.json"}

def scan_yo():
    """«Ё»-скан по всем значениям RU-пака, кроме технических таблиц."""
    out = []
    for path in sorted(glob_mod.glob(os.path.join(ROOT, "langs", "ru", "**", "*.json"),
                                     recursive=True)):
        name = os.path.basename(path)
        if name in YO_TECH:
            continue
        try:
            with io.open(path, encoding="utf-8-sig") as f:
                data = json.load(f, strict=False)
        except Exception:
            continue
        rel = os.path.relpath(path, ROOT).replace("\\", "/")
        for key, value in _walk_strings(data):
            for m in YO_RE.finditer(value):
                if value[m.end():m.end() + 1] == "[":
                    continue  # перед токеном окончания движок сам добавит букву
                out.append({"file": rel, "id": key, "field": "", "kind": "YO_MISSING",
                            "note": "без «ё»: %s" % m.group(0),
                            "en": "", "ru": value})
    return out

def _walk_strings(node, path=""):
    if isinstance(node, dict):
        for k, v in node.items():
            yield from _walk_strings(v, "%s/%s" % (path, k))
    elif isinstance(node, list):
        for i, v in enumerate(node):
            yield from _walk_strings(v, "%s[%d]" % (path, i))
    elif isinstance(node, str):
        yield path.lstrip("/"), node

def main():
    global EN_TOKENS, BRANDS
    EN_TOKENS = _harvest_en_tokens()
    BRANDS.update(_brand_dict())
    print("валидных токенов в EN-корпусе:", len(EN_TOKENS))
    names = sys.argv[1:] or sorted(os.listdir(RU_DIR))
    all_f = []
    for n in names:
        if n.endswith(".json") and not n.endswith("_translated.json"):
            all_f.extend(scan_file(n))
    all_f.extend(scan_yo())
    allow = _pos_allowlist()
    exempt = [f for f in all_f if f["kind"] == "POS_TOKEN" and f.get("id") in allow]
    if exempt:
        all_f = [f for f in all_f if not (f["kind"] == "POS_TOKEN" and f.get("id") in allow)]
    # Осознанные замены глагола ([switches] -> [turns_on]): по-русски нужен
    # другой ключ, парадигма которого есть в verbs.json.
    allow_verb = _verb_allowlist()
    exempt_verb = [f for f in all_f if f["kind"] == "VERB_SWAPPED" and f.get("id") in allow_verb]
    if exempt_verb:
        all_f = [f for f in all_f if not (f["kind"] == "VERB_SWAPPED" and f.get("id") in allow_verb)]
    by_kind = collections.Counter(f["kind"] for f in all_f)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with io.open(OUT, "w", encoding="utf-8") as f:
        json.dump({"summary": dict(by_kind), "findings": all_f}, f, ensure_ascii=False, indent=2)
    print("находок:", len(all_f))
    if exempt:
        print("  POS_TOKEN снято по allowlist (обладатель = подлежащее / идиома):", len(exempt))
    if exempt_verb:
        print("  VERB_SWAPPED снято по allowlist (осознанная замена глагола):", len(exempt_verb))
    if BRAND_SKIPPED:
        print("  UNTRANSLATED снято по allowlist брендов (имя собственное, не переводится):",
              len(BRAND_SKIPPED))
        for b in BRAND_SKIPPED:
            print("    %s %s.%s = %s" % (b["file"], b["id"], b["field"], b["value"]))
    order = ["VERB_SWAPPED", "FROZEN_AUX", "FROZEN_VERB", "BAD_TOKEN", "BAD_PREP",
             "POSSESSIVE_LOST", "POS_TOKEN", "UNTRANSLATED", "YO_MISSING"]
    for k in order:
        if by_kind.get(k):
            print("  %-16s %5d" % (k, by_kind[k]))
    print("\nотчёт:", OUT)
    # Блокирующий гейт: находка -- это непереведённый/битый текст в поставке.
    return 1 if all_f else 0

if __name__ == "__main__":
    sys.exit(main())

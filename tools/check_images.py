# -*- coding: utf-8 -*-
"""Проверка разрешений картинок пака: ванильные размеры и закон 16 px/тайл.

Зачем это отдельная проверка. В Ostranauts размер предметной текстуры задаёт
физический размер объекта на сетке корабля -- Item.cs, установка предмета:

    vScale.x = max(round(tex.width  / 16), 1)     // Item.cs:474
    vScale.y = max(round(tex.height / 16), 1)     // Item.cs:475

то есть ОДИН ТАЙЛ = 16 ПИКСЕЛЕЙ, а квад растягивается по числу пикселей.
Текстура 320x64 на предмете 5x1 тайлов рисует вывеску на 20x4 тайла: киоск
выглядит вчетверо больше ванильного и наезжает на соседние клетки. Так и
случилось с семью вывесками (правка 01.12.2026).

Правила приёмки:
  1) размер совпал с ванильным файлом с тем же именем -- верно (ваниль бывает
     намеренно крупной: у неё есть вывески 320x64 при 5x1 тайлах);
  2) размер совпал с nCols*16 x nRows*16 из items.json -- верно (закон тайла);
  3) мануалы (images/manuals/**) -- документы, размер вольный, проверяется
     только пропорция: она должна попадать в разброс ванильных страниц;
  4) UI-кнопки с исключением из белого списка -- размер задаёт лэйаут, спрайт
     тянется, пропорция не критична;
  5) парный emission-спрайт ItmLitKiosk*.png из LIGHT_COMPANIONS -- ровно того
     же размера, что локализованная основа: плагин кладёт его на ту же вывеску.
Остальное -- ошибка с точными числами.
"""
import io, json, os, struct, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
IMG = os.path.join(ROOT, "langs", "ru", "images")
GAME = os.environ.get("OSTRANAUTS_DIR") or r"C:\Game\steamapps\steamapps\common\Ostranauts"
DATA = os.path.join(GAME, "Ostranauts_Data", "StreamingAssets", "data")
ASSETS = os.path.join(GAME, "Ostranauts_Data", "StreamingAssets")
TILE = 16
# Кнопки главного меню: картинка вписывается лэйаутом, спрайт тянется по rect.
UI_WHITELIST = {
    "GUIBtnCredits.png": "кнопка меню: размер задаёт лэйаут",
    "GUIBtnCreditsIn.png": "кнопка меню: размер задаёт лэйаут",
}
# Ванильные light-спрайты (80x16) нарисованы под ванильную основу 80x16. У пака
# основа плотная, 320x64 (ItemFootprintPatch сажает её на футпринт 5x1 тайлов).
# Русские неоновые оверлеи делает tools/make_kiosk_lights.py из тех же букв; они
# обязаны совпадать с основой по размеру, иначе не лягут на неё пиксель в пиксель.
# basename(light) -> basename(локализованная основа, которую он подсвечивает).
LIGHT_COMPANIONS = {
    "ItmLitKiosk02.png": "ItmKioskSupplies02.png",
    "ItmLitKioskScrap01VORB.png": "ItmKioskScrap01VORB.png",
    "ItmLitKioskSupplies03.png": "ItmKioskSupplies03.png",
}


def png_size(path):
    with open(path, "rb") as f:
        head = f.read(33)
    if head[:8] != b"\x89PNG\r\n\x1a\n":
        return None
    return struct.unpack(">II", head[16:24])


def vanilla_map():
    """basename(lower) -> список (путь, размер) по всем копиям в StreamingAssets."""
    out = {}
    for root, _, files in os.walk(ASSETS):
        for f in files:
            if not f.lower().endswith(".png"):
                continue
            p = os.path.join(root, f)
            s = png_size(p)
            if s:
                out.setdefault(f.lower(), []).append((p, s))
    return out


def item_footprints():
    """strImg -> множество (ширина, высота) в тайлах по items.json."""
    path = os.path.join(DATA, "items", "items.json")
    with io.open(path, encoding="utf-8-sig") as f:
        data = json.load(f)
    records = data if isinstance(data, list) else list(data.values())
    out = {}
    for rec in records:
        img = rec.get("strImg") or ""
        cols = int(rec.get("nCols") or 0)
        adds = rec.get("aSocketAdds") or []
        if not img or cols <= 0 or not adds:
            continue
        out.setdefault(img, set()).add((cols, len(adds) // cols))
    return out


def manual_aspect_range(vanilla):
    vals = []
    for name, copies in vanilla.items():
        if not name.startswith("000.png"):
            continue
        for p, s in copies:
            if "manuals" in p.replace("\\", "/").lower():
                vals.append(s[0] / float(s[1]))
    if not vals:
        return None
    return min(vals) * 0.97, max(vals) * 1.03


def main():
    if not os.path.isdir(IMG):
        print("нет каталога картинок: " + IMG)
        return 2
    vanilla = vanilla_map()
    footprints = item_footprints()
    files = []
    for root, _, names in os.walk(IMG):
        for n in sorted(names):
            if n.lower().endswith(".png"):
                files.append(os.path.join(root, n))
    doc_range = manual_aspect_range(vanilla)
    errors, warnings = [], []
    ok_vanilla = ok_law = ok_dense = ok_light = ok_doc = ok_ui = 0
    for path in sorted(files):
        rel = os.path.relpath(path, IMG).replace("\\", "/")
        size = png_size(path)
        if size is None:
            errors.append("%s: не PNG" % rel)
            continue
        name = os.path.splitext(os.path.basename(path))[0]
        copies = vanilla.get(os.path.basename(path).lower()) or []
        if not copies:
            warnings.append("%s: нет ванильного файла с тем же именем" % rel)
            continue
        van_sizes = {s for _, s in copies}
        if size in van_sizes:
            ok_vanilla += 1
            continue
        expected = {(c * TILE, r * TILE) for c, r in footprints.get(name, set())}
        if size in expected:
            ok_law += 1
            continue
        # Плотная текстура: 32, 48, 64... пикселя на тайл вместо ванильных 16.
        # Допустимо только при равном шаге по обеим осям (иначе картинку
        # растянет) и только потому, что плагин берёт размер визуала из
        # футпринта (ItemFootprintPatch), а не из пикселей текстуры.
        dense = False
        for c, r in footprints.get(name, set()):
            if c > 0 and r > 0 and size[0] % c == 0 and size[1] % r == 0:
                step = size[0] // c
                if step == size[1] // r and step % TILE == 0 and step > TILE:
                    dense = True
                    break
        if dense:
            ok_dense += 1
            continue
        master = LIGHT_COMPANIONS.get(os.path.basename(path))
        if master and os.path.exists(os.path.join(IMG, master)) and size == png_size(os.path.join(IMG, master)):
            ok_light += 1
            continue
        if os.path.basename(path) in UI_WHITELIST:
            ok_ui += 1
            continue
        # Мануалы -- документы: их показывает RawImage с preserveAspect, страница
        # вписывается целиком, поэтому важен не размер, а пропорция: она должна
        # попадать в ванильный разброс. Иначе -- предупреждение, а не ошибка.
        asp = size[0] / float(size[1])
        if rel.startswith("manuals/"):
            if doc_range and doc_range[0] <= asp <= doc_range[1]:
                ok_doc += 1
            else:
                warnings.append("%s: пропорция %.2f вне ванильного разброса" % (rel, asp))
            continue
        van = sorted(van_sizes)[0]
        if expected:
            errors.append("%s: %dx%d, предмету %s нужно %s (закон 16 px/тайл)" % (
                rel, size[0], size[1], name,
                " или ".join("%dx%d" % e for e in sorted(expected))))
        else:
            errors.append("%s: %dx%d против ванильных %dx%d, пропорция %.2f" % (
                rel, size[0], size[1], van[0], van[1], asp))
    print("картинок в паке: %d" % len(files))
    print("  как в ванили: %d" % ok_vanilla)
    print("  по закону 16 px/тайл: %d" % ok_law)
    print("  плотные (32+ px/тайл, патч футпринта): %d" % ok_dense)
    print("  парные неоновые оверлеи (в размер русской основы): %d" % ok_light)
    print("  мануалы (пропорция в ванильном разбросе): %d" % ok_doc)
    print("  UI из белого списка: %d" % ok_ui)
    print("ошибок: %d, предупреждений: %d" % (len(errors), len(warnings)))
    for e in errors:
        print("   ОШИБКА " + e)
    for w in warnings[:10]:
        print("   " + w)
    if len(warnings) > 10:
        print("   ... и ещё предупреждений: %d" % (len(warnings) - 10))
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())

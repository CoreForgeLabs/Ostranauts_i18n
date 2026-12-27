# -*- coding: utf-8 -*-
"""Русские emission-спрайты для неоновых вывесок киосков Ostranauts.

В ванильных items.json у трёх киосков кроме основной текстуры ItmKiosk*.png есть
дочерний светящийся спрайт из lights.json -> aLights: он рисуется ПОВЕРХ основы.
Раньше пак переводил только основу, и поверх русского текста оставалась мелкая
английская ванильная подсветка:

    ItmKioskSupplies02     -> ItmLitKiosk02           WE BUY CRAP      (BlueNeon)
    ItmKioskScrap01VORB    -> ItmLitKioskScrap01VORB  WE <recycle> CRAP (BlueNeon)
    ItmKioskSupplies03     -> ItmLitKioskSupplies03   LICENSEES ONLY   (YellowMap)

Скрипт делает русские оверлеи ИЗ УЖЕ ЛОКАЛИЗОВАННЫХ основных текстур пака:
берёт яркие нейтральные штрихи кириллицы, отсеивает цветные значки (рыбку,
мешочек) и оставляет только буквы / серый знак переработки. Затем красит буквы
в исходные неоновые цвета ванили (голубой BlueNeon и янтарный YellowMap) и
добавляет мягкое свечение. Ни один пиксель ванильного английского не используется.

Размер 320x64 выбран намеренно: это ровно плотность русской основы (64 px/тайл).
Плагин (ItemFootprintPatch) после подгонки родителя под футпринт пересчитывает
dictLightSprites; для плотного парного оверлея из пака localScale = 1, поэтому он
ложится на вывеску пиксель в пиксель. Ванильные light-спрайты остаются 80x16.

Запуск:  python tools/make_kiosk_lights.py
Зависимости: Pillow, numpy, opencv-python (cv2).
"""
from pathlib import Path

import cv2
import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
IMG = ROOT / "langs" / "ru" / "images"
OUT_SIZE = (320, 64)

# master: основа из пака; lit: имя ванильного light-спрайта, который заменяем.
# roi: окно с буквами, чтобы не задеть верхнюю кромку и шум фона.
KIOSKS = {
    "ItmKioskSupplies02": dict(
        lit="ItmLitKiosk02", title="СКУПКА ХЛАМА", color="blue", roi=(10, 14, 306, 45),
    ),
    "ItmKioskScrap01VORB": dict(
        lit="ItmLitKioskScrap01VORB", title="МЫ ♻ ХЛАМ", color="blue", roi=(14, 12, 306, 56),
    ),
    "ItmKioskSupplies03": dict(
        lit="ItmLitKioskSupplies03", title="ТОЛЬКО ЛИЦЕНЗИАТАМ", color="yellow", roi=(8, 18, 312, 43),
    ),
}

# Средние цвета ванильных ItmLitKiosk02 / Scrap01VORB и Supplies03 по уровням
# альфы (0..255): тёмная насыщенная кайма -> почти белое ядро. Это straight RGBA.
RAMPS = {
    "blue": [
        (0, (0, 135, 186)), (30, (0, 136, 187)), (75, (0, 139, 189)),
        (130, (8, 148, 195)), (190, (58, 179, 214)), (238, (150, 230, 240)),
        (255, (196, 255, 253)),
    ],
    "yellow": [
        (0, (234, 186, 0)), (30, (234, 186, 0)), (75, (234, 186, 1)),
        (130, (235, 188, 12)), (190, (238, 197, 46)), (238, (246, 222, 123)),
        (255, (252, 242, 193)),
    ],
}


def smooth(x):
    x = np.clip(x, 0.0, 1.0)
    return x * x * (3.0 - 2.0 * x)


def ramp(alpha_u8, color):
    """Цвет неона по альфе: интерполяция наблюдаемой ванильной рампы."""
    pts = RAMPS[color]
    xs = [p[0] for p in pts]
    t = alpha_u8.astype(np.float32)
    out = np.zeros(t.shape + (3,), np.float32)
    for c in range(3):
        out[..., c] = np.interp(t, xs, [p[1][c] for p in pts])
    return np.rint(out).astype(np.uint8)


def glyph_mask(name, sp):
    """Чистая маска русских светящихся штрихов на основе локализованной PNG."""
    with Image.open(IMG / (name + ".png")) as src:
        a = np.asarray(src.convert("RGBA")).astype(np.float32)
    if a.shape[1::-1] != OUT_SIZE:
        raise ValueError("%s: основа должна быть %dx%d, а не %dx%d" % (
            (name,) + OUT_SIZE + a.shape[1::-1]))
    rgb, alpha = a[..., :3], a[..., 3] / 255.0
    r, g, b = (rgb[..., i] for i in range(3))
    lum = 0.2126 * r + 0.7152 * g + 0.0722 * b
    chroma = rgb.max(axis=2) - rgb.min(axis=2)
    warm = r - b  # краснота относительно синего: у мешочка она заметно выше
    opaque = np.clip(alpha * 4.0, 0.0, 1.0)
    if sp["color"] == "blue":
        # Холодная серая краска букв: ярче фона, но темнее бликов цветных значков.
        ink = (smooth((lum - 76.0) / (122.0 - 76.0))
               * (1.0 - smooth((lum - 151.0) / (163.0 - 151.0)))
               * np.clip((15.0 - chroma) / 11.0, 0.0, 1.0)
               * np.clip((7.5 - warm) / 4.0, 0.0, 1.0) * opaque)
    else:
        # У жёлтой вывески другой шрифт: буквы светлее и чуть теплее по оттенку.
        ink = (smooth((lum - 92.0) / (160.0 - 92.0))
               * np.clip((14.0 - chroma) / 6.0, 0.0, 1.0) * opaque)
    x0, y0, x1, y1 = sp["roi"]
    roi = np.zeros(lum.shape, np.float32)
    roi[y0:y1, x0:x1] = 1.0
    ink *= roi

    # Бинаризация убирает крапчатость старой краски; closing затягивает мелкие
    # дырочки в штрихах, не заливая просветы букв А/О. Мелкие островки (<14 px)
    # отбрасываем: это случайные блики и шум, а не элементы букв.
    binary = (ink > 0.42).astype(np.uint8)
    kernel = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (3, 3))
    closed = cv2.morphologyEx(binary, cv2.MORPH_CLOSE, kernel)
    count, labels, stats, _ = cv2.connectedComponentsWithStats(closed, 8)
    clean = np.zeros_like(binary)
    for i in range(1, count):
        if stats[i, cv2.CC_STAT_AREA] >= 14:
            clean[labels == i] = 1

    if name == "ItmKioskSupplies02":
        # Цветная рыбка перекрывает верх последней «А»; её серые блики не должны
        # светиться. Берём чистый контур такой же «А» этого же шрифта левее
        # (x=229) и переносим на 52 px вправо, на место закрытой буквы (x=281).
        tpl = next(i for i in range(1, count)
                   if stats[i, cv2.CC_STAT_LEFT] == 229 and stats[i, cv2.CC_STAT_TOP] == 16)
        bad = next(i for i in range(1, count)
                   if stats[i, cv2.CC_STAT_LEFT] == 281 and stats[i, cv2.CC_STAT_TOP] == 17)
        if stats[tpl, cv2.CC_STAT_AREA] != 290 or stats[bad, cv2.CC_STAT_AREA] != 244:
            raise RuntimeError("Изменилась основа Supplies02: проверьте привязку буквы А")
        clean[labels == bad] = 0
        clean[np.roll(labels == tpl, 52, axis=1)] = 1
    return clean


def render_light(name, sp):
    """Собрать 320x64 RGBA: мягкий штрих + неоновый ореол, цвет по альфе."""
    clean = glyph_mask(name, sp).astype(np.float32)
    # Лёгкое размытие даёт antialias при point-фильтрации; ядро остаётся плотным.
    core = cv2.GaussianBlur(clean, (0, 0), 0.55)
    core = np.clip((core - 0.12) / (0.82 - 0.12), 0.0, 1.0)
    # Ореол ограничен: он подсвечивает фон рядом с буквами, но не размывает текст.
    glow = cv2.GaussianBlur(clean, (0, 0), 1.6) * 0.9
    alpha = np.rint(np.clip(np.maximum(core, glow), 0.0, 1.0) * 255.0).astype(np.uint8)
    color = ramp(alpha, sp["color"])
    color[alpha == 0] = 0
    return Image.fromarray(np.dstack([color, alpha]), "RGBA")


def main():
    for name, sp in KIOSKS.items():
        out = render_light(name, sp)
        path = IMG / (sp["lit"] + ".png")
        out.save(path, format="PNG", optimize=True)
        a = np.asarray(out)[..., 3]
        print("%s -> %s  %dx%d RGBA; alpha>0: %d, >128: %d, 255: %d" % (
            name, path.name, out.width, out.height,
            int((a > 0).sum()), int((a > 128).sum()), int((a == 255).sum())))


if __name__ == "__main__":
    main()

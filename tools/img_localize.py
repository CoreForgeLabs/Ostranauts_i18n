
# -*- coding: utf-8 -*-
"""Локальная замена текста на PNG: оригинальный арт сохраняется, меняются только боксы текста."""
import json, sys, os
import numpy as np, cv2
from PIL import Image, ImageDraw, ImageFont

FONT_R = "langs/ru/fonts/RobotoCondensed-Bold.ttf"
FONT_C = "langs/ru/fonts/RobotoCondensed-Regular.ttf"

def pick_color(img, box):
    x,y,w,h = box
    a = np.asarray(img.crop((x,y,x+w,y+h)).convert("RGB")).reshape(-1,3).astype(np.float32)
    q = (a//16).astype(np.int32)
    keys, counts = np.unique(q[:,0]*1024+q[:,1]*32+q[:,2], return_counts=True)
    bgk = keys[np.argmax(counts)]
    bg = a[(q[:,0]*1024+q[:,1]*32+q[:,2]) == bgk].mean(axis=0)
    d = np.linalg.norm(a-bg, axis=1)
    thr = max(35.0, float(np.percentile(d, 65)))
    sel = a[d > thr]
    if len(sel) < 12:
        return (255,255,255) if bg.mean() < 110 else (20,20,20)
    return tuple(int(v) for v in sel.mean(axis=0))

def erase_glyphs(img_arr, box, thr=45, grow=2):
    """Стирает только пиксели букв (по цветовому расстоянию от фона), сохраняя фактуру вокруг."""
    x,y,w,h = box
    patch = img_arr[max(0,y):y+h, max(0,x):x+w]
    a = patch.reshape(-1,3).astype(np.float32)
    q = (a//16).astype(np.int32)
    keys, counts = np.unique(q[:,0]*1024+q[:,1]*32+q[:,2], return_counts=True)
    bgk = keys[np.argmax(counts)]
    bg = a[(q[:,0]*1024+q[:,1]*32+q[:,2]) == bgk].mean(axis=0)
    d = np.linalg.norm(a-bg, axis=1).reshape(patch.shape[:2])
    m = np.zeros(img_arr.shape[:2], np.uint8)
    m[max(0,y):y+h, max(0,x):x+w] = (d > thr).astype(np.uint8)*255
    if grow: m = cv2.dilate(m, np.ones((grow*2+1, grow*2+1), np.uint8))
    return cv2.inpaint(img_arr, m, 3, cv2.INPAINT_TELEA)

def erase(img_arr, box, grow=2):
    x,y,w,h = box
    m = np.zeros(img_arr.shape[:2], np.uint8)
    m[max(0,y-grow):y+h+grow, max(0,x-grow):x+w+grow] = 255
    return cv2.inpaint(img_arr, m, 3, cv2.INPAINT_TELEA)

def draw_fit(draw, box, text, color, align="center", bold=True, tracking=0.0, max_scale=1.15, shadow=None):
    if "\n" in text:  # multiline: подбираем кегль по самой длинной строке и сумме высот
        lines = text.split("\n")
        x,y,w,h = box
        for size in range(int(h*max_scale/len(lines)*1.15), 5, -1):
            f = ImageFont.truetype(FONT_R if bold else FONT_C, size)
            widths = [draw.textlength(l, font=f) for l in lines]
            heights = [draw.textbbox((0,0), l, font=f)[3] for l in lines]
            if max(widths) <= w*1.02 and sum(heights) <= h*1.12:
                break
        total = sum(heights)
        cy = y + (h-total)/2
        for l, wd in zip(lines, widths):
            cx = x + (w-wd)/2 if align=="center" else x
            if shadow:
                draw.text((cx+shadow[0], cy+shadow[0]), l, font=f, fill=tuple(shadow[1]))
            draw.text((cx, cy), l, font=f, fill=color)
            cy += f.size*1.02
        return
    x,y,w,h = box
    font_path = FONT_R if bold else FONT_C
    best = None
    for size in range(int(h*max_scale), 6, -1):
        f = ImageFont.truetype(font_path, size)
        bb = draw.textbbox((0,0), text, font=f)
        tw, th = bb[2]-bb[0] + tracking*size*max(0,len(text)-1), bb[3]-bb[1]
        if tw <= w*1.02 and th <= h*1.15:
            best = (f, tw, th, bb); break
    if best is None:
        f = ImageFont.truetype(font_path, 6); bb = draw.textbbox((0,0), text, font=f)
        best = (f, bb[2]-bb[0], bb[3]-bb[1], bb)
    f, tw, th, bb = best
    if tracking:
        # посимвольная отрисовка с трекингом
        total = tw
        cx = x + (w-total)/2 if align=="center" else x
        cy = y + (h-th)/2 - bb[1]
        for ch in text:
            draw.text((cx, cy), ch, font=f, fill=color)
            cx += draw.textlength(ch, font=f) + tracking*f.size
    else:
        cx = x + (w-tw)/2 if align=="center" else x
        cy = y + (h-th)/2 - bb[1]
        if shadow:
            off, sc = shadow[0], tuple(shadow[1])
            draw.text((cx+off, cy+off), text, font=f, fill=sc)
        draw.text((cx, cy), text, font=f, fill=color)

def run(spec_path):
    spec = json.load(open(spec_path, encoding="utf-8"))
    for job in spec["jobs"]:
        src = job["src"]; dst = job["dst"]
        img = Image.open(src).convert("RGB")
        arr = cv2.cvtColor(np.asarray(img), cv2.COLOR_RGB2BGR)
        for b in job["boxes"]:
            mode = b.get("erase", "glyphs")
            arr = erase_glyphs(arr, tuple(b["box"]), b.get("thr", 45), b.get("grow", 2)) if mode == "glyphs" else erase(arr, tuple(b["box"]), b.get("grow", 2))
        img = Image.fromarray(cv2.cvtColor(arr, cv2.COLOR_BGR2RGB))
        dr = ImageDraw.Draw(img)
        for b in job["boxes"]:
            color = tuple(b["color"]) if "color" in b else pick_color(Image.open(src).convert("RGB"), tuple(b["box"]))
            sh = b.get("shadow")
            draw_fit(dr, tuple(b["box"]), b["text"], color, b.get("align","center"), b.get("bold",True), b.get("tracking",0.0), 1.15, tuple(sh) if sh else None)
        img.save(dst)
        print("OK", dst, img.size)
if __name__ == "__main__":
    run(sys.argv[1])

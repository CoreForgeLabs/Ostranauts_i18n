
import sys
from PIL import Image, ImageDraw, ImageFont
names = sys.argv[1:]
pairs = [(f, "imgloc/sign/in/"+f, "imgloc/fix/"+f) for f in names]
pad, labelh = 12, 22
W = max(Image.open(o).width for _,o,_ in pairs) + pad*2
rows = []
for f,o,n in pairs:
    io_, inn = Image.open(o).convert("RGB"), Image.open(n).convert("RGB")
    h = max(io_.height, inn.height)
    rows.append((f, io_, inn, h))
H = sum(labelh*2 + h + 10 for _,_,_,h in rows) + pad
canvas = Image.new("RGB", (W, H), (28,30,34))
dr = ImageDraw.Draw(canvas)
try: fnt = ImageFont.truetype("langs/ru/fonts/RobotoCondensed-Bold.ttf", 14)
except: fnt = ImageFont.load_default()
y = pad
for f, io_, inn, h in rows:
    dr.text((pad, y), f + "  —  ОРИГИНАЛ", fill=(200,200,200), font=fnt); y += labelh
    canvas.paste(io_, (pad, y)); y += h + 4
    dr.text((pad, y), f + "  —  РУССКИЙ (локальная замена текста, арт не тронут)", fill=(140,220,140), font=fnt); y += labelh
    canvas.paste(inn, (pad, y)); y += h + 12
canvas.save("tools/_sheet_fix1.png")
print("sheet", canvas.size)


from PIL import Image, ImageDraw, ImageFont
pairs = [("docks.png","imgloc/sign/in/docks.png","imgloc/fix/docks.png"),
         ("SSW.png","imgloc/sign/in/SSW.png","imgloc/fix/SSW.png"),
         ("salvagePermit.png","imgloc/sign/in/salvagePermit.png","imgloc/fix/salvagePermit.png"),
         ("1.png (киоск)","imgloc/sign/in/1.png","imgloc/sign/out/1.png")]
pad, lab = 14, 26
W = max(Image.open(o).width for _,o,_ in pairs) + pad*2
tot = pad
for _,o,n in pairs:
    tot += lab*2 + Image.open(o).height + Image.open(n).height + 26
canvas = Image.new("RGB",(W,tot+pad),(26,28,32)); dr = ImageDraw.Draw(canvas)
f = ImageFont.truetype("langs/ru/fonts/RobotoCondensed-Bold.ttf", 15)
y = pad
for name,o,n in pairs:
    io_, inn = Image.open(o).convert("RGB"), Image.open(n).convert("RGB")
    dr.text((pad,y), name+"  —  ОРИГИНАЛ (английский)", fill=(190,190,190), font=f); y += lab
    canvas.paste(io_,(pad,y)); y += io_.height + 6
    dr.text((pad,y), name+"  —  РУССКИЙ ВАРИАНТ", fill=(130,220,130), font=f); y += lab
    canvas.paste(inn,(pad,y)); y += inn.height + 14
canvas.save("tools/_sheet_fix2.png"); print("sheet", canvas.size)

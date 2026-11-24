
from PIL import Image, ImageDraw, ImageFont
items=[("ENCImprisoned.png","imgloc/sign/in/ENCImprisoned.png","imgloc/fix/ENCImprisoned.png",(384,444,596,536),4),
       ("salvagePermit.png","imgloc/sign/in/salvagePermit.png","imgloc/fix/salvagePermit.png",None,2)]
pad,lab=12,24
f=ImageFont.truetype("langs/ru/fonts/RobotoCondensed-Bold.ttf",15)
blocks=[]
for name,o,n,box,z in items:
    io_,inn=Image.open(o).convert("RGB"),Image.open(n).convert("RGB")
    if box: io_,inn=io_.crop(box),inn.crop(box)
    io_=io_.resize((io_.width*z,io_.height*z),Image.LANCZOS); inn=inn.resize((inn.width*z,inn.height*z),Image.LANCZOS)
    blocks.append((name,io_,inn))
W=max(b[1].width for b in blocks)+pad*2
H=pad+sum(lab*2+b[1].height+b[2].height+20 for b in blocks)
c=Image.new("RGB",(W,H),(26,28,32)); d=ImageDraw.Draw(c); y=pad
for name,io_,inn in blocks:
    d.text((pad,y),name+" — ОРИГИНАЛ (увеличено)",fill=(190,190,190),font=f); y+=lab
    c.paste(io_,(pad,y)); y+=io_.height+4
    d.text((pad,y),name+" — РУССКИЙ (локальная замена букв, арт не тронут)",fill=(130,220,130),font=f); y+=lab
    c.paste(inn,(pad,y)); y+=inn.height+16
c.save("tools/_sheet_fix3.png"); print("sheet3",c.size)

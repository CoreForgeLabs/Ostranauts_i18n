
from PIL import Image, ImageDraw, ImageFont
files=[("docks.png","imgloc/sign/in/docks.png","langs/ru/images/docks.png",None,1),
       ("SSW.png","imgloc/sign/in/SSW.png","langs/ru/images/SSW.png",None,1),
       ("salvagePermit.png","imgloc/sign/in/salvagePermit.png","langs/ru/images/salvagePermit.png",None,1),
       ("ENCImprisoned.png","imgloc/sign/in/ENCImprisoned.png","langs/ru/images/ENCImprisoned.png",(380,440,600,540),2),
       ("1.png (киоск)","imgloc/sign/in/1.png","langs/ru/images/1.png",None,1)]
pad,lab=14,24
bl=[]
for name,o,n,box,z in files:
    io_,inn=Image.open(o).convert("RGB"),Image.open(n).convert("RGB")
    if box: io_,inn=io_.crop(box),inn.crop(box)
    if z>1:
        io_=io_.resize((io_.width*z,io_.height*z),Image.LANCZOS); inn=inn.resize((inn.width*z,inn.height*z),Image.LANCZOS)
    bl.append((name,io_,inn))
W=max(b[1].width for b in bl)+pad*2
H=pad+sum(lab*2+b[1].height+b[2].height+22 for b in bl)
c=Image.new("RGB",(W,H),(24,26,30)); d=ImageDraw.Draw(c)
f=ImageFont.truetype("langs/ru/fonts/RobotoCondensed-Bold.ttf",15)
fs_=ImageFont.truetype("langs/ru/fonts/RobotoCondensed-Regular.ttf",12)
y=pad
for name,io_,inn in bl:
    d.text((pad,y),name+"   АНГЛИЙСКИЙ ОРИГИНАЛ",fill=(170,170,170),font=f); y+=lab
    c.paste(io_,(pad,y)); y+=io_.height+4
    d.text((pad,y),name+"   РУССКИЙ (текст заменён, арт не перерисован)",fill=(120,215,120),font=f); y+=lab
    c.paste(inn,(pad,y)); y+=inn.height+16
c.save("tools/_signs_final.png"); print("итог",c.size)


import sys, os
import numpy as np
from PIL import Image

def content_bbox(im, thr=40, pad=2):
    g=np.array(im.convert("L")).astype(int)
    m=g>thr
    ys,xs=np.where(m)
    if len(xs)==0: return (0,0,im.width,im.height)
    x0,y0,x1,y1=int(xs.min()),int(ys.min()),int(xs.max())+1,int(ys.max())+1
    return (max(0,x0-pad),max(0,y0-pad),min(im.width,x1+pad),min(im.height,y1+pad))

def align(orig_path, gen_path, out_path, thr=40):
    o=Image.open(orig_path).convert("RGBA")
    g=Image.open(gen_path).convert("RGBA")
    ob=content_bbox(o,thr); gb=content_bbox(g,thr)
    ga=g.crop(gb)
    target_size=(ob[2]-ob[0], ob[3]-ob[1])
    ga=ga.resize(target_size, Image.LANCZOS)
    out=o.copy()
    out.paste(ga, (ob[0],ob[1]))
    out.save(out_path)
    return ob, gb, out.size

if __name__=="__main__":
    ob,gb,sz=align(sys.argv[1],sys.argv[2],sys.argv[3])
    print("orig bbox",ob,"gen bbox",gb,"->",sys.argv[3],sz)

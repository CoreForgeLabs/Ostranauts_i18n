
# -*- coding: utf-8 -*-
"""Пересборка normal-map под новый текст: берём градиент яркости готовой картинки в боксе текста."""
import json, sys, os
import numpy as np, cv2
from PIL import Image

def build(spec_path):
    spec = json.load(open(spec_path, encoding="utf-8"))
    for job in spec["jobs"]:
        src, dst = job["src"], job["dst"]
        nsrc = src[:-4] + "n.png"
        if not os.path.exists(nsrc):
            print("нет normal-map:", os.path.basename(nsrc)); continue
        col = cv2.cvtColor(np.asarray(Image.open(dst).convert("RGB")), cv2.COLOR_RGB2BGR)
        nrm = cv2.cvtColor(np.asarray(Image.open(nsrc).convert("RGB")), cv2.COLOR_RGB2BGR).astype(np.float32)/255.0
        for b in job["boxes"]:
            x,y,w,h = b["box"]
            x0,y0,x1,y1 = max(0,x), max(0,y), min(col.shape[1], x+w), min(col.shape[0], y+h)
            patch = cv2.cvtColor(col[y0:y1, x0:x1], cv2.COLOR_BGR2GRAY).astype(np.float32)
            patch = cv2.GaussianBlur(patch, (3,3), 0)
            gx = cv2.Sobel(patch, cv2.CV_32F, 1, 0, ksize=3)/8.0
            gy = cv2.Sobel(patch, cv2.CV_32F, 0, 1, ksize=3)/8.0
            k = 2.2
            nx, ny, nz = -gx*k, -gy*k, np.full_like(gx, 40.0)
            ln = np.sqrt(nx*nx+ny*ny+nz*nz)+1e-6
            nx, ny, nz = nx/ln, ny/ln, nz/ln
            out = np.dstack([nx, ny, nz])*0.5+0.5
            nrm[y0:y1, x0:x1] = out
        dstn = dst[:-4] + "n.png"
        Image.fromarray(cv2.cvtColor((np.clip(nrm,0,1)*255).astype(np.uint8), cv2.COLOR_BGR2RGB)).save(dstn)
        print("OK", os.path.basename(dstn))

if __name__ == "__main__":
    build(sys.argv[1])

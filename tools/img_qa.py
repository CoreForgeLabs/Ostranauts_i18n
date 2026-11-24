
import sys, json
from PIL import Image, ImageFilter
import numpy as np

def lap_var(gray):
    a = np.asarray(gray, dtype=np.float32)
    k = np.array([[0,1,0],[1,-4,1],[0,1,0]], dtype=np.float32)
    from numpy.lib.stride_tricks import sliding_window_view
    if a.shape[0] < 3 or a.shape[1] < 3: return 0.0
    w = sliding_window_view(a, (3,3))
    return float((w*k).sum(axis=(2,3)).var())

def hf_ratio(gray):
    a = np.asarray(gray, dtype=np.float32)
    f = np.abs(np.fft.fftshift(np.fft.fft2(a)))
    h, w = f.shape
    cy, cx = h//2, w//2
    yy, xx = np.ogrid[:h, :w]
    r = np.sqrt((yy-cy)**2 + (xx-cx)**2)
    m = r < 0.18*min(h, w)
    tot = f.sum() + 1e-9
    return float(f[~m].sum()/tot)

rows = []
for name in sys.argv[1:]:
    o = Image.open("imgloc/sign/in/%s" % name).convert("RGB")
    n = Image.open("langs/ru/images/%s" % name).convert("RGB")
    go, gn = o.convert("L"), n.convert("L")
    rows.append(dict(name=name, orig=list(o.size), new=list(n.size),
                     lap_o=round(lap_var(go),1), lap_n=round(lap_var(gn),1),
                     hf_o=round(hf_ratio(go),3), hf_n=round(hf_ratio(gn),3)))
print(json.dumps(rows, ensure_ascii=False, indent=1))

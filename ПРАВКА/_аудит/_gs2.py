
import pathlib, json, re
g=pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/Ostranauts_Data/StreamingAssets")
hits=[]
for p in g.rglob("*.json"):
    try: t=p.read_bytes().decode("utf-8-sig")
    except Exception: continue
    if "TUT_DESC_CalibrateCCW" in t or "GUI_MFD_RETURN_TO" in t:
        hits.append(str(p.relative_to(g)))
print("files:",hits[:10])
for h in hits[:3]:
    t=(g/h).read_bytes().decode("utf-8-sig")
    for key in ["TUT_DESC_CalibrateCCW","GUI_MFD_RETURN_TO"]:
        i=t.find(key)
        if i>=0: print(h,"|",key,"|",repr(t[i:i+180]))


import pathlib, json
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
g=pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/Ostranauts_Data/StreamingAssets/data")
# GUI_MFD_RETURN_TO anywhere in game?
found=[]
for p in g.rglob("*.json"):
    try: t=p.read_bytes().decode("utf-8-sig")
    except Exception: continue
    if "GUI_MFD_RETURN_TO" in t: found.append(str(p.relative_to(g)))
print("GUI_MFD_RETURN_TO in game files:",found)
# XXX in en?
en=json.loads((root/"langs"/"en"/"data"/"interactions.json").read_bytes().decode("utf-8-sig"))
ru=json.loads((root/"langs"/"ru"/"data"/"interactions.json").read_bytes().decode("utf-8-sig"))
xxx=[k for k,v in ru.items() if isinstance(v,dict) and any(isinstance(x,str) and x.strip()=="XXX" for x in v.values())]
print("ru objects with XXX:",len(xxx))
enxxx=[k for k in xxx if k in en and any(isinstance(x,str) and x.strip()=="XXX" for x in en[k].values())]
print("of those, en also XXX:",len(enxxx))
print("sample en value:",en.get(xxx[0]) if xxx else None)

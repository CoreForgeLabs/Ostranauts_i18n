
import pathlib, json
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
g=pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/Ostranauts_Data/StreamingAssets/data")
def load(p): return json.loads(p.read_bytes().decode("utf-8-sig"))
for cat in ["conditions","installables","cooverlays","condowners","ships","interactions"]:
    ru=load(root/"langs"/"ru"/"data"/(cat+".json")); en=load(root/"langs"/"en"/"data"/(cat+".json"))
    extra=sorted(set(ru)-set(en))
    # check presence in game data
    present=0
    for k in extra[:60]:
        hit=False
        for p in g.rglob("*.json"):
            try: t=p.read_bytes().decode("utf-8-sig")
            except Exception: continue
            if '"'+k+'"' in t: hit=True; break
        if hit: present+=1
    print(cat,"extra",len(extra),"of first",min(60,len(extra)),"present in game:",present,"sample:",extra[:5])


import pathlib, json
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
g=pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/Ostranauts_Data/StreamingAssets/data")
def load(p): return json.loads(p.read_bytes().decode("utf-8-sig"))
gs=pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/Ostranauts_Data/StreamingAssets/data/strings/strings.json")
av=json.loads(gs.read_bytes().decode("utf-8-sig"))[0]["aValues"]
gamekeys={av[i] for i in range(0,len(av)-1,2)}
print("GUI_REFUEL_SUB in game:", "GUI_REFUEL_SUB" in gamekeys)
en=load(root/"langs"/"en"/"strings.json")
print("en GUI_REFUEL_SUB:",repr(en.get("GUI_REFUEL_SUB")))
ru=load(root/"langs"/"ru"/"strings.json")
print("ru has:", "GUI_REFUEL_SUB" in ru)
for cat in ["interactions","info","condowners","ships"]:
    e=load(root/"langs"/"en"/"data"/(cat+".json")); r=load(root/"langs"/"ru"/"data"/(cat+".json"))
    miss=sorted(set(e)-set(r))
    present=[]
    for k in miss:
        hit=False
        for p in g.rglob("*.json"):
            try: t=p.read_bytes().decode("utf-8-sig")
            except Exception: continue
            if '"'+k+'"' in t: hit=True; break
        if hit: present.append(k)
    print(cat,"missing",len(miss),"present in game:",len(present),present[:10])

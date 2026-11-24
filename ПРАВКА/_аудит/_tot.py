
import pathlib, json, collections
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
game = pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/BepInEx/plugins/OstraI18n/langs/ru")
rubase=root/"langs"/"ru"
print("repo images",len(list((rubase/"images").rglob("*"))),"game images",len(list((game/"images").rglob("*"))))
CATS = ["interactions","careers","conditions","pda_apps","installables","cooverlays","condowners","ledgerdefs","pledges","slots","headlines","plots","market_CoCollections","ads","rooms","jobitems","racing_tracks","context","racing_leagues","info","market_Production","tips","attackmodes_coAttacks","ships","homeworlds"]
def load(p): return json.loads(p.read_bytes().decode("utf-8-sig"))
def flatten(o,p=""):
    out=[]
    if isinstance(o,dict):
        for k,v in o.items(): out+=flatten(v,p+"/"+str(k))
    elif isinstance(o,list):
        for i,v in enumerate(o): out+=flatten(v,p+f"[{i}]")
    else: out.append((p,o))
    return out
tot=0; cyr=0
import re
c=re.compile(r"[А-Яа-яЁё]")
for rel in [f"data/{x}.json" for x in CATS]+["strings.json"]+[f"ui/{p.name}" for p in (rubase/"ui").glob("*.json")]:
    d=dict(flatten(load(rubase/rel)))
    for k,v in d.items():
        if isinstance(v,str) and v.strip():
            tot+=1
            if c.search(v): cyr+=1
print("total non-empty ru strings in overlay files:",tot,"with cyrillic:",cyr, "pct", round(100*cyr/tot,2))

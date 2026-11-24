
import pathlib, json, collections
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
rubase=root/"langs"/"ru"; enbase=root/"langs"/"en"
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
tot=0; per={}
for rel in [f"data/{c}.json" for c in CATS]+["strings.json"]+[f"ui/{p.name}" for p in (rubase/"ui").glob("*.json")]:
    d=dict(flatten(load(rubase/rel)))
    n=sum(1 for k,v in d.items() if isinstance(v,str) and not v.strip())
    if n: per[rel]=n; tot+=n
print("empty values in overlay files:",tot,per)
# info strTutorialKey missing list
e=load(enbase/"data"/"info.json"); r=load(rubase/"data"/"info.json")
miss=[(k,e[k]["strTutorialKey"]) for k in e if k in r and "strTutorialKey" in e[k] and "strTutorialKey" not in r[k]]
print("info strTutorialKey missing:",len(miss))
for k,v in miss: print("  ",k,"=>",v)
# interactions/condowners missing objects
for cat in ["interactions","condowners"]:
    ee=load(enbase/"data"/(cat+".json")); rr=load(rubase/"data"/(cat+".json"))
    print(cat,"missing objects:",sorted(set(ee)-set(rr)))

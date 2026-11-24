
import pathlib, json, re, collections
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
enbase=root/"langs"/"en"; rubase=root/"langs"/"ru"
def load(p): return json.loads(p.read_bytes().decode("utf-8-sig"))
def flatten(o,p=""):
    out=[]
    if isinstance(o,dict):
        for k,v in o.items(): out+=flatten(v,p+"/"+str(k))
    elif isinstance(o,list):
        for i,v in enumerate(o): out+=flatten(v,p+f"[{i}]")
    else: out.append((p,o))
    return out
for rel in ["strings.json","data/info.json","data/interactions.json","data/condowners.json","data/ships.json"]:
    e=dict(flatten(load(enbase/rel))); r=dict(flatten(load(rubase/rel)))
    miss=sorted(set(e)-set(r))
    print("===",rel,"missing",len(miss))
    for k in miss[:20]:
        print("   ",k,"=>",str(e[k])[:90].replace("\n","\\n"))

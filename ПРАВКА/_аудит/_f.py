
import pathlib, json, re, collections
from fontTools.ttLib import TTFont
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
rubase = root/"langs"/"ru"
CATS = ["interactions","careers","conditions","pda_apps","installables","cooverlays","condowners","ledgerdefs","pledges","slots","headlines","plots","market_CoCollections","ads","rooms","jobitems","racing_tracks","context","racing_leagues","info","market_Production","tips","attackmodes_coAttacks","ships","homeworlds"]
files=[f"data/{c}.json" for c in CATS]+["strings.json"]+[f"ui/{p.name}" for p in (rubase/"ui").glob("*.json")]
def load(p): return json.loads(p.read_bytes().decode("utf-8-sig"))
def flatten(o,p=""):
    out=[]
    if isinstance(o,dict):
        for k,v in o.items(): out+=flatten(v,p+"/"+str(k))
    elif isinstance(o,list):
        for i,v in enumerate(o): out+=flatten(v,p+f"[{i}]")
    else: out.append((p,o))
    return out
chars=collections.Counter()
for rel in files:
    try: d=dict(flatten(load(rubase/rel)))
    except Exception: continue
    for k,v in d.items():
        if isinstance(v,str): chars.update(v)
print("unique chars in ru strings:", len(chars))
print("non-ascii unique:", len([c for c in chars if ord(c)>127]))
cov={}
for f in sorted((rubase/"fonts").glob("*.ttf")):
    try:
        t=TTFont(str(f), fontNumber=0, lazy=True)
        cmap=set()
        for tb in t["cmap"].tables: cmap |= set(tb.cmap.keys())
        t.close()
    except Exception as e:
        cov[f.name]={"err":str(e)}; continue
    missing=sorted(c for c in chars if ord(c) not in cmap)
    cov[f.name]={"glyphs":len(cmap),"missing":len(missing),"missing_chars":"".join(missing)[:400]}
for k,v in cov.items(): print(k, v.get("glyphs"), "missing", v.get("missing"), repr(v.get("missing_chars",""))[:300])
pathlib.Path(r"F:/DEV2/ostra_i18n/ПРАВКА/_аудит/_fonts.json").write_text(json.dumps({"chars":dict(chars),"cov":cov},ensure_ascii=False),encoding="utf-8")

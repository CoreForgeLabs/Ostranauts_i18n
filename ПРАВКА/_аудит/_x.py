
import pathlib, json, re, collections
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
rubase=root/"langs"/"ru"; enbase=root/"langs"/"en"
def load(p): return json.loads(p.read_bytes().decode("utf-8-sig"))
s=load(rubase/"strings.json")
ui={}
for p in (rubase/"ui").glob("*.json"):
    d=load(p)
    if isinstance(d,list):
        for blk in d:
            if isinstance(blk,dict) and isinstance(blk.get("dict"),dict): ui.update(blk["dict"])
    elif isinstance(d,dict): ui.update(d)
shadow=[k for k in s if k in ui and s[k]!=ui[k]]
print("shadowed keys (strings.json overridden by ui):",len(shadow), shadow[:15])
print("ui keys total:",len(ui))
# empty values in strings.json
empt=[k for k,v in s.items() if isinstance(v,str) and not v.strip()]
print("empty in strings.json:",len(empt),empt[:20])
# numeric placeholders
tok=re.compile(r"\{[^{}]*\}")
allv=[v for v in s.values() if isinstance(v,str)]
print("numeric-ish tokens in ru strings.json:",collections.Counter(t for v in allv for t in tok.findall(v)).most_common(15))
# ui/prefabs issue
pf=load(rubase/"ui"/"prefabs.json")
for blk in pf:
    d=blk.get("dict",{})
    k="GUI_CANVASSCREEN_TXTBODY_B_RANDOMISED_NAMES_FACES_B_SIZ"
    for kk,vv in d.items():
        if kk.startswith("GUI_CANVASSCREEN_TXTBODY_B_RANDOMISED_NAMES_FACES_B_SIZ"):
            print("PREFABS KEY:",kk); print("RU:",repr(vv[:300]))
enpf=load(enbase/"ui"/"prefabs.json")
for blk in enpf:
    for kk,vv in blk.get("dict",{}).items():
        if kk.startswith("GUI_CANVASSCREEN_TXTBODY_B_RANDOMISED_NAMES_FACES_B_SIZ"):
            print("EN:",repr(vv[:300]))

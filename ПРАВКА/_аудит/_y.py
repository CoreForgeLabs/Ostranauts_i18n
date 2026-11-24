
import pathlib, json, re, collections
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
rubase=root/"langs"/"ru"; enbase=root/"langs"/"en"
def load(p): return json.loads(p.read_bytes().decode("utf-8-sig"))
s=load(rubase/"strings.json"); e=load(enbase/"strings.json")
tok=re.compile(r"\{[^{}]*\}")
bad=[]
for k,v in s.items():
    if isinstance(v,str) and tok.search(v):
        ev=e.get(k)
        a=collections.Counter(tok.findall(ev)) if isinstance(ev,str) else None
        b=collections.Counter(tok.findall(v))
        if a!=b: bad.append((k,ev,v))
print("numeric token mismatches:",len(bad))
for k,ev,v in bad[:10]: print(k,"|EN:",repr(ev)[:120],"|RU:",repr(v)[:120])
print()
# prefab full diff
pf=load(rubase/"ui"/"prefabs.json"); epf=load(enbase/"ui"/"prefabs.json")
def get(d,k):
    for blk in d:
        if k in blk.get("dict",{}): return blk["dict"][k]
k="GUI_CANVASSCREEN_TXTBODY_B_RANDOMISED_NAMES_FACES_B_SIZ"
ru=get(pf,k); en=get(epf,k)
print("RU len",len(ru),"EN len",len(en))
print("RU tail:",repr(ru[-400:]))
print("EN tail:",repr(en[-400:]))

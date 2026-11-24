
import pathlib, json, re, collections
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
rubase = root/"langs"/"ru"
files=[str(p.relative_to(rubase)) for p in rubase.rglob("*.json")]
def load(p): return json.loads(p.read_bytes().decode("utf-8-sig"))
def flatten(o,p=""):
    out=[]
    if isinstance(o,dict):
        for k,v in o.items(): out+=flatten(v,p+"/"+str(k))
    elif isinstance(o,list):
        for i,v in enumerate(o): out+=flatten(v,p+f"[{i}]")
    else: out.append((p,o))
    return out
cjk=re.compile(r"[\u3400-\u9fff\u3000-\u303f\uff00-\uffef]")
hits=[]
for rel in files:
    try: d=dict(flatten(load(rubase/rel)))
    except Exception: continue
    for k,v in d.items():
        if isinstance(v,str) and cjk.search(v): hits.append((rel,k,v[:120]))
print("CJK hits:",len(hits), collections.Counter(h[0] for h in hits).most_common())
for h in hits[:25]: print(h[0],"|",h[1],"|",h[2].replace("\n","\\n"))

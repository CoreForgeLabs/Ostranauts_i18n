
import pathlib, json, re
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
en=json.loads((root/"langs"/"en"/"data"/"transit"/"transit.json").read_bytes().decode("utf-8-sig"))
ru=json.loads((root/"langs"/"ru"/"data"/"transit"/"transit.json").read_bytes().decode("utf-8-sig"))
def idx(d):
    m={}
    for st in d:
        m[st.get("strName")]=[c.get("strLabelNameOptional") for c in (st.get("aConnections") or []) if isinstance(c,dict)]
    return m
e=idx(en); r=idx(ru)
print("en stations",len(e),"ru stations",len(r))
print("en-only stations:",sorted(set(e)-set(r)))
print("ru-only stations:",sorted(set(r)-set(e)))
cyr=re.compile(r"[А-Яа-яЁё]")
miss=[]; same=[]
for k in set(e)&set(r):
    el=[x for x in e[k] if x]; rl=[x for x in r[k] if x]
    if len(el)!=len(rl): miss.append((k,len(el),len(rl)))
    for a,b in zip(el,rl):
        if a==b: same.append((k,a))
print("label count mismatch:",miss)
print("labels identical to en:",len(same), same[:10])
print("en labels total:",sum(len(v) for v in e.values()),"ru:",sum(len(v) for v in r.values()))

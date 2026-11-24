
import pathlib, json, re, collections
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
p = root/"langs"/"ru"/"data"/"transit"/"transit.json"
d=json.loads(p.read_bytes().decode("utf-8-sig"))
print("type",type(d).__name__,"len",len(d))
names=[]; labels=[]
for st in d:
    if isinstance(st,dict):
        names.append(st.get("strName"))
        for c in st.get("aConnections") or []:
            if isinstance(c,dict) and "strLabelNameOptional" in c: labels.append(c["strLabelNameOptional"])
print("stations",len(names),"labels",len(labels))
cyr=re.compile(r"[А-Яа-яЁё]")
print("names empty:",sum(1 for n in names if not (n or "").strip()))
print("names latin-only:",[n for n in names if n and not cyr.search(n)][:40])
print("labels empty:",sum(1 for l in labels if not (l or "").strip()))
print("labels latin-only:",sorted({l for l in labels if l and not cyr.search(l)})[:40])
print("labels sample:",sorted({l for l in labels if l})[:20])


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
cyr=re.compile(r"[А-Яа-яЁё]")
strip=re.compile(r"\[[^\]]*\]|<[^<>]*>|\{[^{}]*\}")
full=[]; mixed=[]
for rel in files:
    try: d=dict(flatten(load(rubase/rel)))
    except Exception: continue
    for k,v in d.items():
        if not isinstance(v,str) or not v.strip(): continue
        s=strip.sub(" ",v)
        words=re.findall(r"[A-Za-z][A-Za-z'\-]{1,}",s)
        if not words: continue
        if not cyr.search(v):
            full.append({"file":rel,"key":k,"text":v[:200]})
        else:
            low=[w for w in words if w[0].islower() and len(w)>=3]
            if low: mixed.append({"file":rel,"key":k,"words":sorted(set(low)),"text":v[:220]})
pathlib.Path(r"F:/DEV2/ostra_i18n/ПРАВКА/_аудит/_lat.json").write_text(json.dumps({"full":full,"mixed":mixed},ensure_ascii=False,indent=1),encoding="utf-8")
print("FULLY LATIN (no cyrillic):",len(full), collections.Counter(x["file"] for x in full).most_common())
print("MIXED with lowercase english:",len(mixed), collections.Counter(x["file"] for x in mixed).most_common())
print("mixed words:",collections.Counter(w for x in mixed for w in x["words"]).most_common(40))
print()
print("=== FULLY LATIN samples ===")
for x in full[:40]: print(x["file"],"|",x["key"],"|",x["text"].replace("\n","\\n")[:120])

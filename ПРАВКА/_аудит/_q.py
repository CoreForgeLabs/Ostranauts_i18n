
import pathlib, json, re
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
ru=json.loads((root/"langs"/"ru"/"strings.json").read_bytes().decode("utf-8-sig"))
en=json.loads((root/"langs"/"en"/"strings.json").read_bytes().decode("utf-8-sig"))
q=re.compile(r'^".*"$')
rq={k for k in ru if q.match(k)}; eq={k for k in en if q.match(k)}
print("ru quoted keys",len(rq),"en quoted keys",len(eq),"ru-only quoted",len(rq-eq))
print("sample ru-only quoted:",sorted(rq-eq)[:10])
print("sample ru-only non-quoted:",sorted(set(ru)-set(en)-rq)[:20])
# are ru-only non-quoted keys present in game data?
g=pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/Ostranauts_Data/StreamingAssets/data")
cand=sorted(set(ru)-set(en)-rq)
print("non-quoted ru-only count:",len(cand))
found=0
for k in cand[:40]:
    hit=False
    for p in g.rglob("*.json"):
        try: t=p.read_bytes().decode("utf-8-sig")
        except Exception: continue
        if '"'+k+'"' in t: hit=True; break
    if hit: found+=1
print("of first 40, present in game data:",found)

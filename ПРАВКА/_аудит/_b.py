
import pathlib, json, re, collections
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
game = pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/BepInEx/plugins/OstraI18n/langs/ru")
enbase = root/"langs"/"en"; rubase = root/"langs"/"ru"

def load(p):
    raw=p.read_bytes()
    txt=raw.decode("utf-8-sig")
    return json.loads(txt)

def flatten(obj, prefix=""):
    out=[]
    if isinstance(obj, dict):
        for k,v in obj.items(): out += flatten(v, prefix+"/"+str(k))
    elif isinstance(obj, list):
        for i,v in enumerate(obj): out += flatten(v, prefix+f"[{i}]")
    else: out.append((prefix,obj))
    return out

def leaves(p):
    try: return dict(flatten(load(p)))
    except Exception: return None

en_files={str(p.relative_to(enbase)) for p in enbase.rglob("*.json")}
ru_files={str(p.relative_to(rubase)) for p in rubase.rglob("*.json")}
game_files={str(p.relative_to(game)) for p in game.rglob("*.json")}
print("en json",len(en_files),"ru json",len(ru_files),"game json",len(game_files))
missing=sorted(en_files-ru_files)
extra=sorted(ru_files-en_files)
print("MISSING in ru:",len(missing))
print("EXTRA in ru:",len(extra))
# per-file coverage for common files
rows=[]
for rel in sorted(en_files & ru_files):
    e=leaves(enbase/rel); r=leaves(rubase/rel)
    if e is None or r is None: rows.append((rel,None,None,None)); continue
    ek=set(e); rk=set(r)
    rows.append((rel,len(ek),len(rk),len(ek-rk)))
rows.sort(key=lambda x:-(x[3] or 0))
print("--- worst coverage (file, en_keys, ru_keys, missing) ---")
for x in rows[:25]: print(x)
tot_en=sum(x[1] or 0 for x in rows); tot_miss=sum(x[3] or 0 for x in rows)
print("TOTAL common en keys",tot_en,"missing",tot_miss)
pathlib.Path(r"F:/DEV2/ostra_i18n/ПРАВКА/_аудит/_cov.json").write_text(json.dumps({"missing":missing,"extra":extra,"rows":rows},ensure_ascii=False),encoding="utf-8")


import pathlib, json, re, collections
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
game = pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/BepInEx/plugins/OstraI18n/langs/ru")
enbase = root/"langs"/"en"; rubase = root/"langs"/"ru"
CATS = ["interactions","careers","conditions","pda_apps","installables","cooverlays","condowners","ledgerdefs","pledges","slots","headlines","plots","market_CoCollections","ads","rooms","jobitems","racing_tracks","context","racing_leagues","info","market_Production","tips","attackmodes_coAttacks","attackmodes_shipAttacks","ships","homeworlds"]

def load(p):
    return json.loads(p.read_bytes().decode("utf-8-sig"))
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
    except Exception as e: return {"__ERR__":str(e)}

res={"cov":[], "ph":[], "latin":[], "empty_vs_en":[]}
for cat in CATS:
    rel=f"data/{cat}.json"
    ep=enbase/rel; rp=rubase/rel
    e=leaves(ep) if ep.exists() else {}
    r=leaves(rp) if rp.exists() else {}
    ek=set(e); rk=set(r)
    res["cov"].append({"cat":cat,"en":len(ek),"ru":len(rk),"missing":len(ek-rk),"extra":len(rk-ek),
                       "pct": round(100*len(ek&rk)/len(ek),2) if ek else None,
                       "en_exists":ep.exists(),"ru_exists":rp.exists()})
    # placeholders
    tok=re.compile(r"\{[^{}]*\}|<[^<>]*>|%[sd]")
    for k in sorted(ek & rk):
        ev,rv=e[k],r[k]
        if not isinstance(ev,str) or not isinstance(rv,str): continue
        a=collections.Counter(tok.findall(ev)); b=collections.Counter(tok.findall(rv))
        if a!=b:
            res["ph"].append({"file":rel,"key":k,"en":ev[:160],"ru":rv[:160],
                              "only_en":sorted((a-b).elements()),"only_ru":sorted((b-a).elements())})
    # empty in ru but non-empty in en
    for k in sorted(ek & rk):
        ev,rv=e[k],r[k]
        if isinstance(ev,str) and ev.strip() and isinstance(rv,str) and not rv.strip():
            res["empty_vs_en"].append({"file":rel,"key":k,"en":ev[:100]})
    # latin leftovers
    cyr=re.compile(r"[А-Яа-яЁё]"); lat=re.compile(r"[A-Za-z]{2,}")
    for k,v in r.items():
        if not isinstance(v,str) or not cyr.search(v): continue
        m=lat.findall(v)
        if m: res["latin"].append({"file":rel,"key":k,"words":sorted(set(m)),"text":v[:200]})

# strings.json + ui
for rel in ["strings.json"]+[f"ui/{p.name}" for p in (rubase/"ui").glob("*.json")]:
    ep=enbase/rel; rp=rubase/rel
    e=leaves(ep) if ep.exists() else {}; r=leaves(rp) if rp.exists() else {}
    ek=set(e); rk=set(r)
    res["cov"].append({"cat":rel,"en":len(ek),"ru":len(rk),"missing":len(ek-rk),"extra":len(rk-ek),
                       "pct": round(100*len(ek&rk)/len(ek),2) if ek else None,"en_exists":ep.exists(),"ru_exists":rp.exists()})
    tok=re.compile(r"\{[^{}]*\}|<[^<>]*>|%[sd]")
    for k in sorted(ek & rk):
        ev,rv=e[k],r[k]
        if not isinstance(ev,str) or not isinstance(rv,str): continue
        a=collections.Counter(tok.findall(ev)); b=collections.Counter(tok.findall(rv))
        if a!=b: res["ph"].append({"file":rel,"key":k,"en":ev[:160],"ru":rv[:160],"only_en":sorted((a-b).elements()),"only_ru":sorted((b-a).elements())})
    for k in sorted(ek & rk):
        ev,rv=e[k],r[k]
        if isinstance(ev,str) and ev.strip() and isinstance(rv,str) and not rv.strip():
            res["empty_vs_en"].append({"file":rel,"key":k,"en":ev[:100]})
    cyr=re.compile(r"[А-Яа-яЁё]"); lat=re.compile(r"[A-Za-z]{2,}")
    for k,v in r.items():
        if not isinstance(v,str) or not cyr.search(v): continue
        m=lat.findall(v)
        if m: res["latin"].append({"file":rel,"key":k,"words":sorted(set(m)),"text":v[:200]})

pathlib.Path(r"F:/DEV2/ostra_i18n/ПРАВКА/_аудит/_main.json").write_text(json.dumps(res,ensure_ascii=False,indent=1),encoding="utf-8")
print("cov rows",len(res["cov"]),"ph",len(res["ph"]),"latin",len(res["latin"]),"empty_vs_en",len(res["empty_vs_en"]))
for c in res["cov"]: print(c)

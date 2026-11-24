
import pathlib, json, re, collections
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
enbase = root/"langs"/"en"; rubase = root/"langs"/"ru"
CATS = ["interactions","careers","conditions","pda_apps","installables","cooverlays","condowners","ledgerdefs","pledges","slots","headlines","plots","market_CoCollections","ads","rooms","jobitems","racing_tracks","context","racing_leagues","info","market_Production","tips","attackmodes_coAttacks","ships","homeworlds"]
def load(p): return json.loads(p.read_bytes().decode("utf-8-sig"))
def flatten(o,p=""):
    out=[]
    if isinstance(o,dict):
        for k,v in o.items(): out+=flatten(v,p+"/"+str(k))
    elif isinstance(o,list):
        for i,v in enumerate(o): out+=flatten(v,p+f"[{i}]")
    else: out.append((p,o))
    return out
def leaves(p):
    try: return dict(flatten(load(p)))
    except Exception: return {}

files=[f"data/{c}.json" for c in CATS]+["strings.json"]+[f"ui/{p.name}" for p in (rubase/"ui").glob("*.json")]
tok=re.compile(r"\{[^{}]*\}|<[^<>]*>|%[sd]")
real_ph=[]; tag_bal=[]; latin=[]
cyr=re.compile(r"[А-Яа-яЁё]")
for rel in files:
    e=leaves(enbase/rel); r=leaves(rubase/rel)
    for k in sorted(set(e)&set(r)):
        ev,rv=e[k],r[k]
        if not isinstance(ev,str) or not isinstance(rv,str): continue
        a=collections.Counter(tok.findall(ev)); b=collections.Counter(tok.findall(rv))
        if a!=b:
            stub = ev.strip()==k.lstrip("/")
            real_ph.append({"file":rel,"key":k,"stub":stub,"en":ev[:200],"ru":rv[:200],
                            "only_en":sorted((a-b).elements()),"only_ru":sorted((b-a).elements())})
        # tag balance in ru
        for t in ("i","b","u"):
            o=len(re.findall(rf"<{t}>",rv)); c=len(re.findall(rf"</{t}>",rv))
            if o!=c: tag_bal.append({"file":rel,"key":k,"tag":t,"open":o,"close":c,"ru":rv[:160]})
    # latin after stripping [..] tokens
    for k,v in r.items():
        if not isinstance(v,str) or not cyr.search(v): continue
        s=re.sub(r"\[[^\]]*\]","",v)
        m=re.findall(r"[A-Za-z]{2,}",s)
        if m: latin.append({"file":rel,"key":k,"words":sorted(set(m)),"text":v[:220]})
pathlib.Path(r"F:/DEV2/ostra_i18n/ПРАВКА/_аудит/_ph.json").write_text(json.dumps({"ph":real_ph,"tags":tag_bal,"latin":latin},ensure_ascii=False,indent=1),encoding="utf-8")
print("ph total",len(real_ph),"non-stub",sum(1 for x in real_ph if not x["stub"]),"tag_unbal",len(tag_bal),"latin",len(latin))
print("latin by file",collections.Counter(x["file"] for x in latin).most_common())
print("latin words",collections.Counter(w for x in latin for w in x["words"]).most_common(50))
print()
print("=== NON-STUB PH ===")
for x in real_ph:
    if x["stub"]: continue
    print(x["file"],"|",x["key"],"| en_only",x["only_en"],"| ru_only",x["only_ru"])
print()
print("=== TAG UNBALANCED ===")
for x in tag_bal[:30]: print(x["file"],"|",x["key"],"|",x["tag"],x["open"],x["close"])

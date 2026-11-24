
import pathlib, json, re, collections, sys
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
game = pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/BepInEx/plugins/OstraI18n/langs/ru")
enbase = root/"langs"/"en"
rubase = root/"langs"/"ru"

def walk(base):
    return sorted(p for p in base.rglob("*") if p.is_file())

def flatten(obj, prefix=""):
    out=[]
    if isinstance(obj, dict):
        for k,v in obj.items():
            out += flatten(v, prefix+"/"+str(k))
    elif isinstance(obj, list):
        for i,v in enumerate(obj):
            out += flatten(v, prefix+f"[{i}]")
    else:
        out.append((prefix, obj))
    return out

def dup_hook(pairs):
    seen=collections.Counter(k for k,_ in pairs)
    dups=[k for k,c in seen.items() if c>1]
    d=dict(pairs)
    if dups: d["__DUPS__"]=dups
    return d

report={"files":[], "parse_errors":[], "bom":[], "decode":[], "dups":[], "empty":[], "nonstr":[]}
for label, base in [("repo", rubase), ("game", game)]:
    for p in walk(base):
        rel=str(p.relative_to(base))
        if p.suffix.lower()!=".json":
            report["files"].append({"label":label,"rel":rel,"size":p.stat().st_size,"json":False}); continue
        raw=p.read_bytes()
        info={"label":label,"rel":rel,"size":len(raw),"json":True}
        if raw.startswith(b"\xef\xbb\xbf"): report["bom"].append(f"{label}:{rel} (UTF-8 BOM)")
        elif raw.startswith(b"\xff\xfe") or raw.startswith(b"\xfe\xff"): report["bom"].append(f"{label}:{rel} (UTF-16 BOM)")
        try:
            txt=raw.decode("utf-8")
        except UnicodeDecodeError as e:
            report["decode"].append(f"{label}:{rel} :: {e}")
            txt=raw.decode("utf-8", errors="replace")
        if "\ufffd" in txt: report["decode"].append(f"{label}:{rel} :: replacement chars present")
        try:
            obj=json.loads(txt, object_pairs_hook=dup_hook)
        except Exception as e:
            report["parse_errors"].append(f"{label}:{rel} :: {type(e).__name__}: {e}")
            continue
        leaves=flatten(obj)
        info["leaves"]=len(leaves)
        for k,v in leaves:
            if isinstance(v,dict) and "__DUPS__" in v:
                report["dups"].append(f"{label}:{rel} :: {k} :: {v['__DUPS__']}")
            if isinstance(v,str):
                if v.strip()=="": report["empty"].append(f"{label}:{rel} :: {k}")
            elif v is not None:
                report["nonstr"].append(f"{label}:{rel} :: {k} :: {type(v).__name__}")
        report["files"].append(info)
pathlib.Path(r"F:/DEV2/ostra_i18n/ПРАВКА/_аудит/_stageA.json").write_text(json.dumps(report,ensure_ascii=False,indent=1),encoding="utf-8")
print("files",len(report["files"]),"parse_errors",len(report["parse_errors"]),"bom",len(report["bom"]),"decode",len(report["decode"]),"dups",len(report["dups"]),"empty",len(report["empty"]),"nonstr",len(report["nonstr"]))
print("PARSE:", report["parse_errors"][:20])
print("BOM:", report["bom"][:20])
print("DECODE:", report["decode"][:20])
print("DUPS:", report["dups"][:20])
print("EMPTY:", report["empty"][:20])

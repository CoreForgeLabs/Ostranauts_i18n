
import pathlib, json, re, collections
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
rubase = root/"langs"/"ru"
d=json.loads(pathlib.Path(r"F:/DEV2/ostra_i18n/ПРАВКА/_аудит/_lat2.json").read_text(encoding="utf-8"))
c=collections.Counter(x["text"].strip() for x in d["full"])
print("top exact fully-latin values:", c.most_common(15))
print("XXX count:", sum(1 for x in d["full"] if x["text"].strip()=="XXX"))
print("ships fully-latin sample:", [x["text"] for x in d["full"] if x["file"]=="data/ships.json"][:15])
print("conditions fully-latin sample:", [(x["key"],x["text"][:60]) for x in d["full"] if x["file"]=="data/conditions.json"][:10])
print("prefabs fully-latin:", [(x["key"],x["text"][:60]) for x in d["full"] if x["file"]=="ui/prefabs.json"][:10])
print("strings fully-latin:", [(x["key"],x["text"][:60]) for x in d["full"] if x["file"]=="strings.json"])

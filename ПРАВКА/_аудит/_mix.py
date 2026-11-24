
import pathlib, json
d=json.loads(pathlib.Path(r"F:/DEV2/ostra_i18n/ПРАВКА/_аудит/_lat2.json").read_text(encoding="utf-8"))
for i,x in enumerate(d["mixed"],1):
    print(i,"|",x["file"],"|",x["key"],"|",",".join(x["words"]),"|",x["text"].replace("\n","\\n")[:150])


import pathlib, json, collections
d=json.loads(pathlib.Path(r"F:/DEV2/ostra_i18n/ПРАВКА/_аудит/_main.json").read_text(encoding="utf-8"))
print("=== PH by file ===", collections.Counter(x["file"] for x in d["ph"]).most_common())
for x in d["ph"][:25]:
    print(x["file"],"|",x["key"],"| only_en",x["only_en"],"| only_ru",x["only_ru"])
    print("   EN:",x["en"].replace("\n","\\n")[:150])
    print("   RU:",x["ru"].replace("\n","\\n")[:150])
print()
print("=== EMPTY vs en ===")
for x in d["empty_vs_en"]: print(x)
print()
print("=== LATIN by file ===", collections.Counter(x["file"] for x in d["latin"]).most_common(15))
print("=== top latin words ===", collections.Counter(w for x in d["latin"] for w in x["words"]).most_common(40))

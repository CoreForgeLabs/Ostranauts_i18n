
import pathlib, json, collections
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
d=json.loads(pathlib.Path(r"F:/DEV2/ostra_i18n/ПРАВКА/_аудит/_cov.json").read_text(encoding="utf-8"))
c=collections.Counter(m.split('\\')[0] for m in d["missing"])
print("missing by top dir:", c.most_common())
c2=collections.Counter('\\'.join(m.split('\\')[:2]) for m in d["missing"])
print("missing by 2-level:", c2.most_common(40))
print()
print("sample missing:", d["missing"][:40])
print()
print("EXTRA:", d["extra"])


import pathlib
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
for rel in ["langs/ru/pack.json","langs/ru/meta.json","langs/en/pack.json","langs/en/meta.json"]:
    p=root/rel
    print("===",rel,p.exists())
    if p.exists(): print(p.read_text(encoding="utf-8-sig")[:2500])

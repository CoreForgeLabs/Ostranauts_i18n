
import pathlib, json
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
en=root/"langs"/"en"; ru=root/"langs"/"ru"
for rel in ["data/ships.json","data/ships/Mesa.json","data/conditions.json","data/conditions/conditions.json","data/ads/ads.json","data/ads.json"]:
    p=en/rel
    print("=== EN", rel, p.exists())
    if p.exists(): print(p.read_text(encoding="utf-8-sig")[:400])
    q=ru/rel
    print("--- RU", rel, q.exists())
    if q.exists(): print(q.read_text(encoding="utf-8-sig")[:400])

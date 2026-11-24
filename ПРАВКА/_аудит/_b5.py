
import pathlib, json
p=pathlib.Path(r"F:/DEV2/ostra_i18n/langs/ru/pack.json")
d=json.loads(p.read_text(encoding="utf-8-sig"))
print("top keys:", list(d.keys()))
print("has overlay:", "overlay" in d)
if "overlay" in d:
    print(json.dumps(d["overlay"],ensure_ascii=False)[:1500])

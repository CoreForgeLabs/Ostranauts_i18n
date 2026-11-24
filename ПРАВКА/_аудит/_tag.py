
import pathlib, json
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
d=json.loads((root/"langs"/"ru"/"data"/"info.json").read_bytes().decode("utf-8-sig"))
e=json.loads((root/"langs"/"en"/"data"/"info.json").read_bytes().decode("utf-8-sig"))
print("RU:",repr(d["TutorialRoomAtmosphere7"]["strArticleBody"])[:600])
print()
print("EN:",repr(e["TutorialRoomAtmosphere7"]["strArticleBody"])[:600])
print()
print("RU keys extra sample:",[k for k in d if k not in e][:10])

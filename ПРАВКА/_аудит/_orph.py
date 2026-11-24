
import pathlib, json
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
g=pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/Ostranauts_Data/StreamingAssets/data/strings/strings.json")
av=json.loads(g.read_bytes().decode("utf-8-sig"))[0]["aValues"]
game={av[i] for i in range(0,len(av)-1,2)}
ru=json.loads((root/"langs"/"ru"/"strings.json").read_bytes().decode("utf-8-sig"))
en=json.loads((root/"langs"/"en"/"strings.json").read_bytes().decode("utf-8-sig"))
print("game keys",len(game),"ru keys",len(ru),"en keys",len(en))
print("ru keys NOT in game:",len(set(ru)-game))
print("en keys NOT in game:",len(set(en)-game))
print("ru-only vs en (orphans):",len(set(ru)-set(en)))
print("sample ru orphans:",sorted(set(ru)-set(en))[:15])
print("sample ru-not-in-game:",sorted(set(ru)-game)[:15])
print("game keys missing in ru:",len(game-set(ru)))
print("sample game-missing-in-ru:",sorted(game-set(ru))[:15])

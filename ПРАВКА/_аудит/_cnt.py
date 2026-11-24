
import pathlib
g=pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/BepInEx/plugins/OstraI18n/langs/ru")
r=pathlib.Path(r"F:/DEV2/ostra_i18n/langs/ru")
print("game image files", sum(1 for p in (g/"images").rglob("*") if p.is_file()))
print("repo image files", sum(1 for p in (r/"images").rglob("*") if p.is_file()))
print("game total files", sum(1 for p in g.rglob("*") if p.is_file()))
print("repo total files", sum(1 for p in r.rglob("*") if p.is_file()))

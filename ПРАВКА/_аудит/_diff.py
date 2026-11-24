
import pathlib, hashlib
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
game = pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/BepInEx/plugins/OstraI18n/langs/ru")
rubase = root/"langs"/"ru"
def h(p): return hashlib.sha256(p.read_bytes()).hexdigest()
diff=[]; same=0
for p in game.rglob("*"):
    if not p.is_file(): continue
    rel=p.relative_to(game); q=rubase/rel
    if not q.exists(): diff.append(("GAME_ONLY",str(rel))); continue
    if h(p)!=h(q): diff.append(("DIFF",str(rel)))
    else: same+=1
print("identical",same,"differing",len(diff))
for d in diff[:40]: print(d)

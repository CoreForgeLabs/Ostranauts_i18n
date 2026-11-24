
import sys, importlib
print(sys.version)
for m in ["fontTools","json5"]:
    try:
        importlib.import_module(m); print(m,"OK")
    except Exception as e: print(m,"MISSING",e)
import pathlib
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
en = root/"langs"/"en"
print("en dirs:", sorted({str(p.relative_to(en)).split('\\')[0] for p in en.rglob('*') if p.is_file()}))
print("en json count:", sum(1 for p in en.rglob('*.json')))
print("en non-json:", [str(p.relative_to(en)) for p in en.rglob('*') if p.is_file() and p.suffix!='.json'][:20])

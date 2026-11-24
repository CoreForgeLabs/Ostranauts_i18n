
import pathlib, json, re
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
s=json.loads((root/"langs"/"ru"/"strings.json").read_bytes().decode("utf-8-sig"))
beats=["ForwardThrust","RightThrust","LeftThrust","RearThrust","CalibrateCW","CalibrateCCW","MatchSpeed","StopSpin","SwitchToComms","DerelictComms","SelectMTT","SelectCompartment","NavUseShow","RestoreNavStation","DmgVizOff","DmgVizShow","VisualisePower","HallwayConduit2","HallwayConduit4","HallwayConduit8","HighlightObjects","MouseoverObjective","OpenInventory","PickUpPermit","ToggleLightSwitch","UnpauseWorld"]
tok=re.compile(r"\{\d+\}")
for b in beats:
    k="TUT_DESC_"+b
    v=s.get(k)
    if v is None: print("MISSING KEY",k); continue
    if not tok.search(v): print("NO TOKEN",k,"=>",repr(v)[:110])

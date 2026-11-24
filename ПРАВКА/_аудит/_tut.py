
import pathlib, json, re
root = pathlib.Path(r"F:/DEV2/ostra_i18n")
s=json.loads((root/"langs"/"ru"/"strings.json").read_bytes().decode("utf-8-sig"))
map_actions = {
 "ForwardThrust":1,"RightThrust":1,"LeftThrust":1,"RearThrust":1,"CalibrateCW":1,"CalibrateCCW":1,
 "MatchSpeed":1,"StopSpin":1,"SwitchToComms":1,"DerelictComms":1,"SelectMTT":1,"SelectCompartment":1,
 "NavUseShow":1,"RestoreNavStation":1,"DmgVizOff":1,"DmgVizShow":1,"VisualisePower":1,"HallwayConduit2":1,
 "HallwayConduit4":1,"HallwayConduit8":1,"HighlightObjects":1,"MouseoverObjective":1,"OpenInventory":2,
 "PickUpPermit":1,"ToggleLightSwitch":1,"UnpauseWorld":1}
tok=re.compile(r"\{(\d+)\}")
bad=[]; ok=0
for k,v in s.items():
    if not k.startswith("TUT_DESC_") or not isinstance(v,str): continue
    beat=k[len("TUT_DESC_"):]
    n=len(set(tok.findall(v)))
    exp=map_actions.get(beat)
    if exp is None:
        if n: bad.append((k,"beat not in glyph map but has tokens",v[:100]))
    elif n!=exp: bad.append((k,f"expected {exp} tokens, got {n}",v[:100]))
    else: ok+=1
print("TUT_DESC_ keys total:",sum(1 for k in s if k.startswith("TUT_DESC_")))
print("ok:",ok,"bad:",len(bad))
for b in bad: print(b)

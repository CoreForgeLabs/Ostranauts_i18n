
import pathlib, json
p=pathlib.Path(r"C:/Game/steamapps/steamapps/common/Ostranauts/Ostranauts_Data/StreamingAssets/data/strings/strings.json")
d=json.loads(p.read_bytes().decode("utf-8-sig"))
av=d[0]["aValues"]
m={av[i]:av[i+1] for i in range(0,len(av)-1,2)}
print("pairs",len(m))
for k in ["TUT_DESC_CalibrateCCW","TUT_DESC_CalibrateCW","TUT_DESC_HighlightObjects","GUI_CAREER_EVENTS","GUI_MFD_RETURN_TO","GUI_JOBS_MAIN_SHIP_PREFIX","GUI_CAREER_SPECIAL_EVENTS_TITLE","GUI_CAREER_RESUME_SKILLS"]:
    print(k,"=>",repr(m.get(k))[:220])

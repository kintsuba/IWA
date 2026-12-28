"""Picker pad profiles, direct enter, shortcuts and focus/label rendering."""
import argparse,json,os,pathlib,subprocess,time,uuid
from GamepadPickerAlignment import check
parser=argparse.ArgumentParser()
parser.add_argument("app",type=pathlib.Path)
parser.add_argument("--narrow",action="store_true")
parser.add_argument("--wide",action="store_true")
parser.add_argument("--playtest-names",action="store_true")
args=parser.parse_args()
root=pathlib.Path(__file__).resolve().parents[1]
run=root/"out"/("gamepad-picker-"+uuid.uuid4().hex[:8])
inns=run/"Inns";inns.mkdir(parents=True)
scenario=run/"Scenario";scenario.mkdir()
names = ("ゲームパッド検証の宿1", "ゲームパッド検証の宿2") if args.playtest_names else ("冒険者の宿", "騎士団の宿")
for i,name in enumerate(names):
    (inns/f"test{i}.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name=name,party=dict(money=0,backpack=[],members=[dict(name="検証者",coupons={},level=1)]),adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1),ensure_ascii=False),encoding="utf8")
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,OpenLastInn=False,ShareDiscordActivity=False,InnAutoSave=True,HasFolderSettings=True,DarkMode=args.narrow)),encoding="utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({r:{"scale":1.5} for r in ("heading","body","button","input","listItem","status") } if args.narrow else {}),encoding="utf8")
script=run/"pad.txt";script.touch()
p=subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",env=dict(os.environ,IWA_PAD_TEST_INPUT=str(script)),cwd=root)
def req(command,**kw):
    p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush();r=json.loads(p.stdout.readline());assert r.get("ok"),(command,kw,r);return r.get("result")
def state():return req("state",bounds=True,text=True)
def focus():return [c["name"] for c in state()["controls"] if c.get("hasFocus")]
def pad(action,delay=.55):
    for i in range(30):
        try:
            with script.open("a",encoding="utf8") as f:f.write(action+"\n")
            break
        except PermissionError:
            if i==29:raise
            time.sleep(.03)
    time.sleep(delay);print(action,state()["title"],focus(),flush=True)
def wait(name,kind="Button",until="enabled"):req("wait",name=name,type=kind,until=until)
def shot(label):
    req("screenshot",path=str(run/(label+".png")))
    (run/(label+".json")).write_text(json.dumps(state(),ensure_ascii=False),encoding="utf8")
try:
    assert json.loads(p.stdout.readline())["ready"];print("artifacts",run,flush=True)
    req("resize",width=500 if args.narrow else 1600 if args.wide else 955,height=600 if args.narrow else 900 if args.wide else 730);time.sleep(.5)
    pad("Accept")
    if "スタート" in focus():pad("Accept")
    wait("入る");time.sleep(.5)
    pad("Down")
    assert any(n in names for n in focus()),focus()
    first=focus()[0]
    shot("xbox");pad("profile:sony");shot("sony");pad("profile:nintendo");shot("nintendo");pad("profile:mouse",1.0);shot("mouse");pad("profile:xbox")
    for profile in ("xbox", "sony", "nintendo", "mouse"):
        check(run, profile, args.narrow)
    # A on the inn list directly enters the selected inn, no extra focus hop.
    pad("Accept",1.0);wait("貼紙を見る");assert state()["title"].endswith(first)
    req("activate",name="宿を出る",type="Button");wait("入る");time.sleep(.7)
    pad("ToggleCamp");wait("作成",until="visible");time.sleep(.6);shot("new-shortcut")
    pad("Back",.8);wait("入る")
    pad("Log");wait("複製",kind="MenuItem");shot("manage-shortcut")
    pad("Down");shot("manage-focus");pad("Back");wait("複製",kind="MenuItem",until="absent")
    pad("Inspect");wait("キャンセル");shot("import-shortcut");pad("Back");wait("キャンセル",until="absent")
    pad("Menu");wait("保存");shot("settings-shortcut");pad("Back");wait("保存",until="absent")
    print("PASS picker",args.narrow,flush=True)
finally:
    print(req("force-quit"),flush=True);p.wait()

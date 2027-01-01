"""Issue #133 UIA: variable reference navigation and verified editor arguments."""
import argparse,json,os,subprocess,time,uuid
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser();p.add_argument("app",type=Path);p.add_argument("--narrow",action="store_true");args=p.parse_args()
run=ROOT/"out"/("trace-decisions-"+uuid.uuid4().hex[:8])
inns=run/"Inns";inns.mkdir(parents=True)
scenarios=run/"Scenario";work=scenarios/"Trace & test";(work/"Area").mkdir(parents=True)
summary=work/"Summary.xml";summary.write_text('<Summary dataVersion="4"><Property><Name>Trace decisions</Name><Author>Test</Author><StartAreaId>1</StartAreaId></Property><Flags><Flag default="False"><Name>TrapCleared</Name><True>Yes</True><False>No</False></Flag></Flags></Summary>',encoding="utf8")
(work/"Area"/"01.xml").write_text('<Area><Property><Id>1</Id><Name>Test</Name></Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine><Start/><Talk type="Message"><Text>First</Text></Talk><Set type="Flag" flag="TrapCleared" value="True"/><Set type="Flag" flag="TrapCleared" value="False"/><Branch type="Flag" flag="TrapCleared"><Contents><Talk type="Message" name="○"><Text>Open</Text></Talk><Talk type="Message" name="×"><Text>Trap</Text></Talk></Contents></Branch></ContentsLine></Contents></Event></Events></Area>',encoding="utf8")
editor=run/"Editor & tool.exe"; received=run/"editor-args.txt"; src=run/"Recorder.cs"
src.write_text('using System.IO; using System.Reflection; class Recorder {static void Main(string[] args){File.WriteAllLines(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),"editor-args.txt"),args);}}',encoding="utf8")
csc=Path(os.environ["WINDIR"])/"Microsoft.NET"/"Framework64"/"v4.0.30319"/"csc.exe"
subprocess.run([str(csc),"/nologo","/target:winexe","/out:"+str(editor),str(src)],check=True,creationflags=subprocess.CREATE_NO_WINDOW)
(inns/"test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=8,name="Trace test",party=dict(money=100,members=[dict(name="Tester",level=3,coupons={})],backpack=[]),shared_money=0,storage=[])),encoding="utf8")
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow,ScenarioEditorPath=str(editor))),encoding="utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({r:dict(scale=1.5) for r in ("dialog","body","heading","button","choice","listItem","listDetail","tab","status","input")} if args.narrow else {}),encoding="utf8")
print("artifacts",run,flush=True)
proc=subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=ROOT)
def req(command,**kw):
    proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush();r=json.loads(proc.stdout.readline());assert r.get("ok"),(command,kw,r);return r["result"]
def act(name=None,id=None,kind="Button"):
    q=dict(id=id) if id else dict(name=name,type=kind);req("wait",**q);req("activate",**q);time.sleep(.25)
def state():return req("state",text=True,bounds=True)
def shot(name):
    time.sleep(.4);req("screenshot",path=str(run/(name+".png")));v=state();(run/(name+".json")).write_text(json.dumps(v,ensure_ascii=False),encoding="utf8");return v
def scroll(percent):req("scroll",id="TraceDetailScroll",percent=percent)
def bring(id):
    for percent in (55,40,70,25,85,100,0,10,20,30,50,60,80,90):
        scroll(percent);time.sleep(.15)
        if any(c["id"]==id for c in state()["controls"]):
            act(id=id);return
    raise AssertionError(f"{id} is not reachable in the detail pane")
try:
    assert json.loads(proc.stdout.readline())["ready"]
    req("resize",width=650 if args.narrow else 1600,height=600 if args.narrow else 900)
    act("スタート");act("Trace test",kind="ListItem");act("入る")
    act(id="InnOperationMenu");act(id="ToggleDebugMode")
    act("貼紙を見る")
    if args.narrow:act("詳細")
    act("依頼を受ける");act("通常プレイ");req("wait",name="OK",type="Button");act("OK");req("wait",name="OK",type="Button")
    act("冒険のメニュー");act(id="AdventureTrace");req("select-window",title="イベント実行履歴")
    if args.narrow:req("resize",width=500,height=480)
    time.sleep(1.3)
    req("set",id="TraceSearch",value="TrapCleared");time.sleep(.5)
    v=shot("searched")
    if args.narrow: 
        req("set",id="TraceSearch",value="BranchFlag");time.sleep(.4);v=shot("searched-branch")
    row=next(c["name"] for c in v["controls"] if c["type"]=="ListItem" and "フラグ分岐" in c["name"])
    act(row,kind="ListItem")
    if args.narrow:act(id="TraceDetail")
    v=shot("decision")
    assert any("TrapCleared" in c["name"] for c in v["controls"]),v
    # Detail controls can be below the scroll viewport.
    bring("TracePreviousWrite")
    scroll(0);v=shot("previous-write")
    assert any(c["name"].startswith("#13 ") and "TrapCleared" in c["name"] and "true" in c["name"] and "false" in c["name"] for c in v["controls"]),v
    bring("TraceNextReference")
    scroll(0);v=shot("next-reference")
    assert any(c["name"].startswith("#15 ") for c in v["controls"]),v
    bring("TraceOpenEditor")
    for i in range(30):
        if received.exists():break
        time.sleep(.2)
    assert received.exists(),"editor was not launched"
    values=received.read_text(encoding="utf-8-sig").splitlines()
    assert values==[str(work), "area:id:1/event:0/:0/:0/:0/:0/:0"],values
    v=shot("editor-verified")
    before=received.stat().st_mtime_ns
    summary.write_bytes(summary.read_bytes()+b" ")
    bring("TraceOpenEditor");time.sleep(.8)
    assert received.stat().st_mtime_ns==before
    shot("editor-blocked")
    req("select-window",main=True);req("wait",name="OK",type="Button")
    print("PASS: variable navigation, two editor arguments, changed-file rejection, dialogue still waiting",flush=True)
except Exception:
    try:shot("failure")
    except Exception:pass
    raise
finally:
    assert req("force-quit")["exited"];proc.stdin.close();proc.wait(timeout=15)

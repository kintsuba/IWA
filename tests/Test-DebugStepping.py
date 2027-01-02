"""RE #135 through IWA's real isolated adventure entry and debugger window."""
import argparse,json,os,subprocess,time,uuid
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser();p.add_argument("app",type=Path);p.add_argument("--narrow",action="store_true");p.add_argument("--reject-condition-once",action="store_true");p.add_argument("--keys",action="store_true");p.add_argument("--terminal",action="store_true");args=p.parse_args()
run=ROOT/"out"/("step-ui-"+uuid.uuid4().hex[:8]);inns=run/"Inns";inns.mkdir(parents=True);scenarios=run/"Scenario";scenarios.mkdir()
scenario=scenarios/"Step";(scenario/"Area").mkdir(parents=True)
(scenario/"Summary.xml").write_text('<Summary dataVersion="4"><Property><Name>Step</Name><Author>Verifier</Author><StartAreaId>1</StartAreaId></Property><Flags><Flag default="False"><Name>Probe</Name><True>Y</True><False>N</False></Flag></Flags></Summary>',encoding="utf8")
(scenario/"Area"/"1.xml").write_text('<Area><Property><Id>1</Id><Name>Room</Name></Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine><Start/><Talk type="Message"><Text>First</Text></Talk><Set type="Flag" flag="Probe" value="True"/><Set type="Flag" flag="Probe" value="False"/><Talk type="Message"><Text>Second</Text></Talk><End complete="True"/></ContentsLine></Contents></Event></Events></Area>',encoding="utf8")
if args.terminal:
    area=scenario/"Area"/"1.xml";area.write_text(area.read_text(encoding="utf8").replace('<End complete="True"/>','<Set type="Flag" flag="Probe" value="True"/>'),encoding="utf8")
inn=inns/"inn.json";inn.write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=8,name="Step test",party=dict(money=100,members=[dict(name="Alice",level=3,coupons={})],backpack=[]),shared_money=0,storage=[])),encoding="utf8");original=inn.read_bytes()
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow)),encoding="utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({r:dict(scale=1.5) for r in ("dialog","body","heading","button","choice","listItem","listDetail","tab","status","input")} if args.narrow else {}),encoding="utf8")
print("artifacts",run,flush=True)
environment=os.environ.copy()
if args.reject_condition_once:
    proxy=run/"debug-step-proxy.exe"
    subprocess.run(["rustc","--edition=2024",str(ROOT/"tests/debug-step-rejection-proxy.rs"),"-o",str(proxy)],check=True)
    environment["CARDWIRTH_TEST_REAL_ENGINE"]=str(args.app.resolve().with_name("cardwirth-engine.exe"))
    environment["CARDWIRTHRE_ENGINE"]=str(proxy)
proc=subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=ROOT,env=environment)
def req(command,**kw):
    proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush();r=json.loads(proc.stdout.readline());assert r.get("ok"),(command,kw,r);return r["result"]
def act(name=None,id=None,kind="Button"):
    q=dict(id=id) if id else dict(name=name,type=kind);req("wait",**q);req("activate",**q);time.sleep(.25)
def menu_item(menu_id,item_id):
    for attempt in range(3):
        act(id=menu_id)
        try:
            req("wait",id=item_id)
            req("activate",id=item_id)
            time.sleep(.25)
            return
        except AssertionError as error:
            # Only retry if the flyout closed before the item could be activated.
            detail=error.args[0][2].get("error","")
            if attempt==2 or not ("Timed out waiting" in detail or "found 0" in detail):raise
def shot(name):
    time.sleep(.25);req("screenshot",path=str(run/(name+".png")));v=req("state",text=True,bounds=True);(run/(name+".json")).write_text(json.dumps(v,ensure_ascii=False),encoding="utf8");return v
def main():req("select-window",main=True)
def debugger():
    req("select-window",title="シナリオのステップ実行");req("wait",id="DebugStepStatus")
    if args.narrow:req("resize",width=500,height=650)
def stopped(label):
    for _ in range(30):
        v=req("state",text=True,bounds=True)
        if any(c["id"]=="DebugStepStatus" and label in c["name"] for c in v["controls"]):return
        time.sleep(.15)
    raise AssertionError(v)
try:
    assert json.loads(proc.stdout.readline())["ready"]
    req("resize",width=650 if args.narrow else 1600,height=680 if args.narrow else 900)
    act("スタート");act("Step test",kind="ListItem");act("入る")
    menu_item("InnOperationMenu","ToggleDebugMode")
    act("貼紙を見る")
    if args.narrow:act("詳細")
    act("依頼を受ける");shot("start")
    act(id="DebugStepAtStart");act("検証する")
    debugger();stopped("Start");shot("first-stop")
    act(id="DebugStepConditionAdd");shot("position-added")
    act(id="DebugStepConditionKind");act("フラグ",kind="ListItem")
    req("set",id="DebugStepConditionName",value="あ"*180)
    act(id="DebugStepConditionAdd");stopped("512");shot("invalid-name")
    req("set",id="DebugStepConditionName",value="Probe")
    act(id="DebugStepConditionAdd");shot("valid-name")
    assert req("wait",id="DebugStepInto",until="enabled")
    if args.keys:req("focus",id="DebugStepConditionName" if args.narrow else "DebugStepInto");req("key",key="F7")
    else:act(id="DebugStepInto")
    if args.reject_condition_once:
        stopped("再試行");shot("engine-rejected")
        # Retry on the original paused operation rather than restarting RE.
        act(id="DebugStepInto")
    stopped("Message");v=shot("message-stop")
    assert not any("カーソル ブラウズ" in c["name"] for c in v["controls"]),v
    act(id="DebugStepInto");main();req("wait",name="OK",type="Button");shot("first-message")
    act("OK");debugger();stopped("ChangeFlag");shot("flag-stop")
    if args.keys:req("focus",id="DebugStepOver");req("key",key="F8")
    else:act(id="DebugStepInto")
    stopped("ChangeFlag");shot("second-flag")
    if args.terminal:
        if args.keys:req("focus",id="DebugStepResume");req("key",key="F6")
        else:act(id="DebugStepResume")
        stopped("Message")
        act(id="DebugStepResume")
    else:
        assert req("close-secondary-window")["closed"]
    main();req("wait",name="OK",type="Button");v=shot("second-message")
    assert any("Second" in c["name"] for c in v["controls"]),v
    act("OK")
    if args.terminal:
        debugger();stopped("OperationEnd")
        req("wait",id="DebugStepInto",until="disabled")
        req("wait",id="DebugStepOver",until="disabled")
        req("wait",id="DebugStepResume",until="enabled")
        if args.keys:
            req("focus",id="DebugStepResume")
            req("key",key="F7")
            stopped("OperationEnd")
            v=shot("terminal-f7-disabled")
            assert not any("カーソル ブラウズ" in c["name"] for c in v["controls"]),v
        shot("terminal-stop")
        assert req("close-secondary-window")["closed"]
        main();req("wait",name="貼紙を見る",type="Button");shot("terminal-resumed")
    else:req("wait",name="貼紙を見る",type="Button")
    assert inn.read_bytes()==original
    print("PASS initial stop, steps across game input, position and UTF-8 condition validation and close-to-resume; original inn unchanged",flush=True)
except Exception:
    try:shot("failure")
    except Exception:pass
    raise
finally:
    assert req("force-quit")["exited"];proc.stdin.close();proc.wait(timeout=15)

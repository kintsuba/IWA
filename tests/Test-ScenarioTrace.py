"""Inspect the separate trace window without sending progression input to it."""
import argparse,json,subprocess,time,uuid
from pathlib import Path
from zipfile import ZipFile
ROOT=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser();parser.add_argument("app",type=Path);parser.add_argument("--narrow",action="store_true");parser.add_argument("--mid",action="store_true");parser.add_argument("--member",action="store_true",help="Enable tracing while manual member selection is waiting");args=parser.parse_args()
if args.member:args.mid=True
run=ROOT/"out"/("trace-ui-"+uuid.uuid4().hex[:8]);inns=run/"Inns";inns.mkdir(parents=True);scenarios=run/"Scenario";scenarios.mkdir()
with ZipFile(scenarios/"trace.wsn","w") as z:
    z.writestr("Summary.xml",'<Summary dataVersion="4"><Property><Name>Trace UI test</Name><Author>Test</Author><StartAreaId>1</StartAreaId></Property><Flags><Flag default="False"><Name>門</Name><True>開</True><False>閉</False></Flag></Flags></Summary>')
    if args.member:
        z.writestr("Area/01.xml",'<Area><Property><Id>1</Id><Name>Test</Name></Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><Branch type="Select" method="Manual" targetall="True"><Contents><Talk type="Message" name="×"><Text>Cancel</Text></Talk><Talk type="Message" name="○"><Text>Confirmed</Text></Talk></Contents></Branch></Contents></Event></Events></Area>')
    else:z.writestr("Area/01.xml",'<Area><Property><Id>1</Id><Name>Test</Name></Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine><Start/><Talk type="Message"><Text>First</Text></Talk><Set type="Flag" flag="門" value="True"/><Set type="Flag" flag="門" value="False"/><Talk type="Message"><Text>Second</Text></Talk><End complete="True"/></ContentsLine></Contents></Event></Events></Area>')
(inns/"test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=8,name="Trace test",party=dict(money=100,members=[dict(name=n,level=3,coupons={}) for n in (("Tester","Second") if args.member else ("Tester",))],backpack=[]),shared_money=0,storage=[])),encoding="utf8")
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow)),encoding="utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({r:dict(scale=1.5) for r in ("dialog","body","heading","button","choice","listItem","listDetail","tab","status","input")} if args.narrow else {}),encoding="utf8")
print("artifacts",run,flush=True)
proc=subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=ROOT)
def req(command,**kw):
    proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush();r=json.loads(proc.stdout.readline());assert r.get("ok"),(command,kw,r);return r["result"]
def act(name=None,id=None,kind="Button"):
    q=dict(id=id) if id else dict(name=name,type=kind)
    req("wait",**q);req("activate",**q);time.sleep(.3)
def state():return req("state",text=True,bounds=True)
def shot(name):
    time.sleep(.4);req("screenshot",path=str(run/(name+".png")));v=state();(run/(name+".json")).write_text(json.dumps(v,ensure_ascii=False),encoding="utf8");return v
def main():req("select-window",main=True)
def debugger():req("select-window",title="イベント実行履歴")
try:
    assert json.loads(proc.stdout.readline())["ready"]
    req("resize",width=650 if args.narrow else 1600,height=600 if args.narrow else 900)
    act("スタート");act("Trace test",kind="ListItem");act("入る")
    if not args.mid:act(id="InnOperationMenu");act(id="ToggleDebugMode")
    act("貼紙を見る")
    if args.narrow:act("詳細")
    act("依頼を受ける")
    if not args.mid:act("通常プレイ")
    req("wait",**(dict(id="AdventureChoice-1") if args.member else dict(name="OK",type="Button")))
    shot("dialog-before")
    if args.mid:act("冒険のメニュー");act(id="ToggleDebugMode")
    act("冒険のメニュー");act(id="AdventureTrace")
    debugger()
    if args.narrow:req("resize",width=500,height=480)
    req("wait",id="TraceStatus",until="visible");time.sleep(1)
    v=shot("trace-first");assert any("記録中" in c["name"] for c in v["controls"]),v
    assert req("close-secondary-window")["closed"]
    main();shot("dialog-still-first")
    if args.member:act(id="AdventureChoice-1")
    else:act("OK")
    req("wait",name="OK",type="Button")
    act("冒険のメニュー");act(id="AdventureTrace")
    debugger()
    if args.narrow:req("resize",width=500,height=480)
    time.sleep(1);act("最後の変更へ")
    v=shot("trace-second")
    if args.member:
        assert any("選択中メンバ" in c["name"] and "Second" in c["name"] for c in v["controls"]),v
        assert any("進行先：2番目の子" in c["name"] for c in v["controls"]),v
        assert any(c["name"]=="呼び出し元へ" and not c["enabled"] for c in v["controls"]),v
    else:assert any("フラグ" in c["name"] and "門" in c["name"] for c in v["controls"]),v
    if args.narrow:
        req("activate",id="TraceDetail");shot("trace-detail-narrow")
    main();req("wait",name="OK",type="Button");shot("dialog-still-second")
    act("冒険のメニュー");act(id="ToggleDebugMode")
    time.sleep(1);req("wait",name="OK",type="Button")
    print("PASS separate window, recorded changes, still waiting, debug disabled",flush=True)
except Exception:
    try:shot("failure")
    except Exception:pass
    raise
finally:
    assert req("force-quit")["exited"];proc.stdin.close();proc.wait(timeout=15)

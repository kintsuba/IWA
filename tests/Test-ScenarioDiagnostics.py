"""Exercise the REIWA diagnostics entry, final result cache and redacted report preview."""
import argparse,json,subprocess,time,uuid
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser();p.add_argument("app",type=Path);p.add_argument("--narrow",action="store_true");p.add_argument("--battle",action="store_true");args=p.parse_args()
run=ROOT/"out"/("diagnostics-ui-"+uuid.uuid4().hex[:8]);inns=run/"Inns";inns.mkdir(parents=True);scenarios=run/"Scenario";scenarios.mkdir()
scenario=scenarios/"Diagnostic";(scenario/"Area").mkdir(parents=True)
(scenario/"Summary.xml").write_text('<Summary dataVersion="4"><Property><Name>Diagnostic</Name><Author>Verifier</Author><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
(scenario/"Area"/"1.xml").write_text('<Area><Property><Id>1</Id><Name>Room</Name></Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine><Get type="Money" value="100"/><Talk type="Message"><Text>Private dialogue</Text></Talk><Lose type="Money" value="40"/><End complete="True"/></ContentsLine></Contents></Event></Events></Area>',encoding="utf8")
if args.battle:
    (scenario/"Battle").mkdir();(scenario/"CastCard").mkdir()
    (scenario/"Area"/"1.xml").write_text('<Area><Property><Id>1</Id><Name>Room</Name></Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><Start type="Battle" id="1"/></Contents></Event></Events></Area>',encoding="utf8")
    (scenario/"Battle"/"1.xml").write_text('<Battle><Property><Id>1</Id><Name>Battle</Name></Property><EnemyCards><EnemyCard><Property><Id>1</Id></Property></EnemyCard></EnemyCards></Battle>',encoding="utf8")
    (scenario/"CastCard"/"1.xml").write_text('<CastCard><Property><Id>1</Id><Name>Enemy</Name><Level>1</Level><Life max="999">999</Life></Property></CastCard>',encoding="utf8")
inn=inns/"inn.json";inn.write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=8,name="Diagnostic test",party=dict(money=100,members=[dict(name="Alice",level=3,coupons={})],backpack=[]),shared_money=0,storage=[])),encoding="utf8");original=inn.read_bytes()
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow)),encoding="utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({r:dict(scale=1.5) for r in ("dialog","body","heading","button","choice","listItem","listDetail","tab","status","input")} if args.narrow else {}),encoding="utf8")
print("artifacts",run,flush=True)
proc=subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=ROOT)
def req(command,**kw):
    proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush();r=json.loads(proc.stdout.readline());assert r.get("ok"),(command,kw,r);return r["result"]
def act(name=None,id=None,kind="Button"):
    q=dict(id=id) if id else dict(name=name,type=kind);req("wait",**q);req("activate",**q);time.sleep(.2)
def shot(name):
    time.sleep(.25);req("screenshot",path=str(run/(name+".png")));v=req("state",text=True,bounds=True);(run/(name+".json")).write_text(json.dumps(v,ensure_ascii=False),encoding="utf8");return v
def main():req("select-window",main=True)
def diag():
    req("select-window",title="シナリオの診断");req("wait",id="DiagnosticStatus")
    if args.narrow:req("resize",width=550,height=650)
try:
    assert json.loads(proc.stdout.readline())["ready"]
    req("resize",width=650 if args.narrow else 1600,height=680 if args.narrow else 900)
    act("スタート");act("Diagnostic test",kind="ListItem");act("入る")
    act(id="InnOperationMenu");act(id="ToggleDebugMode")
    act("貼紙を見る")
    if args.narrow:act("詳細")
    act("依頼を受ける");act("検証する")
    if args.battle:
        req("wait",id="BattleStartRound");shot("battle")
        # The native engine may lazily deal enemy hands in round one.
        act(id="BattleStartRound");req("wait",id="BattleStartRound")
        act("冒険のメニュー");act(id="AdventureDiagnostics")
        diag();shot("battle-diagnostics")
        act(id="DiagnosticIntervene")
        req("wait",id="DiagnosticOrderCard");shot("cast-order")
        act("指定");req("wait",id="DiagnosticStatus");v=shot("cast-selected");assert any("次の行動を指定しました" in c["name"] for c in v["controls"]),v
        assert req("close-secondary-window")["closed"]
        main();act(id="BattleStartRound");req("wait",id="BattleStartRound")
        act("冒険のメニュー");act(id="AdventureDiagnostics");diag()
        v=shot("cast-applied")
        assert v["controls"],v
        act(id="DiagnosticReport");req("wait",id="DiagnosticReportPreview");v=shot("intervention-report")
        assert any("手動介入あり" in c["name"] for c in v["controls"]),v
        act("再現操作",kind="CheckBox");v=shot("intervention-report-without-operations")
        assert any("手動介入あり" in c["name"] for c in v["controls"]),v
        act("取消")
        assert req("close-secondary-window")["closed"]
        print("PASS live battle diagnostics, cast order and mandatory intervention notice",flush=True)
    else:
        req("wait",name="OK",type="Button");shot("before-return")
        # Save/restore a point after the reward, then follow the retained origin.
        act("冒険のメニュー");act(id="AdventureDebugCheckpoints")
        req("wait",id="DebugCheckpointName");req("set",id="DebugCheckpointName",value="Origin")
        act("保存");req("wait",name="OK",type="Button")
        act("冒険のメニュー");act(id="AdventureDebugCheckpoints")
        req("wait",id="DebugCheckpointList")
        rows=[c for c in req("state",text=True)["controls"] if c["type"]=="ListItem" and "Origin" in c["name"]]
        assert rows
        act(rows[0]["name"],kind="ListItem");act("復元");act("復元")
        req("wait",name="OK",type="Button")
        # Capture the final report on return; re-open from the normal inn.
        act("OK");req("wait",name="貼紙を見る",type="Button")
        act(id="InnOperationMenu");act(id="InnLastDiagnostic")
        diag();shot("diagnostics")
        rewards=[c for c in req("state",text=True)["controls"] if c["type"]=="ListItem" and "100 → 200" in c["name"]]
        assert rewards,req("state",text=True)
        act(rewards[0]["name"],kind="ListItem")
        req("wait",id="DiagnosticOrigin",until="enabled");act(id="DiagnosticOrigin")
        req("select-window",title="イベント実行履歴");req("wait",id="TraceStatus")
        if args.narrow:req("resize",width=550,height=650)
        v=shot("saved-origin");assert any("復元前の履歴も参照可能" in c["name"] for c in v["controls"]),v
        assert req("close-secondary-window")["closed"]
        time.sleep(.6);diag()
        act(id="DiagnosticCategory");act("宿に残った変更",kind="ListItem")
        result=shot("rewards")
        assert any("160" in c["name"] for c in result["controls"]),result
        act(id="DiagnosticReport");req("wait",id="DiagnosticReportPreview");result=shot("report")
        assert "Private dialogue" not in json.dumps(result,ensure_ascii=False)
        act("取消");assert req("close-secondary-window")["closed"]
        main();assert inn.read_bytes()==original
        print("PASS final diagnostic cache, net saved rewards and report preview/cancel; original inn unchanged",flush=True)
except Exception:
    try:shot("failure")
    except Exception:pass
    raise
finally:
    assert req("force-quit")["exited"];proc.stdin.close();proc.wait(timeout=15)

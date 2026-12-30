"""Verify transient utility/debug mode transitions through a real IWA window."""
import argparse, json, subprocess, sys, time, uuid
from pathlib import Path

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT.parent/"CardWirthRE"/"tests"))
from enemy_owned_cards import next_fixture
p=argparse.ArgumentParser(description=__doc__)
p.add_argument("app",type=Path);p.add_argument("--narrow",action="store_true")
args=p.parse_args()
run=ROOT/"out"/("utility-mode-"+uuid.uuid4().hex[:8]);inns=run/"Inns";inns.mkdir(parents=True)
scenario=run/"Scenario"/"Mode probe";next_fixture(scenario)
settings=run/"settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,OpenLastInn=False,
    ShareDiscordActivity=False,HasFolderSettings=True,NumericDisplay=2,DarkMode=args.narrow)),"utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({r:dict(scale=1.5) for r in
    ("dialog","body","heading","button","choice","listItem","listDetail","tab","status","input")} if args.narrow else {}),"utf8")
save=inns/"test.json"
save.write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="Utility mode test",
    party=dict(money=123,backpack=[],members=[dict(name="Tester",level=6,coupons={"hidden":0}),
    dict(name="Friend",level=6,coupons={})]),adventurers=[],shared_money=4321)),"utf8")
print("artifacts:",run,flush=True)
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),
        "-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario.parent),"-FontSettings",str(fonts)],
        stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=ROOT) as proc:
    ready=json.loads(proc.stdout.readline());assert ready["ready"],ready
    def req(command,**kw):
        proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush()
        result=json.loads(proc.stdout.readline());assert result.get("ok"),(command,kw,result)
        return result["result"]
    def state():return req("state",text=True,bounds=True)
    def act(name=None,id=None,kind=None):
        q={k:v for k,v in dict(name=name,id=id,type=kind).items() if v is not None}
        req("wait",**q);req("activate",**q);time.sleep(.35)
    def ctl(id):
        req("wait",id=id,until="visible");return next(c for c in state()["controls"] if c["id"]==id)
    def shot(label):
        time.sleep(.5);req("screenshot",path=str(run/(label+".png")))
    def menu(inn,utility,debug,can_utility=True):
        act(id="InnOperationMenu") if inn else act("冒険のメニュー",kind="Button")
        u,d=ctl("ToggleUtilityMode"),ctl("ToggleDebugMode")
        assert ("解除" in u["name"])==utility if not debug else "デバッグ" in u["name"], (u,utility)
        assert ("解除" in d["name"])==debug,(d,debug)
        assert u["enabled"]==(can_utility and not debug),(u,can_utility,debug)
    def toggle(id):
        act(id=id);req("wait",id=id,until="absent");time.sleep(.6)
    def board():
        act("貼紙を見る",kind="Button")
        if args.narrow: act("詳細",kind="Button")
    def names(): return [c["name"] for c in state()["controls"]]
    def debug_from_settings(wanted,save_changes=True,previous=False):
        act("設定",kind="Button")
        if wanted!=previous:act(id="DebugModeToggle")
        act("画面",kind="ListItem")
        combo=next(c for c in state()["controls"] if c["name"]=="ゲーム内の数値表示" and c["type"]=="ComboBox")
        assert combo["enabled"] != wanted,combo
        if wanted:assert any("デバッグ表示を適用中" in n for n in names()),names()
        shot("settings-debug-"+str(wanted)+"-"+str(save_changes))
        if save_changes:act("保存",kind="Button")
        else:act("キャンセル",kind="Button")
        time.sleep(.8)
    try:
        req("resize",width=650 if args.narrow else 1600,height=600 if args.narrow else 900)
        act("スタート",kind="Button");act("Utility mode test",kind="ListItem");act("入る",kind="Button")
        shot("legacy-debug-is-normal")
        menu(True,False,False);toggle("ToggleUtilityMode")
        debug_from_settings(True,False)
        menu(True,True,False);toggle("ToggleUtilityMode")
        menu(True,False,False);toggle("ToggleUtilityMode")
        board();act("宿へ戻る",kind="Button")
        req("wait",id="InnOperationMenu")
        menu(True,True,False);toggle("ToggleUtilityMode")
        menu(True,False,False);toggle("ToggleUtilityMode")
        board();act("依頼を受ける",kind="Button");req("wait",name="番兵と戦う",type="Button")
        # The first field is saveable. Starting the scenario cleared utility.
        menu(False,False,False);toggle("ToggleUtilityMode")
        act("番兵と戦う",kind="Button");req("wait",id="BattleStartRound")
        # Battle onset must clear utility and never authorize premium edits.
        menu(False,False,False,False);toggle("ToggleDebugMode")
        req("wait",name="100/100",until="visible");time.sleep(1)
        assert names().count("100/100")>=4,names()
        shot("battle-debug")
        menu(False,False,True,False);toggle("ToggleDebugMode")
        time.sleep(.7);assert names().count("100/100")==2,names()
        assert not any(c.get("id")=="BattleEnemyInspect1" for c in state()["controls"])
        shot("battle-normal")
        debug_from_settings(True,True)
        assert names().count("100/100")>=4,names()
        debug_from_settings(False,True,previous=True)
        assert names().count("100/100")==2,names()
        assert json.loads(settings.read_text("utf8"))["NumericDisplay"]==1
        print("PASS utility lifecycle, legacy numeric migration and debug mode in battle",flush=True)
    except Exception:
        try:shot("failure");(run/"failure.json").write_text(json.dumps(state(),ensure_ascii=False),"utf8")
        except Exception:pass
        raise
    finally:
        assert req("force-quit")["exited"];proc.wait(timeout=15)

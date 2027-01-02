"""Record and replay a treasure test using the actual IWA screens."""
import argparse,json,subprocess,time,uuid,sys,threading
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT.parent/"CardWirthRE"/"tests"))
from debug_cases import treasure,speaker_treasure
p=argparse.ArgumentParser();p.add_argument("app",type=Path);p.add_argument("--narrow",action="store_true");p.add_argument("--speaker",action="store_true");args=p.parse_args()
run=ROOT/"out"/("case-ui-"+uuid.uuid4().hex[:8]);inns=run/"Inns";inns.mkdir(parents=True);scenarios=run/"Scenario";scenarios.mkdir()
if args.speaker:
    _,area,pack=speaker_treasure(scenarios/"Treasure")
else:
    _,area=treasure(scenarios/"Treasure");pack=None
members=[dict(name="Alice",level=3,coupons={"Thief":1}),dict(name="Bob",level=3,coupons={"Warrior":1})] if args.speaker else [dict(name="Alice",level=3,coupons={})]
inn=inns/"inn.json";inn.write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=8,name="Case test",party=dict(money=100,members=members,backpack=[]),shared_money=0,storage=[])),encoding="utf8");original=inn.read_bytes()
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow)),encoding="utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({r:dict(scale=1.5) for r in ("dialog","body","heading","button","choice","listItem","listDetail","tab","status","input")} if args.narrow else {}),encoding="utf8")
print("artifacts",run,flush=True)
proc=subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=ROOT)
def req(command,**kw):
    proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush();r=json.loads(proc.stdout.readline());assert r.get("ok"),(command,kw,r);return r["result"]
def act(name=None,id=None,kind="Button"):
    q=dict(id=id) if id else dict(name=name,type=kind);req("wait",**q);req("activate",**q);time.sleep(.2)
def menu_item(menu_id,item_id,menu_name=None):
    def open_menu():act(id=menu_id) if menu_id else act(menu_name)
    open_menu()
    try:req("wait",id=item_id)
    except AssertionError:
        # Desktop focus can close a WinUI flyout before UIA finds its child.
        open_menu()
        req("wait",id=item_id)
    act(id=item_id)
def shot(name):
    time.sleep(.25);req("screenshot",path=str(run/(name+".png")));v=req("state",text=True,bounds=True);(run/(name+".json")).write_text(json.dumps(v,ensure_ascii=False),encoding="utf8");return v
def wait_name(fragment,seconds=60):
    end=time.monotonic()+seconds
    while time.monotonic()<end:
        v=req("state",text=True)
        if any(fragment in c.get("name","") for c in v["controls"]):return v
        time.sleep(.2)
    raise AssertionError((fragment,v))
try:
    assert json.loads(proc.stdout.readline())["ready"]
    req("resize",width=650 if args.narrow else 1600,height=680 if args.narrow else 900)
    act("スタート");act("Case test",kind="ListItem");act("入る")
    menu_item("InnOperationMenu","ToggleDebugMode")
    act("貼紙を見る")
    if args.narrow:act("詳細")
    act("依頼を受ける");act("検証する")
    act("Chest");act("Open");act("OK")
    menu_item(None,"AdventureDebugCase","冒険のメニュー")
    req("wait",id="DebugCaseName");req("set",id="DebugCaseName",value="Treasure test");shot("record")
    act("帰還時に保存")
    menu_item(None,"AdventureDebugCaseCycle","冒険のメニュー");req("wait",name="中断・再開",type="Button");shot("cycle-confirm");act("中断・再開")
    req("wait",name="Chest",type="Button");act("Chest");act("OK");act("Finish")
    req("wait",name="貼紙を見る",type="Button")
    if args.narrow:
        menu_item("InnOperationMenu","InnDebugCases")
    else:act(id="InnTrialCases")
    req("select-window",title="シナリオテスト");req("wait",id="CaseList")
    if args.narrow:req("resize",width=550,height=680)
    wait_name("Treasure test");shot("case-list")
    act(id="CaseRun");act("開始");wait_name("一致 1 件");shot("replay")
    act(id="CaseCoverage");wait_name("未通過");shot("coverage")
    act(id="CaseCoverageState");act("未通過",kind="ListItem");shot("coverage-filter")
    act(id="CaseHistory");wait_name("一致");shot("history")
    old=area.read_text(encoding="utf8")
    area.write_text(old.replace('<Talk type="Message" name="○"><Text>Already opened</Text></Talk>','<Start name="○"><Contents><ContentsLine><Get type="Item" id="1" targets="Backpack"/><Talk type="Message"><Text>Already opened</Text></Talk></ContentsLine></Contents></Start>'),encoding="utf8")
    act(id="CaseMode");act("修正版との比較",kind="ListItem");act(id="CaseRun");act("開始")
    wait_name("差あり 1 件");shot("difference")
    req("wait",id="CaseOrigin",until="enabled");act(id="CaseOrigin")
    req("select-window",title="イベント実行履歴");req("wait",id="TraceStatus")
    if args.narrow:req("resize",width=550,height=650)
    shot("difference-source");assert req("close-secondary-window")["closed"]
    time.sleep(.5);req("select-window",title="シナリオテスト")
    # Deletion is confirmed; capacity returns after individual and case-wide deletion.
    menu_item("CaseManagement","CaseManageResults");req("wait",id="CaseResultSelection");shot("results-manage")
    act("確認");req("wait",name="削除",type="Button");shot("results-delete-confirm");act("削除")
    wait_name("実行結果を 1 件削除");shot("results-deleted")
    menu_item("CaseManagement","CaseManageResults");act(id="CaseResultSelection");act("選択中のケースの全結果",kind="ListItem");act("確認");act("削除")
    wait_name("実行結果を 1 件削除");wait_name("残り 256 / 256");shot("results-empty")
    area.write_text(old,encoding="utf8")
    if pack is not None:
        original_package=pack.read_text(encoding="utf8")
        pack.write_text(original_package.replace("Warrior","Thief"),encoding="utf8")
        act(id="CaseRun");act("開始")
        wait_name("差あり 1 件");wait_name("話者");wait_name("選択中のキャラクター");wait_name("期待 冒険者2人目 / 実測 冒険者1人目")
        shot("speaker-difference")
        pack.write_text(original_package,encoding="utf8")
        menu_item("CaseManagement","CaseManageResults");act(id="CaseResultSelection");act("すべてのケースの全結果",kind="ListItem");act("確認");act("削除")
        wait_name("残り 256 / 256")
    act(id="CaseMode");act("統計用の試行",kind="ListItem");act(id="CaseRun");act("開始")
    wait_name("有効 1 回 / 対象外 0 回");shot("statistics")
    menu_item("CaseManagement","CaseManageResults");act(id="CaseResultSelection");act("すべてのケースの全結果",kind="ListItem");act("確認");act("削除")
    wait_name("残り 256 / 256");shot("results-all-deleted")
    # A stable five-run batch includes every result, even if the saved case is older.
    area.write_text(old.replace("Got treasure","Got treasure!"),encoding="utf8")
    act(id="CaseSamples");act("5回",kind="ListItem");act(id="CaseRun");act("開始")
    wait_name("有効 5 回 / 対象外 0 回");shot("statistics-five")
    menu_item("CaseManagement","CaseManageResults");act(id="CaseResultSelection");act("すべてのケースの全結果",kind="ListItem");act("確認");act("削除")
    wait_name("残り 256 / 256")
    # Change the authored work only after the first completed result is persisted.
    # The second trial must not contribute to the first version's statistics.
    result_dir=run/"ScenarioDebug"/"cases"
    changed=threading.Event()
    stop=threading.Event()
    def edit_between_trials():
        while not stop.wait(.005):
            for path in result_dir.glob("*.result"):
                try: result=json.loads(path.read_text(encoding="utf8"))
                except (OSError,ValueError):continue
                if result.get("status")=="sample_completed":
                    area.write_text(old,encoding="utf8")
                    changed.set()
                    return
    watcher=threading.Thread(target=edit_between_trials,daemon=True);watcher.start()
    try:
        act(id="CaseRun");act("開始")
        end=time.monotonic()+60
        while time.monotonic()<end:
            state=req("state",text=True)
            controls={v.get("id"):v for v in state["controls"]}
            if controls.get("CaseRun",{}).get("enabled") and any(x in controls.get("CaseStatus",{}).get("name","") for x in ("終了：","中止：")):break
            time.sleep(.2)
        else:raise AssertionError(("batch did not end",state))
        shot("statistics-version-change")
    finally:
        stop.set();watcher.join(timeout=3)
    assert changed.is_set(),"No edit was made after the first completed trial"
    rows=[json.loads(path.read_text(encoding="utf8")) for path in result_dir.glob("*.result")]
    summary=[(r["status"],r["fingerprint"],r["step"]) for r in sorted(rows,key=lambda r:r["created"])]
    assert len(rows)==2,summary
    assert len({r["fingerprint"] for r in rows})==2,summary
    assert [r[0] for r in summary]==["sample_completed","cancelled"],summary
    assert summary[1][2]==0,summary
    print("PASS version switch between trials:",summary,flush=True)
    wait_name("作品変更のため中止")
    wait_name("有効 1 回 / 対象外 1 回")
    wait_name("残り 254 / 256")
    act(id="CaseManagement");act(id="CaseDelete");req("wait",name="削除",type="Button");shot("case-delete-confirm");act("削除")
    wait_name("登録済み 0 件");shot("case-empty")
    assert req("close-secondary-window")["closed"]
    req("select-window",main=True);assert inn.read_bytes()==original
    print("PASS IWA case recording, normal suspend/resume, separate process replay, coverage and original inn unchanged",flush=True)
except Exception:
    try:shot("failure")
    except Exception:pass
    raise
finally:
    assert req("force-quit")["exited"];proc.stdin.close();proc.wait(timeout=15)

"""Window-local notification queue, layout invariance and persistent error/warning regression."""
import json, subprocess, sys, time, uuid
from pathlib import Path

root = Path(__file__).resolve().parents[1]
app = Path(sys.argv[1]).resolve()
duration = int(subprocess.check_output(["powershell.exe", "-NoProfile", "-Command",
    "[Windows.UI.ViewManagement.UISettings, Windows.UI.ViewManagement, ContentType=WindowsRuntime]::new().MessageDuration"]))
run = root / "out" / ("transient-notices-" + uuid.uuid4().hex[:8])
inns, scenarios = run / "Inns", run / "Scenario"
inns.mkdir(parents=True); scenarios.mkdir()
dark = "--dark" in sys.argv
large = "--large-text" in sys.argv
(run / "settings.json").write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=True,
    OpenLastInn=False, ShareDiscordActivity=False, DarkMode=dark)), encoding="utf8")
fonts = run / "fonts.json"
fonts.write_text(json.dumps({role:{"scale":1.5} for role in
    ("heading","input","status","button","listDetail","listItem","tab","body","fieldLabel")} if large else {}),encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="通知確認の宿",
    party=dict(money=0,backpack=[],members=[dict(name=n,coupons={},level=3) for n in ("リサ","ロアン","ミナ")]),
    adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding="utf8")
# A malformed test-only inn must remain a persistent load warning, not a toast.
(inns / "broken.json").write_text("{", encoding="utf8")
scenario=scenarios/"試験";(scenario/"Area").mkdir(parents=True)
(scenario/"Summary.xml").write_text('<Summary dataVersion="4"><Property><Name>通知確認</Name><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
(scenario/"Area/1.xml").write_text('<Area><Property><Id>1</Id><Name>入口</Name></Property></Area>',encoding="utf8")
print("artifacts:",run,flush=True)
message="パーティの順番を変更しました。"
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(app),
    "-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],
    stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root) as p:
    ready=json.loads(p.stdout.readline());assert ready["ready"],ready
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline());assert r.get("ok"),(command,kw,r);return r["result"]
    def act(name,typ="Button"):
        req("wait",name=name,type=typ);time.sleep(.2);req("activate",name=name,type=typ)
    def state():return req("state",text=True,bounds=True)
    def shot(name,view=None):
        view = view or state()
        req("screenshot",path=str(run/(name+".png")))
        (run/(name+".json")).write_text(json.dumps(view,ensure_ascii=False),encoding="utf8")
        print(name,flush=True)
    def controls(view,name,typ=None):return [c for c in view["controls"] if c.get("name")==name and (typ is None or c["type"]==typ)]
    def toast(view):return next((c for c in view["controls"] if c.get("id")=="TransientNotice"),None)
    def bounds(view,names):
        return {name:controls(view,name)[0]["bounds"] for name in names}
    def same(a,b):
        assert a.keys()==b.keys()
        for key in a:
            assert all(abs(a[key][axis]-b[key][axis])<=1 for axis in ("x","y","width","height")),(key,a[key],b[key])
    def wait_for_queue():
        deadline=time.monotonic()+2*duration+5
        while controls(state(),message,"Text"):
            assert time.monotonic()<deadline,"notification queue did not clear"
            time.sleep(.25)
    def nonoverlap(a,b):
        return (a["x"]+a["width"]<=b["x"]+1 or b["x"]+b["width"]<=a["x"]+1 or
                a["y"]+a["height"]<=b["y"]+1 or b["y"]+b["height"]<=a["y"]+1)
    try:
        req("resize",width=1600,height=900);act("スタート");act("通知確認の宿","ListItem")
        # The old InfoBar warning remains visible even after the normal toast duration.
        warning=state()
        shot("00-warning",warning)
        warning_names=[c["name"] for c in warning["controls"] if "読み込" in c.get("name","") and c["type"]=="Text"]
        assert warning_names,warning
        time.sleep(duration+.5)
        assert all(controls(state(),n) for n in warning_names),warning_names
        act("入る");act("パーティ編成");time.sleep(.4);act("リサ")
        names=("戻る","新規登録","設定","パーティ所持金","待機・解散")
        req("wait",name="後ろへ",type="Button")
        time.sleep(.4)
        initial=state();before=bounds(initial,names)
        shot("01-before",initial)
        act("後ろへ");req("wait",name=message,type="Text")
        start=time.monotonic()
        during=state();shot("02-shown",during)
        assert controls(during,message,"Text"),during
        same(before,bounds(during,names))
        notice=toast(during) or controls(during,message,"Text")[0]
        for box in before.values():assert nonoverlap(notice["bounds"],box),(notice,box)
        act("前へ")  # Another real command while the first message is displayed.
        req("wait",name="後ろへ",type="Button",until="enabled")
        time.sleep(max(0,duration+.5-(time.monotonic()-start)))
        queued=state();shot("03-queued",queued)
        assert controls(queued,message,"Text"),"second notification was not queued"
        same(before,bounds(queued,names))
        wait_for_queue()
        assert time.monotonic()-start >= 2*duration-1,"notifications disappeared too early"
        after=state();shot("04-hidden",after);same(before,bounds(after,names))
        assert not controls(after,message),after

        for width,height in ((650,540),(550,500)):
            req("resize",width=width,height=height);time.sleep(.4)
            view=state();same_before=bounds(view,names);shot(f"party-{width}-before",view)
            act("後ろへ");req("wait",name=message,type="Text")
            view=state();shot(f"party-{width}-shown",view);same(same_before,bounds(view,names))
            box=(toast(view) or controls(view,message,"Text")[0])["bounds"]
            for other in same_before.values():assert nonoverlap(box,other),(box,other)
            act("前へ")
            wait_for_queue()
            view=state();shot(f"party-{width}-hidden",view);same(same_before,bounds(view,names))

        # Navigation must remove both the active notification and queued ones.
        act("後ろへ");req("wait",name=message,type="Text");act("前へ");act("戻る")
        req("wait",name="貼紙を見る",type="Button");req("wait",name=message,type="Text",until="absent")
        act("貼紙を見る");req("wait",name="通知確認",type="ListItem")
        req("resize",width=650,height=540);time.sleep(.3)
        board_before=state();shot("05-board-before",board_before)
        req("resize",width=550,height=500);time.sleep(.4);shot("06-board-small")
        req("wait",name=message,type="Text",until="absent")
        print("PASS",flush=True)
    except Exception:
        try:shot("failure")
        except Exception:pass
        raise
    finally:
        assert req("force-quit")["exited"] is True

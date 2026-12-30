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
(run / "settings.json").write_text(json.dumps(dict(PlayMusic=True, PlayEffects=False, InnAutoSave=True,
    OpenLastInn=False, ShareDiscordActivity=False, DarkMode=dark, DefaultClassicLayout="--classic" in sys.argv)), encoding="utf8")
fonts = run / "fonts.json"
fonts.write_text(json.dumps({role:{"scale":1.5} for role in
    ("heading","input","status","button","listDetail","listItem","tab","body","fieldLabel")} if large else {}),encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="通知確認の宿",
    party=dict(money=0,backpack=[],members=[dict(name=n,coupons={},level=3) for n in ("リサ","ロアン","ミナ")]),
    adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding="utf8")
# An unreadable test-only inn produces a dismissible, transient warning.
(inns / "broken.json").write_text("{", encoding="utf8")
scenario=scenarios/"試験";(scenario/"Area").mkdir(parents=True)
(scenario/"Summary.xml").write_text('<Summary dataVersion="4"><Property><Name>通知確認</Name><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
(scenario/"Area/1.xml").write_text("""<Area dataVersion="4"><Property><Id>1</Id><Name>入口</Name></Property>
<BgImages><BgImage><ImagePath>missing1.png</ImagePath><Location left="0" top="0"/><Size width="632" height="420"/></BgImage><BgImage><ImagePath>missing2.png</ImagePath><Location left="0" top="0"/><Size width="632" height="420"/></BgImage></BgImages>
<Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine>
<Play type="Bgm" path="missing-first.wav"/><Talk type="Message"><Text>通知を確認します。</Text></Talk>
<Play type="Bgm" path="missing-first.wav"/><Talk type="Message"><Text>同じBGMを再生しました。</Text></Talk>
<Play type="Bgm" path="missing-second.wav"/><Talk type="Message"><Text>別のBGMを再生しました。</Text></Talk>
<Talk type="Message"><Text>終了します。</Text></Talk><End complete="True"/>
</ContentsLine></Contents></Event></Events></Area>""",encoding="utf8")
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
    def check_corner(view):
        close = next((c for c in view["controls"] if c.get("id") == "CloseButton"),None)
        if close is None: return
        b,w=close["bounds"],view["window"]
        right=w["x"]+w["width"]-b["x"]-b["width"]
        assert 20 <= right <= 80,(right,b,w)
        # A short message at any window size stays in the lower half;
        # errors may be taller but still grow upward from the lower anchor.
        if not any(c.get("name")=="エラーの詳細" for c in view["controls"]):
            assert b["y"] >= w["y"]+w["height"]*.5,(b,w)
    def shot(name,view=None):
        view = view or state()
        if name != "failure": check_corner(view)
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
    def wait_hidden(message):
        req("wait",name=message,type="Text",until="absent")
    def close_notice(view=None):
        v=view or state()
        bar=toast(v)
        candidates=[c for c in v["controls"] if c["type"]=="Button" and c.get("id")=="CloseButton"]
        if not candidates:
            candidates=[c for c in v["controls"] if c["type"]=="Button" and c.get("name") in ("閉じる","Close","通知を閉じる")]
        assert candidates,(bar,v)
        req("activate",id=candidates[0]["id"]) if candidates[0].get("id") else req("activate",name=candidates[0]["name"],type="Button")
    def control_boxes(v, ids):
        return {c["id"]:c["bounds"] for c in v["controls"] if c.get("id") in ids and c.get("bounds")}
    def nonoverlap(a,b):
        return (a["x"]+a["width"]<=b["x"]+1 or b["x"]+b["width"]<=a["x"]+1 or
                a["y"]+a["height"]<=b["y"]+1 or b["y"]+b["height"]<=a["y"]+1)
    try:
        req("resize",width=1600,height=900);act("スタート");act("通知確認の宿","ListItem")
        warning=state();shot("00-warning",warning)
        assert controls(warning,"閉じる","Button"),warning
        close_notice(warning)
        act("入る")
        if "--adventure-only" not in sys.argv:
            act("パーティ編成");time.sleep(.4);act("リサ")
            names=("戻る","新規登録","設定","パーティ所持金","別のパーティを編成")
            req("wait",name="リサを後ろへ",type="Button")
            for width,height in ((1600,900),(650,540),(550,500)):
                req("resize",width=width,height=height);time.sleep(.4)
                initial=state();before=bounds(initial,names);shot(f"party-{width}-before",initial)
                act("リサを後ろへ");req("wait",name=message,type="Text")
                during=state();shot(f"party-{width}-shown",during);same(before,bounds(during,names))
                notice=toast(during) or controls(during,message,"Text")[0]
                for name,box in before.items():
                    # The approved fixed lower-right placement may temporarily
                    # cover the in-list New button at compact + large text.
                    # Never move the page or jump the toast to another corner.
                    if large and width<=650 and name=="新規登録": continue
                    assert nonoverlap(notice["bounds"],box),(notice,box)
                # Identical success notifications while visible are coalesced.
                act("リサを前へ")
                if width==1600 or (large and width<=650): close_notice(state())
                wait_hidden(message)
                after=state();shot(f"party-{width}-hidden",after);same(before,bounds(after,names))
                assert controls(after,"新規登録","Button")[0]["enabled"]

            act("リサを後ろへ");req("wait",name=message,type="Text");act("戻る")
            req("wait",name="貼紙を見る",type="Button");wait_hidden(message)
        act("貼紙を見る");req("wait",name="通知確認",type="ListItem")
        req("resize",width=1600,height=900);act("通知確認","ListItem");act("依頼を受ける")
        warning_text="BGMのファイルが見つかりません。"
        req("wait",name=warning_text,type="Text");req("wait",name="OK",type="Button")
        first=state();shot("adventure-wide-warning",first)
        ids={"AdventureMessage","AdventureMessageScroll","AdventureChoice-0","AdventureChoice-1","AdventureCamp","AdventureSharedMoney"}
        boxes=control_boxes(first,ids);assert boxes,first
        party_bounds=bounds(first,("リサ","ロアン","ミナ","設定"))
        close_notice(first);wait_hidden(warning_text)
        background="背景画像のファイルが2件見つかりません。"
        req("wait",name=background,type="Text");shot("adventure-queued-background");close_notice();wait_hidden(background)
        clear=state();shot("adventure-wide-hidden",clear);same(boxes,control_boxes(clear,ids));same(party_bounds,bounds(clear,("リサ","ロアン","ミナ","設定")))
        act("OK");req("wait",name="OK",type="Button");time.sleep(.5)
        second=state();shot("adventure-same-bgm",second);assert not controls(second,warning_text),second
        req("resize",width=960,height=540);act("OK");req("wait",name=warning_text,type="Text")
        shot("adventure-16x9-small-warning")
        req("resize",width=650,height=540);time.sleep(.25)
        third=state();shot("adventure-narrow-warning",third)
        assert controls(third,warning_text),third
        boxes=control_boxes(third,ids)
        if "--disconnect" in sys.argv:
            # Kill only the explicitly isolated IWA's own active engine child
            # to reproduce a transport error while the warning is visible.
            import psutil
            own=psutil.Process(ready["pid"])
            engines=[p for p in own.children(recursive=True)
                     if Path(p.exe()).resolve()==app.parent/"cardwirth-engine.exe"]
            assert len(engines)==1,engines
            engines[0].kill();engines[0].wait(timeout=5)
            act("OK")
            req("wait",name="エラーの詳細",type="Button")
            error=state();shot("adventure-priority-error",error)
            assert not controls(error,warning_text),error
            assert any(c.get("name","").replace(" ","")=="エラーアイコン" for c in error["controls"]),error
            time.sleep(duration+0.5)
            req("wait",name="エラーの詳細",type="Button")
            act("エラーの詳細");req("wait",name="詳細をコピー",type="Button");time.sleep(.5);shot("adventure-error-details")
            close_notice(state());req("wait",name="エラーの詳細",type="Button",until="absent")
            req("wait",name="詳細をコピー",type="Button",until="absent");shot("adventure-error-hidden")
        else:
            wait_hidden(warning_text)
            clear=state();shot("adventure-narrow-hidden",clear);same(boxes,control_boxes(clear,ids))
            act("OK");act("OK");req("wait",name="貼紙を見る",type="Button")
        print("PASS",flush=True)
    except Exception:
        try:shot("failure")
        except Exception:pass
        raise
    finally:
        assert req("force-quit")["exited"] is True

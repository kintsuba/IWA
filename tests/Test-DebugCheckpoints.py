"""Issue #134: isolated scenario replay through the real IWA client."""
import argparse,json,sys,subprocess,time,uuid
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT.parent/"CardWirthRE"/"tests"))
from debug_checkpoints import fixture
p=argparse.ArgumentParser();p.add_argument("app",type=Path);p.add_argument("--narrow",action="store_true");p.add_argument("--variables",action="store_true");p.add_argument("--camp-save",action="store_true");p.add_argument("--keys",action="store_true");p.add_argument("--tools",action="store_true");p.add_argument("--source-guard",action="store_true");p.add_argument("--baseline",action="store_true");p.add_argument("--appearance",action="store_true");args=p.parse_args()
run=ROOT/"out"/("debug-replay-"+uuid.uuid4().hex[:8]);inns=run/"Inns";inns.mkdir(parents=True);scenarios=run/"Scenario";scenarios.mkdir()
if args.variables or args.camp_save:
    path=scenarios/"Replay";(path/"Area").mkdir(parents=True)
    (path/"Summary.xml").write_text('<Summary dataVersion="4"><Property><Name>Replay</Name><Author>Verifier</Author><StartAreaId>1</StartAreaId></Property><Flags><Flag default="False"><Name>Safe</Name><True>Y</True><False>N</False></Flag></Flags>' + ('<Steps><Step default="0"><Name>Stage</Name><Value>zero</Value><Value>one</Value><Value>two</Value></Step></Steps><Variants><Variant defaulttype="Boolean" defaultvalue="False"><Name>Switch</Name></Variant><Variant defaulttype="Number" defaultvalue="9007199254740993.125"><Name>Decimal</Name></Variant><Variant defaulttype="String" defaultvalue="true"><Name>Words</Name></Variant></Variants>' if args.variables else '') + '</Summary>',encoding="utf8")
    (path/"Area"/"1.xml").write_text('<Area><Property><Id>1</Id><Name>Room</Name></Property><MenuCards><MenuCard><Property><Name>Check</Name></Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><Branch type="Flag" flag="Safe"><Contents><Talk type="Message" name="&#9675;"><Text>yes</Text></Talk><Talk type="Message" name="&#215;"><Text>no</Text></Talk></Contents></Branch></Contents></Event></Events></MenuCard></MenuCards></Area>',encoding="utf8")
else:fixture(scenarios/"Replay","WSN")
inn=inns/"inn.json";inn.write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=8,name="Normal",party=dict(money=100,members=[dict(name="Alice",level=3,coupons={}),dict(name="Bob",level=3,coupons={})],backpack=[]),shared_money=0,storage=[])),encoding="utf8")
original=inn.read_bytes()
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow)),encoding="utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({r:dict(scale=1.5) for r in ("dialog","body","heading","button","choice","listItem","listDetail","tab","status","input")} if args.narrow else {}),encoding="utf8")
print("artifacts",run,flush=True)
proc=subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=ROOT)
def req(command,**kw):
    proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush();r=json.loads(proc.stdout.readline());assert r.get("ok"),(command,kw,r);return r["result"]
def act(name=None,id=None,kind="Button"):
    q=dict(id=id) if id else dict(name=name,type=kind);req("wait",**q);req("activate",**q);time.sleep(.25)
def menu_item(menu_id,item_id):
    for attempt in range(3):
        act(id=menu_id)
        try:
            req("wait",id=item_id);req("activate",id=item_id);time.sleep(.25)
            return
        except AssertionError as error:
            detail=error.args[0][2].get("error","")
            if attempt==2 or not ("Timed out waiting" in detail or "found 0" in detail):raise
def shot(name):
    time.sleep(.25);req("screenshot",path=str(run/(name+".png")));v=req("state",text=True,bounds=True);(run/(name+".json")).write_text(json.dumps(v,ensure_ascii=False),encoding="utf8");return v
def select_named(fragment):
    v=req("state",text=True,bounds=True);rows=[r for r in v["controls"] if r["type"]=="ListItem" and fragment in r["name"]]
    assert rows,(fragment,v)
    act(rows[0]["name"],kind="ListItem")
def menu():
    req("select-window",main=True)
    act("\u5192\u967a\u306e\u30e1\u30cb\u30e5\u30fc")
    try:act(id="AdventureDebugCheckpoints")
    except AssertionError:
        # A desktop flyout can close if focus changes during the UIA invoke.
        req("select-window",main=True);act("\u5192\u967a\u306e\u30e1\u30cb\u30e5\u30fc");act(id="AdventureDebugCheckpoints")
try:
    assert json.loads(proc.stdout.readline())["ready"]
    req("resize",width=650 if args.narrow else 1600,height=680 if args.narrow else 900)
    act("\u30b9\u30bf\u30fc\u30c8");act("Normal",kind="ListItem");act("\u5165\u308b")
    last=inns/"last-inn.txt";before_last=last.read_bytes() if last.exists() else None
    history=run/"scenario-library.json";before_history=history.read_bytes() if history.exists() else None
    if args.keys:
        menu_item("InnOperationMenu","ToggleDebugMode")
        req("wait",id="InnTrialOpen");shot("inn-tools")
    else:
        menu_item("InnOperationMenu","ToggleDebugMode")
    if args.appearance:
        from PIL import Image
        from collections import Counter
        palette = {(55,49,45),(64,61,57)} if args.narrow else {(238,231,220),(216,213,206)}
        def chrome(name, reference=None):
            shot(name)
            im=Image.open(run/(name+".png")).convert("RGB")
            colors=Counter(im.crop((im.width//2,4,im.width*7//10,24)).getdata())
            color,count=colors.most_common(1)[0]
            assert color in palette,(name,color,palette)
            if reference is not None and args.app.with_name("REIWA.ico").exists():
                ref,ref_color=reference
                # Compare the opaque icon pixels, not the antialiased caption background.
                pixels=[(x,y) for y in range(6,25) for x in range(10,34)
                        if max(abs(a-b) for a,b in zip(ref.getpixel((x,y)),ref_color))>60]
                assert len(pixels)>20,(name,len(pixels))
                matched=sum(max(abs(a-b) for a,b in zip(im.getpixel((x,y)),ref.getpixel((x,y))))<=35
                            for x,y in pixels)
                assert matched/len(pixels)>.70,(name,matched,len(pixels))
            return im,color
        main_chrome=chrome("appearance-inn")
        if args.narrow:menu_item("InnOperationMenu","InnDebugCases")
        else:act(id="InnTrialCases")
        req("select-window",title="シナリオテスト");req("wait",id="CaseList")
        if args.narrow:req("resize",width=550,height=680)
        chrome("appearance-cases",main_chrome);assert req("close-secondary-window")["closed"]
        req("select-window",main=True)
    act("\u8cbc\u7d19\u3092\u898b\u308b")
    if args.narrow:act("\u8a73\u7d30")
    if args.appearance:
        req("wait",name="依頼を受ける",type="Button")
        before=shot("board-before-start")
        act("依頼を受ける");req("wait",name="検証する",type="Button")
        v=shot("board-start-dialog")
        assert not any("依頼を受けています" in c.get("name","") for c in v["controls"]),v
        act("取消")
        req("wait",name="依頼を受ける",type="Button")
        after=shot("board-start-cancelled")
        assert not any("依頼を受けています" in c.get("name","") for c in after["controls"]),after
        before_button=next(c["bounds"] for c in before["controls"] if c["name"]=="依頼を受ける" and c["type"]=="Button")
        after_button=next(c["bounds"] for c in after["controls"] if c["name"]=="依頼を受ける" and c["type"]=="Button")
        dialog_button=next(c["bounds"] for c in v["controls"] if c["name"]=="依頼を受ける" and c["type"]=="Button")
        assert before_button==dialog_button==after_button,(before_button,dialog_button,after_button)
    act("\u4f9d\u983c\u3092\u53d7\u3051\u308b");shot("start")
    act("\u691c\u8a3c\u3059\u308b")
    if args.appearance:
        req("wait",name="A",type="Button")
        act(id="TrialTrace");req("select-window",title="イベント実行履歴");req("wait",id="TraceStatus")
        if args.narrow:req("resize",width=550,height=650)
        chrome("appearance-trace",main_chrome);assert req("close-secondary-window")["closed"]
        req("select-window",main=True);req("wait",id="TrialSave")
        chrome("appearance-floating-toolbar",main_chrome)
        # Secondary window chrome is independent of the adventure width.
        if args.narrow:req("resize",width=1600,height=900)
        act(id="TrialDiagnosis")
        req("select-window",title="シナリオの診断");req("wait",id="DiagnosticStatus")
        if args.narrow:req("resize",width=550,height=650)
        chrome("appearance-diagnostic",main_chrome);assert req("close-secondary-window")["closed"]
        req("select-window",main=True)
        act(id="TrialStep")
        req("select-window",title="シナリオのステップ実行");req("wait",id="DebugStepStatus")
        if args.narrow:req("resize",width=500,height=650)
        chrome("appearance-step",main_chrome);assert req("close-secondary-window")["closed"]
        req("select-window",main=True);req("wait",id="TrialSave")
        assert inn.read_bytes()==original
        print("PASS four debugging windows and floating toolbar share appearance; start/cancel keeps the board stable",flush=True)
        sys.exit(0)
    if args.keys:
        req("wait",name="A",type="Button")
        req("focus",name="A",type="Button");req("key",key="S",ctrl=True);req("wait",id="DebugCheckpointName")
        req("set",id="DebugCheckpointName",value="Keys");act("保存")
        act("A");req("wait",name="OK",type="Button")
        req("focus",name="OK",type="Button");req("key",key="R",ctrl=True);act("復元")
        req("wait",name="B",type="Button")
        req("focus",name="B",type="Button");req("key",key="L",ctrl=True);req("select-window",title="イベント実行履歴")
        req("wait",id="TraceStatus");assert req("close-secondary-window")["closed"]
        req("select-window",main=True);req("wait",id="TrialRestore")
        assert inn.read_bytes()==original
        print("PASS Ctrl+S/R/L, floating toolbar remains and inn unchanged",flush=True)
        sys.exit(0)
    if args.source_guard:
        req("wait",name="A",type="Button")
        act(id="TrialSave");req("set",id="DebugCheckpointName",value="Version check");act("保存")
        act("A");req("wait",name="OK",type="Button")
        req("wait",id="TrialRestore",until="enabled")
        area=scenarios/"Replay"/"Area"/"1.xml"
        original_area=area.read_bytes()
        try:
            area.write_bytes(original_area+b"\n<!-- changed -->")
            act(id="TrialRestore");req("wait",id="TrialRestore",until="disabled")
            req("wait",name="OK",type="Button");shot("restore-version-changed")
        finally:
            area.write_bytes(original_area)
        assert inn.read_bytes()==original
        print("PASS changed scenario blocks quick restore, game and original inn unchanged",flush=True)
        sys.exit(0)
    if args.tools:
        req("wait",name="A",type="Button");initial=shot("trial")
        def bounds(v, id=None, name=None):
            return next(c["bounds"] for c in v["controls"] if (c["id"]==id if id else c["name"]==name) and "bounds" in c)
        def drag(v, end_x, end_y):
            b=bounds(v,id="DebugEnvironmentBadge");w=v["window"]
            point=dict(x=round(b["x"]-w["x"]+b["width"]/2),y=round(b["y"]-w["y"]+b["height"]/2))
            req("hover",**point);time.sleep(.3)
            req("drag",**point,endX=round(end_x),endY=round(end_y))
            time.sleep(.4)
        # All movement happens inside the real game window, using the grip.
        w=initial["window"]
        drag(initial, w["width"]-30, w["height"]-45)
        moved=shot("toolbar-moved")
        assert bounds(moved,id="DebugEnvironmentBadge")["y"]>bounds(initial,id="DebugEnvironmentBadge")["y"]+80
        if not args.narrow:assert bounds(moved,id="DebugEnvironmentBadge")["x"]>bounds(initial,id="DebugEnvironmentBadge")["x"]+80
        for id in ("AdventureSharedMoney","AdventurePartyMoney"):
            assert bounds(initial,id=id)==bounds(moved,id=id),(id,initial,moved)
        for name in ("A","B"):
            assert bounds(initial,name=name)==bounds(moved,name=name),(name,initial,moved)
        saved_position=json.loads((run/"settings.json").read_text(encoding="utf8"))
        assert .8<=saved_position["TrialToolbarY"]<=1,saved_position
        if not args.narrow:assert .8<=saved_position["TrialToolbarX"]<=1,saved_position
        req("resize",width=550,height=540 if args.narrow else 650)
        resized=shot("toolbar-resized")
        w2=resized["window"];footer_y=bounds(resized,id="AdventurePartyMoney")["y"]
        for id in ("DebugEnvironmentBadge","TrialSave","TrialRestore","TrialPoints","TrialTrace"):
            b=bounds(resized,id=id)
            assert w2["x"]<=b["x"] and b["x"]+b["width"]<=w2["x"]+w2["width"],(id,b,w2)
            assert w2["y"]<=b["y"] and b["y"]+b["height"]<=footer_y,(id,b,footer_y)
        req("resize",width=w["width"],height=w["height"])
        resized_back=shot("toolbar-resized-back")
        # Move the toolbar back to the top, clear of the conversation choices.
        drag(resized_back,w["width"]//2,52)
        top_bar=shot("toolbar-top")
        assert bounds(top_bar,id="DebugEnvironmentBadge")["y"]<w["y"]+115
        act(id="TrialSave");req("wait",id="DebugCheckpointName")
        req("set",id="DebugCheckpointName",value="Before-A");shot("save");act("保存")
        act("A");req("wait",name="OK",type="Button");shot("branch-a")
        act(id="TrialRestore");req("wait",name="復元",type="Button");act("キャンセル")
        req("wait",id="DebugCheckpointList",until="absent");req("wait",name="OK",type="Button")
        act(id="TrialTrace");req("select-window",title="イベント実行履歴");req("wait",id="TraceStatus")
        req("select-window",main=True);req("wait",id="TrialRestore");shot("tools")
        act(id="TrialRestore");req("wait",name="復元",type="Button");shot("confirm");act("復元")
        req("wait",name="B",type="Button");shot("restored")
        req("select-window",title="イベント実行履歴");req("wait",id="TraceStatus");shot("trace-preserved")
        assert req("close-secondary-window")["closed"]
        req("select-window",main=True)
        req("wait",id="TrialRestore");act("B");req("wait",name="OK",type="Button");shot("branch-b")
        act(id="TrialPoints");req("wait",id="DebugCheckpointList");select_named("Before-A")
        act(id="DebugCheckpointDelete");act("削除");req("wait",id="DebugCheckpointList");req("focus",id="DebugCheckpointName");req("key",key="Escape");req("wait",id="DebugCheckpointList",until="absent")
        assert not next(x for x in req("state",text=True)["controls"] if x["id"]=="TrialRestore")["enabled"]
        assert inn.read_bytes()==original
        print("PASS floating toolbar drag, resize, scene stability, save, restore, trace retained, delete and inn unchanged",flush=True)
        sys.exit(0)
    if args.camp_save:
        req("wait",name="Check",type="Button")
        act(id="AdventureCamp");shot("camp")
        for i in range(2):
            act("\u30bb\u30fc\u30d6");req("wait",name="\u4fdd\u5b58\u3057\u3066\u7d9a\u3051\u308b",type="Button")
            v=shot("camp-save-"+str(i))
            names=[x["name"] for x in v["controls"]]
            if not args.baseline:
                assert any("\u691c\u8a3c" in n and "\u8ffd\u52a0" in n for n in names),names
                assert not any("\u4e0a\u66f8\u304d" in n for n in names),names
            act("\u4fdd\u5b58\u3057\u3066\u7d9a\u3051\u308b")
        menu();req("wait",id="DebugCheckpointList");v=shot("camp-points")
        if not args.baseline:
            assert sum("名前付き · セーブ" in x["name"] for x in v["controls"] if x["type"]=="ListItem")==2,v
            req("key",key="Escape");req("wait",id="DebugCheckpointList",until="absent")
            area=path/"Area"/"1.xml"
            old=area.read_bytes()
            area.write_bytes(old.replace(b"Room",b"Test"))
            menu();req("wait",id="DebugCheckpointList");v=shot("changed")
            assert any("\u3053\u306e\u8a66\u884c\u4e2d" in x["name"] for x in v["controls"]),v
            req("key",key="Escape");req("wait",id="DebugCheckpointList",until="absent")
            area.write_bytes(old)
            menu();req("wait",id="DebugCheckpointList");v=shot("reverted")
            assert any("\u3053\u306e\u8a66\u884c\u4e2d" in x["name"] for x in v["controls"]),v
            select_named("\u30bb\u30fc\u30d6");act("\u5fa9\u5143");act("\u5fa9\u5143");req("wait",name="Check",type="Button");shot("clean-restored")
        assert inn.read_bytes()==original
        print("PASS camp save UI",flush=True)
        sys.exit(0)
    if args.variables:
        req("wait",name="Check",type="Button");shot("area")
        def open_variables():
            if args.narrow:req("resize",width=1600,height=900)
            act(id="TrialVariables");req("wait",id="DebugVariables")
            if args.narrow:req("resize",width=650,height=680)
        def choose(fragment):
            for percent in (None,0,50,100):
                if percent is not None:
                    try:req("scroll",id="DebugVariables",percent=percent);time.sleep(.2)
                    except AssertionError:continue
                v=req("state",text=True,bounds=True)
                rows=[r for r in v["controls"] if r["type"]=="ListItem" and fragment in r["name"]]
                if rows:
                    act(rows[0]["name"],kind="ListItem");return rows[0]["name"]
            raise AssertionError(f"missing variable {fragment}")
        def change():
            act("変更");req("wait",id="DebugVariables",until="absent");req("wait",name="Check",type="Button")
        def enabled():
            return next(c["enabled"] for c in req("state",text=True)["controls"] if c["name"]=="変更" and c["type"]=="Button")
        def boolean(fragment):
            open_variables();choose(fragment)
            req("wait",id="DebugVariableValue",type="ComboBox")
            act(id="DebugVariableValue");act("True",kind="ListItem");shot("variable-"+fragment);change()
            open_variables();assert "true" in choose(fragment).lower();act("キャンセル");req("wait",id="DebugVariables",until="absent")
        boolean("Safe")
        boolean("Switch")
        open_variables();choose("Stage");shot("variable-step")
        for invalid in ("-1", "3", "1.5", "oops"):
            req("set",id="InputBox",value=invalid);assert not enabled(),invalid
        req("set-range",id="DebugVariableValue",value=2);change()
        open_variables();assert choose("Stage").endswith("2");act("キャンセル");req("wait",id="DebugVariables",until="absent")
        open_variables();assert "9007199254740993.125" in choose("Decimal")
        req("set",id="DebugVariableValue",value="false");assert not enabled()
        req("set",id="DebugVariableValue",value="9007199254740995.375");assert enabled();shot("variable-decimal");change()
        open_variables();assert "9007199254740995.375" in choose("Decimal");act("キャンセル");req("wait",id="DebugVariables",until="absent")
        open_variables();choose("Words");req("wait",id="DebugVariableValue",type="Edit")
        req("set",id="DebugVariableValue",value='not "JSON"');shot("variable-text");change()
        open_variables();assert 'not "JSON"' in choose("Words");act("キャンセル");req("wait",id="DebugVariables",until="absent")
        req("wait",name="Check",type="Button");act("Check");req("wait",name="OK",type="Button");v=shot("edited")
        assert any("yes" in c["name"] for c in v["controls"]),v
        assert inn.read_bytes()==original
        print("PASS typed variable edit through actual UI; exact decimal and original inn preserved",flush=True)
        sys.exit(0)
    req("wait",name="A",type="Button");shot("trial")
    menu();req("wait",id="DebugCheckpointName");req("set",id="DebugCheckpointName",value="Before-A");shot("save")
    act("\u4fdd\u5b58");req("wait",name="A",type="Button")
    act("A");req("wait",name="OK",type="Button");shot("branch-a")
    menu();select_named("Before-A");shot("restore");act("\u5fa9\u5143");act("\u5fa9\u5143");req("wait",name="B",type="Button");shot("restored")
    act("B");req("wait",name="OK",type="Button");shot("branch-b")
    act("OK");req("wait",name="\u8cbc\u7d19\u3092\u898b\u308b",type="Button")
    assert inn.read_bytes()==original,"normal inn changed"
    assert (history.read_bytes() if history.exists() else None)==before_history,"normal history changed"
    assert (last.read_bytes() if last.exists() else None)==before_last,"last inn changed"
    act(id="InnOperationMenu");act(id="InnDebugCheckpoints");req("wait",id="DebugEnvironmentList");select_named("Replay");shot("environments");act("\u958b\u304f");req("wait",id="DebugCheckpointList")
    select_named("Before-A");act("\u5fa9\u5143");act("\u5fa9\u5143");req("wait",name="A",type="Button");shot("reopened")
    print("PASS: checkpoint save, restore, different branch, reopened, original inn unchanged",flush=True)
except Exception:
    try:shot("failure")
    except Exception:pass
    raise
finally:
    assert req("force-quit")["exited"];proc.stdin.close();proc.wait(timeout=15)

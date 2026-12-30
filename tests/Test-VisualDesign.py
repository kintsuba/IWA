"""Actual battle UI acceptance: identical hidden gauges, distinct target/inspection, light/dark and narrow."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from zipfile import ZipFile
from PIL import Image

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
dark = "--dark" in sys.argv
reference_art = "--reference-art" in sys.argv
large_text = "--large-text" in sys.argv
action_readout = "--action-readout" in sys.argv
sys.path.insert(0, str(root.parent / "CardWirthRE" / "tests"))
from card_visual_cues import make_fixture

scratch = root / "out" / ("visual-design-" + ("dark-" if dark else "light-") + uuid.uuid4().hex[:8])
inns = scratch / "Inns"
inns.mkdir(parents=True)
scenario = make_fixture(scratch / "Scenario" / "probe.wsn", battle=True, name="画面デザイン確認", dialogue=False)
with ZipFile(scenario) as z:
    files = {n:z.read(n) for n in z.namelist()}
if action_readout:
    # Keep an all-target attack; make the recovery card targetable for ally/self tests.
    files["ItemCard/02.xml"] = files["ItemCard/02.xml"].replace(b"Heal all", "旅の手当て".encode()).replace(b'allrange="True"', b'allrange="False"')
files["CastCard/01.xml"] = files["CastCard/01.xml"].replace(b"Enemy 1", "ゴブリン".encode()).replace(b"</Status>", b'<FaceUp duration="100"/></Status>')
files["CastCard/02.xml"] = files["CastCard/02.xml"].replace(b"Enemy 2", "ゴブリン".encode()).replace(b'>100</Life>', b'>80</Life>')
files["CastCard/03.xml"] = files["CastCard/02.xml"].replace(b"<Id>2</Id>", b"<Id>3</Id>").replace(b'>80</Life>', b'>35</Life>')
files["Battle/01.xml"] = files["Battle/01.xml"].replace(b"</EnemyCards>", b"<EnemyCard><Property><Id>3</Id></Property></EnemyCard></EnemyCards>")
# Bright original test background: scenario authors, not the client theme, own this layer.
from io import BytesIO
bg = Image.new("RGB",(632,420),(222,219,208))
data=BytesIO(); bg.save(data,format="PNG")
files["Material/Bright.png"]=data.getvalue()
if reference_art:
    # Optional local reference art for human comparison only. No assets are
    # checked into IWA, and the regular regression is entirely synthetic.
    classic = root.parent / "CardWirthRE" / "references" / "CardWirthPy" / "Scenario" / "Ask"
    bg = Image.open(classic / "交易都市リューン" / "交易都市リューン.jpg")
    data=BytesIO();bg.save(data,format="PNG")
    files["Material/Bright.png"]=data.getvalue()
    files["Material/Goblin.bmp"]=(classic / "ゴブリンの洞窟" / "ENMY＿ゴブリン.bmp").read_bytes()
    for i in range(1,4):
        key=f"CastCard/{i:02}.xml"
        files[key]=files[key].replace(b"</Property>",b"<ImagePath>Material/Goblin.bmp</ImagePath></Property>")
files["Summary.xml"]=files["Summary.xml"].replace(b"</Property>", "<Description>体力バー・選択中の手札・敵詳細の表示を確認します。\n同じ負傷区分の敵を見比べてください。</Description></Property>".encode("utf8"),1)
files["Area/01.xml"] = files["Area/01.xml"].replace(b"</Property>", b'</Property><BgImages><BgImage mask="False"><ImagePath>Material/Bright.png</ImagePath><Location left="0" top="0"/><Size width="632" height="420"/></BgImage></BgImages>',1)
with ZipFile(scenario,"w") as z:
    for n,data in files.items(): z.writestr(n,data)

settings = scratch / "settings.json"
config=dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
     OpenLastInn=False, ShareDiscordActivity=False, DarkMode=dark, NumericDisplay=0)
if large_text:
    config.update({role: {"scale":1.5} for role in ("status","input","cardCaption","body","listDetail")})
settings.write_text(json.dumps(config),encoding="utf8")
members=[dict(name=n,coupons={},level=10) for n in ("レオン","ミラ","エルナ","ローザ","セス","カイル")]
if reference_art:
    faces=root.parent/"CardWirthRE"/"references"/"CardWirthNext-1.60-15-run"/"CardWirthNext"/"Data"/"Face"
    paths=("Male-ADT/Male-ADT00.bmp","Female-ADT/Female-ADT01.bmp","Female-ADT/Female-ADT03.bmp",
           "Female-ADT/Female-ADT05.bmp","Male-OLD/Male-OLD00.bmp","Male-ADT/Male-ADT04.bmp")
    for member, path in zip(members,paths):
        image=Image.open(faces/path).convert("RGBA")
        image.putdata([(r,g,b,0 if (r,g,b)==(255,0,255) else a) for r,g,b,a in image.getdata()])
        data=BytesIO();image.save(data,format="PNG")
        member["source_profile"]=dict(portraits=[list(data.getvalue())])
(inns / "test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="画面確認の宿",
    party=dict(money=1200,backpack=[],members=members),
    adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=6)),encoding="utf8")

with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),
    "-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario.parent),
    "-FontSettings",str(settings)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root) as p:
    ready=json.loads(p.stdout.readline()); assert ready["ready"],ready
    print("artifacts:",scratch,flush=True)
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline()); assert r.get("ok"),(command,kw,r)
        return r.get("result")
    def act(name=None,kind=None,id=None):
        q={k:v for k,v in dict(name=name,type=kind,id=id).items() if v is not None}
        req("wait",**q); req("activate",**q); time.sleep(.35)
    def state(): return req("state",text=True,bounds=True)
    def shot(label):
        path=scratch/(label+".png");req("screenshot",path=str(path))
        return path
    def names(): return [c["name"] for c in state()["controls"]]
    def check_intents(path=None, friendly=False):
        view=state(); win=view["window"]
        controls={c["id"]:c["bounds"] for c in view["controls"] if c.get("id") and "bounds" in c}
        cards=[]; labels=[]
        for slot in range(6):
            card=controls[f"BattleMember{slot}"]; label=controls[f"BattleIntent{slot}"]
            gap=label["y"]-(card["y"]+card["height"])
            assert -1 <= gap <= 15, (slot,gap,card,label)
            assert abs(label["x"]+label["width"]/2-card["x"]-card["width"]/2)<=3, (slot,card,label)
            cards.append(card); labels.append(label)
        if friendly:
            # The friendly route must be visible below the labels, never over the text.
            with Image.open(path) as image:
                pixels=image.convert("RGB")
                top=round(min(b["y"] for b in labels)-win["y"])
                bottom=round(max(b["y"]+b["height"] for b in labels)-win["y"])
                left=round(cards[0]["x"]-win["x"]); right=round(cards[1]["x"]+cards[1]["width"]-win["x"])
                assert (157,230,222) not in pixels.crop((left,top,right,bottom)).getdata(), (top,bottom)
                assert (157,230,222) in pixels.crop((left,bottom,right,bottom+55)).getdata(), (top,bottom)
        return cards
    def intent():
        return next(c["name"] for c in state()["controls"] if c.get("id")=="BattleIntent0")
    def prompt():
        return next(c["name"] for c in state()["controls"] if c.get("id")=="BattlePrompt")
    def wait_prompt(*parts):
        end=time.monotonic()+8
        while time.monotonic()<end:
            value=prompt()
            if all(part in value for part in parts): return value
            time.sleep(.15)
        raise AssertionError((parts,value))
    def hand_id(name):
        return next(c["id"] for c in state()["controls"] if c.get("id","").startswith("BattleCard") and c.get("name")==name)
    def mode(label):
        act("設定", "Button")
        if "--baseline-mode" in sys.argv:
            act("画面","ListItem")
            act("ゲーム内の数値表示","ComboBox");act(label,"ListItem")
        else:
            # Debug is an unsaved operating mode. The normal preference is
            # selected only after turning off debug in the settings draft.
            if "一般" not in [c["name"] for c in state()["controls"]]: raise AssertionError("settings absent")
            act("一般","ListItem")
            control=next(c for c in state()["controls"] if c.get("id")=="DebugModeToggle")
            wanted = label=="デバッグ表示"
            # The checked state is exposed as TogglePattern by CheckBox;
            # track the last requested mode in this running test.
            if wanted != getattr(mode,"debug",False):
                req("activate",id="DebugModeToggle")
                mode.debug=wanted
            if not wanted:
                act("画面","ListItem")
                act("ゲーム内の数値表示","ComboBox");act(label,"ListItem")
        act("保存","Button")
        req("wait", id="BattleStartRound")
        time.sleep(.6)

    def check_hidden(path):
        view=state();win=view["window"]
        with Image.open(path) as im:
            colors=[]
            for id in ("BattleEnemy1","BattleEnemy2"):
                b=next(c["bounds"] for c in view["controls"] if c.get("id")==id)
                x,y,w,h=map(round,(b["x"]-win["x"],b["y"]-win["y"],b["width"],b["height"]))
                # Sample inside the last 20% of both bars. Both must remain entirely filled
                # with the same lime gradient even though their actual life differs.
                colors.append([im.convert("RGB").getpixel((x+int(w*.87),y+h-k)) for k in (5,9,13,16)])
            assert all(abs(a-b)<=2 for left,right in zip(colors[0],colors[1]) for a,b in zip(left,right)),colors
            assert all(g>r>b for r,g,b in colors[0]),colors
    try:
        req("resize",width=1100,height=760)
        act("スタート","Button");act("画面確認の宿","ListItem");act("入る","Button")
        act("貼紙を見る","Button");shot("board");act("依頼を受ける","Button")
        req("wait",id="BattleStartRound");time.sleep(1.0)
        initial=shot("standard")
        check_intents()
        assert "看破" in names() and "80/100" not in names() and "35/100" not in names(),names()
        check_hidden(initial)
        mode("デバッグ表示")
        assert "80/100" in names() and "35/100" in names(),names()
        shot("debug")
        mode("標準（数値を隠す）")
        check_hidden(shot("standard-again"))
        drain=hand_id("Drain")
        original=prompt()
        assert "レオンの手札" in original and "│" in original,original
        if action_readout:
            act(id=drain)
            wait_prompt("Drain","敵を選んでください")
            shot("pending-target")
            act(id="BattleCancelTarget")
            assert prompt()==original,(original,prompt())
            act(id=hand_id("Damage all"))
            req("wait",id="BattleStartRound")
            wait_prompt("Damage all","対象の指定なし")
            shot("whole-target")
            act(id=hand_id("旅の手当て"))
            wait_prompt("旅の手当て","味方を選んでください")
            act(id="BattleMember1")
            req("wait",id="BattleStartRound")
            wait_prompt("旅の手当て","→ ミラ")
            check_intents(shot("ally-target"), friendly=True)
            act(id=hand_id("旅の手当て"));act(id="BattleMember0")
            req("wait",id="BattleStartRound")
            wait_prompt("旅の手当て","→ 自分")
            act(id="BattleMember1")
            wait_prompt("ミラの手札","│")
            act(id="BattleMember0")
            wait_prompt("レオンの手札","旅の手当て","→ 自分")
            prior=prompt()
            act(id="BattleEscape")
            wait_prompt("戦闘からの逃走を試みますか？")
            act(id="BattleCancelTarget")
            assert prompt()==prior,(prior,prompt())
        act(id=drain);act(id="BattleEnemy2")
        req("wait",id="BattleStartRound")
        before=intent()
        assert "Drain" in before and "3." in before,before
        assigned_prompt=wait_prompt("レオンの手札","Drain","→ 3. ゴブリン")
        shot("target")
        act(id="BattleEnemyInspect0")
        req("wait",id="EnemyOwnedClose")
        shot("owned")
        act(id="EnemyNumericDetails")
        req("wait",id="InspectorClose")
        shot("different-inspection")
        # The panel must not obscure the assigned target when standard-width.
        opened=state()
        target=next((c["bounds"] for c in opened["controls"] if c.get("id")=="BattleEnemy2"),None)
        close=next(c["bounds"] for c in opened["controls"] if c.get("id")=="InspectorClose")
        if target is not None:
            assert target["x"]+target["width"]*.5 < close["x"]-270,(target,close)
        act(id="InspectorClose");time.sleep(.4)
        assert intent()==before,(before,intent())
        shot("target-restored")
        req("resize",width=750,height=600);time.sleep(.7)
        shot("narrow")
        check_intents()
        assert intent()==before
        assert prompt()==assigned_prompt,(assigned_prompt,prompt())
        req("resize",width=650,height=540);time.sleep(.6)
        shot("very-narrow")
        check_intents()
        assert prompt()==assigned_prompt
        view=state()
        bounds=next(c["bounds"] for c in view["controls"] if c["id"]=="BattleStartRound")
        win=view["window"]
        assert bounds["x"]+bounds["width"]<=win["x"]+win["width"]
        print("hidden unequal HP same bar, numeric debug, target/inspection separation, action readout and theme verified",flush=True)
    except Exception:
        try:
            shot("failure");(scratch/"failure-state.json").write_text(json.dumps(state(),ensure_ascii=False),encoding="utf8")
        except Exception:pass
        raise
    finally:
        assert req("force-quit")["exited"] is True

"""Cross-screen card presentation regression (#44).
Run with a Build-REIWA output. Uses generated assets and an isolated test inn.
"""
import argparse
from io import BytesIO
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from zipfile import ZipFile
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT.parent / "CardWirthRE" / "tests"))
from card_visual_cues import make_fixture, event
from next_combat_cards import classic_combat_card, life_motion

LONG = "銀の海と森を旅するロアンABCDEFGHIJKLMN"
LAST = "最後尾のとても長い冒険者XYZABCDEFGHIJK"
NAMES = ["レオン", LONG, "エルナ", "ローザ", "セス", LAST]
LONG_CARD = "非常に長い名前の旅人の回復薬ABCDEFGHIJKLMNOPQRSTUVWXYZ"
DIMS = ((955,700),(500,600))
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("app",type=Path)
parser.add_argument("--dark",action="store_true")
parser.add_argument("--large-text",action="store_true")
parser.add_argument("--physical",action="store_true",help="also exercise real mouse/keyboard input on the isolated IWA window")
parser.add_argument("--pause-input",action="store_true",help="pause before physical input until the test window is in the foreground (create input-ready file in artifacts)")
parser.add_argument("--only",choices=["formation","adventure","inventory"],help="focus a follow-up on a specific screen")
args=parser.parse_args()
app=args.app.resolve()
run=ROOT/"out"/("card-regression-"+uuid.uuid4().hex[:8])
inns=run/"Inns"; inns.mkdir(parents=True)
scenario=make_fixture(run/"Scenario"/"probe.wsn",battle=True,name="共通カード確認",dialogue=False)
with ZipFile(scenario) as z:
    files={n:z.read(n) for n in z.namelist()}
# Keep the field alive until the player explicitly enters battle.
area=files["Area/01.xml"].decode().replace('<Start type="Battle" id="1"/>',"")
area=area.replace("</Area>", '<MenuCards spreadtype="Auto"><MenuCard><Property><Name>戦闘へ</Name><ImagePath>Material/Probe.bmp</ImagePath></Property>'+event('<Start type="Battle" id="1"/>')+'</MenuCard><MenuCard><Property><Name>長い旅路を記した遠くの街への道ABCDEFGHIJKLM</Name></Property>'+event('<Talk type="Message"><Text>旅路の案内</Text></Talk>')+'</MenuCard></MenuCards></Area>')
files["Area/01.xml"]=area.encode()
files["ItemCard/02.xml"]=files["ItemCard/02.xml"].replace(b"Heal all",LONG_CARD.encode()).replace(b'allrange="True"',b'allrange="False"')
files["CastCard/01.xml"]=files["CastCard/01.xml"].replace(b"Enemy 1","看破済みの敵".encode()).replace(b"</Status>",b'<FaceUp duration="100"/></Status>')
files["CastCard/02.xml"]=files["CastCard/02.xml"].replace(b"Enemy 2","未看破の敵".encode()).replace(b'>100</Life>',b'>35</Life>')
with ZipFile(scenario,"w") as z:
    for n,data in files.items():z.writestr(n,data)
def portrait(i):
    im=Image.new("RGBA",(95,130),((32+i*25)%255,100,145,255))
    d=ImageDraw.Draw(im);d.ellipse((20,12,75,67),fill=(221,188,147));d.rectangle((15,82,80,129),fill=(90,65+i*20,35))
    buf=BytesIO();im.save(buf,format="PNG")
    return {"portraits":[list(buf.getvalue())]}
def card(name,idx,qty=1,uses=None):
    c=dict(kind="classic_item",id=idx,name=name,quantity=qty,origin=str(run),
           classic_wid=list(classic_combat_card(3,name,2,life_motion(0,0,2),card_id=idx,keycode="リサイクル" if uses==0 else "")))
    if uses is not None:c["remaining_uses"]=uses
    return c
members=[]
for i,n in enumerate(NAMES):
    member=dict(name=n,level=10,coupons={})
    if i!=2:member["source_profile"]=portrait(i)
    members.append(member)
members[0]["items"]=[card("所有カード確認",9)]
fixture=dict(format="reiwa-cardwirth-inn",version=8,name="共通カード確認の宿",last_adventurer_id=7,
    party=dict(money=1000,backpack=[card("薬",1,2),card(LONG_CARD,2)]+[card(f"旅の薬{i}",i,uses=0 if i==3 else None) for i in range(3,9)],members=members),
    shared_money=4000,adventurers=[dict(name="待機の冒険者",level=3,coupons={},registration=dict(id=7,profile=dict(sex="男性",age="若者",aptitude="標準型",traits=[],portrait=None)),source_profile=portrait(7))])
save=inns/"test.json";save.write_text(json.dumps(fixture,ensure_ascii=False),encoding="utf8")
settings=run/"settings.json"
cfg=dict(PlayMusic=False,PlayEffects=False,OpenLastInn=False,ShareDiscordActivity=False,InnAutoSave=True,DarkMode=args.dark,NumericDisplay=0)
if args.large_text:cfg.update({r:{"scale":1.5} for r in ("status","input","cardCaption","body","listDetail")})
settings.write_text(json.dumps(cfg),encoding="utf8")

probe=subprocess.run([str(app.parent/"cardwirth-engine.exe")],input=json.dumps(dict(version=1,command="inn_preflight",inn_path=str(save)))+"\n",encoding="utf8",capture_output=True,check=True)
assert json.loads(probe.stdout)["result"]["compatible"],probe.stdout
records=[]
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario.parent),"-FontSettings",str(settings)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=ROOT) as p:
    ready=json.loads(p.stdout.readline());assert ready["ready"],ready
    print("artifacts:",run,flush=True)
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline());assert r["ok"],(command,kw,r)
        return r.get("result")
    def state():
        for i in range(4):
            try:return req("state",text=True,bounds=True)
            except AssertionError as e:
                if i==3 or "null-valued expression" not in str(e):raise
                time.sleep(.15)
    def act(name=None,id=None,kind="Button"):
        q={"id":id} if id else dict(name=name,type=kind)
        req("wait",**q);req("activate",**q);time.sleep(.35)
    def get(name=None,id=None,kind=None,view=None):
        view=view or state()
        cs=[c for c in view["controls"] if (c["id"]==id if id is not None else c["name"]==name) and (kind is None or c["type"]==kind) and c.get("bounds",{}).get("height",0)>0]
        assert cs,(name,id,kind,[(c["name"],c["id"],c["type"]) for c in view["controls"]])
        return cs[0]
    def center(c,v):
        b=c["bounds"];w=v["window"]
        return dict(x=round(b["x"]+b["width"]/2-w["x"]),y=round(b["y"]+b["height"]/2-w["y"]))
    def pointer(command,name=None,id=None,kind=None):
        v=state();c=get(name,id,kind,v);req(command,**center(c,v));time.sleep(.45)
    def resize(w,h):
        req("resize",width=w,height=h);time.sleep(.55)
        v=state();assert (round(v["window"]["width"]),round(v["window"]["height"]))==(w,h),v["window"]
    def shot(label,checks=()):
        v=state()
        req("screenshot",path=str(run/(label+".png")))
        data=[]
        for name,id,kind,role in checks:
            c=get(name,id,kind,v);b=c["bounds"]
            # UIA may clip scroll content; only measure a fully visible card.
            ratio=95/130 if role=="person" else 80/110
            assert abs(b["width"]-b["height"]*ratio)<=2.5,(label,c,role)
            data.append(dict(name=c["name"],id=c["id"],role=role,width=b["width"],height=b["height"],enabled=c["enabled"]))
        records.append(dict(label=label,dimensions=v["window"],cards=data))
        (run/"measurements.json").write_text(json.dumps(records,ensure_ascii=False,indent=2),encoding="utf8")
        print(label,[(d["name"],round(d["width"]),round(d["height"])) for d in data],flush=True)
        return v
    def check(name,role="card",id=None,kind="Button"):
        return(name,id,kind,role)
    def pair(stage,checks):
        for w,h in DIMS:
            resize(w,h);shot(f"{stage}-{w}",checks)
    def back():
        act("戻る")
    def foreground_checkpoint():
        if not args.pause_input:return
        print("Select only the test IWA window, then create",run/"input-ready",flush=True)
        deadline=time.monotonic()+90
        while time.monotonic()<deadline and not (run/"input-ready").is_file():time.sleep(.2)
        assert (run/"input-ready").is_file(),"No confirmation the test window was selected"
        (run/"input-ready").unlink()
    def hover_focus(name,kind="Button",id=None):
        v=state();c=get(name,id,kind,v);before=c["bounds"]
        pointer("hover",name,id,kind);time.sleep(.8)
        assert get(name,id,kind)["bounds"]==before
        shot("hover-"+str(len(records)))
        q={"id":id} if id else dict(name=name,type=kind)
        req("focus",**q);req("wait",until="focused",**q);time.sleep(.6)
        assert get(name,id,kind)["bounds"]==before
        shot("focus-"+str(len(records)))
    try:
        if not args.only:pair("title",[check("スタート"),check("終了")])
        resize(955,700);act("スタート");act(fixture["name"],kind="ListItem");act("入る")
        if args.only in (None,"formation"):
            pair("inn",[check("パーティ編成"),check("貼紙を見る"),check(NAMES[0],"person"),check(LONG,"person"),check(LAST,"person")])
            resize(955,700)
            act("パーティ編成")
            pair("formation",[check(NAMES[0],"person"),check(LONG,"person"),check(LAST,"person")])
            for w in (760,950,955):
                resize(w,700);act(LONG);shot(f"formation-selected-{w}",[check(LONG,"person")])
            if args.physical:
                foreground_checkpoint()
                hover_focus(LONG)
                req("focus",name=LONG,type="Button")
                for _ in range(35):
                    req("key",key="Tab");time.sleep(.12)
                    if any(c["id"]=="FormationMemberNext" and c.get("hasFocus") for c in state()["controls"]):break
                else:raise AssertionError("Keyboard did not reach move-next")
                req("key",key="Space");time.sleep(.8)
                assert any(c["id"]=="FormationMemberNext" and c.get("hasFocus") for c in state()["controls"])
                req("key",key="Space");time.sleep(.8)
            else:
                act(id="FormationMemberNext");act(id="FormationMemberNext")
            moved=json.loads(save.read_text(encoding="utf8"))["party"]["members"]
            assert moved[3]["name"]==LONG,[m["name"] for m in moved]
            act(id="FormationMemberPrevious");act(id="FormationMemberPrevious")
            if args.physical:
                v=state();start=center(get(LONG,kind="Button",view=v),v);end=center(get(NAMES[3],kind="Button",view=v),v)
                req("drag",**start,endX=end["x"],endY=end["y"]);time.sleep(.6)
                moved=json.loads(save.read_text(encoding="utf8"))["party"]["members"]
                assert moved[3]["name"]==LONG,[m["name"] for m in moved]
                act(id="FormationMemberPrevious");act(id="FormationMemberPrevious")
            # Remove/re-enlist the same member, preserving all six for the later screens.
            act(id="FormationMemberRemove");time.sleep(.7)
            v=state()
            enlist=next(c for c in v["controls"] if c["name"]==LONG+"を編入" and c["type"]=="Button")
            shot("formation-removed")
            act(id=enlist["id"])
            assert len(json.loads(save.read_text(encoding="utf8"))["party"]["members"])==6
            back()
        if args.only == "formation":
            print("PASS formation",flush=True);sys.exit(0)
        if args.only != 'adventure':
            act("荷物袋")
            fund_widths=[]
            for w,h in DIMS:
                resize(w,h);view=shot(f"inventory-{w}",[check(None,id="inventory-bag-item-0")])
                button=get("資金の振り分け",kind="Button",view=view)
                fund_widths.append(button["bounds"]["width"]/get(id="inventory-bag-item-0",view=view)["bounds"]["width"])
            assert min(fund_widths)>0 and max(fund_widths)-min(fund_widths)<=0.04,(fund_widths,args.large_text)
            resize(955,700)
            if not any(c["id"]=="inventory-member-0-item-0" and c["type"]=="Button" for c in state()["controls"]):
                act("仲間の所有カード")
            shot("inventory-owned-955",[check(None,id="inventory-member-0-item-0")])
            # A shorter window at 150% deliberately clips the scrollable
            # item; use enough height to measure the complete card.
            resize(500,680)
            if not any(c["id"]=="inventory-member-0-item-0" and c["type"]=="Button" for c in state()["controls"]):
                act("仲間の所有カード")
            shot("inventory-owned-500",[check(None,id="inventory-member-0-item-0")])
            act("共有の荷物袋")
            resize(955,700)
            # Check current accessible card identities; the long name may be sorted.
            v=state();long_cards=[c for c in v["controls"] if c["id"].startswith("inventory-bag-") and LONG_CARD in c["name"] and c["type"]=="Button"]
            assert long_cards,v
            if args.physical:
                foreground_checkpoint()
                hover_focus(None,id=long_cards[0]["id"])
                pointer("right-click",id=long_cards[0]["id"])
                shot("inventory-context")
                req("key",key="Escape");time.sleep(.25)
                v=state();source=center(get(id="inventory-bag-item-0",view=v),v);dest=center(get(id="InventoryPocketMember0",view=v),v)
                req("drag",**source,endX=dest["x"],endY=dest["y"]);time.sleep(.9)
                data=json.loads(save.read_text(encoding="utf8"))["party"]
                assert any(c.get("name")=="薬" for c in data["members"][0]["items"]),data["members"][0]
                # Return via the physical drag to a visible shared card.
                v=state();owned=next(c for c in v["controls"] if c["id"].startswith("inventory-member-0-item-") and c["name"]=="薬")
                source=center(owned,v);dest=center(get(id="inventory-bag-item-0",view=v),v)
                req("drag",**source,endX=dest["x"],endY=dest["y"]);time.sleep(.9)
                data=json.loads(save.read_text(encoding="utf8"))["party"]
                assert sum(c["quantity"] for c in data["backpack"] if c.get("name")=="薬")==2
            act("宿へ戻る")
        if args.only == 'inventory':
            print("PASS inventory",flush=True);sys.exit(0)
        act("貼紙を見る");act("共通カード確認",kind="ListItem")
        if not any(c["name"]=="依頼を受ける" and c["type"]=="Button" and c["enabled"] for c in state()["controls"]):
            act("詳細")
        act("依頼を受ける")
        pair("adventure",[check("戦闘へ"),check("長い旅路を記した遠くの街への道ABCDEFGHIJKLM")])
        resize(955,700);act(id="AdventureCamp")
        pair("camp",[check("パーティ情報")])
        resize(955,700);act(id="AdventureTable")
        act("戦闘へ");req("wait",id="BattleStartRound")
        pair("battle",[check(None,"person",id="BattleMember0",kind=None),check(None,"person",id="BattleEnemy0",kind=None),check(None,id="BattleCard0",kind=None)])
        resize(955,700)
        v=state()
        assert not any(c["name"] in ("35/100","100/100") or c["id"]=="BattleEnemyInspect1" for c in v["controls"])
        hand=next(c for c in v["controls"] if c["id"].startswith("BattleCard") and LONG_CARD in c["name"])
        if args.physical:
            foreground_checkpoint()
            hover_focus(None,id=hand["id"],kind=None)
        act(id=hand["id"]);req("wait",id="BattleCancelTarget")
        assert "味方を選んでください" in get(id="BattlePrompt")["name"]
        assert all(get(id=f"BattleMember{i}")["enabled"] for i in range(6))
        assert not get(id="BattleEnemy1")["enabled"]
        for w,h in DIMS:
            resize(w,h);shot(f"battle-target-{w}",[check(None,"person",id="BattleMember0",kind=None)])
        act(id="BattleCancelTarget")
        req("wait",id="BattleCancelTarget",until="absent")
        shot("battle-restored")
        print("PASS cross-screen card regression",flush=True)
    except Exception:
        try:
            (run/"failure.json").write_text(json.dumps(state(),ensure_ascii=False,indent=2),encoding="utf8")
            req("screenshot",path=str(run/"failure.png"))
        except Exception:pass
        raise
    finally:
        assert req("force-quit")["exited"];p.wait(timeout=15)

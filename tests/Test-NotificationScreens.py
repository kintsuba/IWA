"""Verify the shared, floating notification on snapshot and inventory screens using real operations."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import Image

root = Path(__file__).resolve().parents[1]
app = Path(sys.argv[1]).resolve()
run = root / "out" / ("notification-screens-" + uuid.uuid4().hex[:8])
inns, scenarios = run / "Inns", run / "Scenario"
inns.mkdir(parents=True); scenarios.mkdir()
(run / "settings.json").write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=True,
    OpenLastInn=False, ShareDiscordActivity=False, DarkMode="--dark" in sys.argv)), encoding="utf8")
fonts = run / "fonts.json"; fonts.write_text(json.dumps({role:{"scale":1.5} for role in
    ("heading","input","status","button","listDetail","listItem","tab","body","fieldLabel")} if "--large-text" in sys.argv else {}),encoding="utf8")
sys.path.insert(0, str(root.parent / "CardWirthRE" / "tests"))
from next_combat_cards import classic_combat_card, life_motion
data = classic_combat_card(3,"試験薬",2,life_motion(0,0,2),card_id=1)
card = dict(kind="classic_item",id=1,name="試験薬",quantity=1,origin=str(run),classic_wid=list(data))
(inns/"test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=8,name="通知試験宿",
    party=dict(money=100,backpack=[card],members=[dict(name="リサ",coupons={},level=3)]),
    adventurers=[],storage=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding="utf8")
print("artifacts:",run,flush=True)
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(app),
    "-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],
    stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root) as p:
    assert json.loads(p.stdout.readline())["ready"]
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline());assert r.get("ok"),(command,kw,r);return r["result"]
    def act(name=None, id=None, typ="Button"):
        q={"id":id} if id else {"name":name,"type":typ}
        req("wait",**q);req("activate",**q);time.sleep(.2)
    def state():return req("state",text=True,bounds=True)
    def shot(name):
        time.sleep(.3);view=state();req("screenshot",path=str(run/(name+".png")))
        (run/(name+".json")).write_text(json.dumps(view,ensure_ascii=False),encoding="utf8")
        if name != "failure":
            close=next((c for c in view["controls"] if c.get("id")=="CloseButton"),None)
            if close:
                b,w=close["bounds"],view["window"]
                assert 20 <= w["x"]+w["width"]-b["x"]-b["width"] <= 80,(b,w)
                assert b["y"]>=w["y"]+w["height"]*.5,(b,w)
                message=next((c for c in view["controls"] if c.get("id")=="Message" and c["type"]=="Text"),None)
                if message and name in ("snapshot-shown","inventory-shown"):
                    mb=message["bounds"]
                    x,y,r,bt=map(round,(mb["x"]-w["x"],mb["y"]-w["y"],mb["x"]-w["x"]+mb["width"],mb["y"]-w["y"]+mb["height"]))
                    im=Image.open(run/(name+".png")).convert("RGB")
                    ink=[yy for xx in range(x,r) for yy in range(y,bt)
                         if (sum(im.getpixel((xx,yy)))/3>165 if "--dark" in sys.argv else sum(im.getpixel((xx,yy)))/3<135)]
                    assert ink,(name,mb)
                    expected=b["y"]-w["y"]+(b["height"]-1)/2
                    assert abs((min(ink)+max(ink))/2-expected)<=2.5,(name,ink[0],min(ink),max(ink),expected)
        print(name,flush=True);return view
    def bounds(v,name):
        return next(c["bounds"] for c in v["controls"] if c.get("name")==name)
    def same(before,after,name):
        assert all(abs(bounds(before,name)[key]-bounds(after,name)[key])<=1 for key in ("x","y","width","height")),(name,bounds(before,name),bounds(after,name))
    try:
        req("resize",width=1600,height=900)
        act("スタート");act("通知試験宿",typ="ListItem");act("入る");act("セーブ")
        req("wait",name="セーブする",type="Button");before=shot("snapshot-before")
        act("セーブする");req("wait",name="#01 にセーブしました。",type="Text")
        during=shot("snapshot-shown");same(before,during,"セーブする")
        act(id="CloseButton");req("wait",name="#01 にセーブしました。",type="Text",until="absent")
        after=shot("snapshot-hidden");same(during,after,"セーブする")
        act("宿へ戻る");act("カード置場")
        req("wait",id="inventory-bag-item-0")
        shot("inventory-before")
        act(id="inventory-bag-item-0")
        popup=shot("inventory-action")
        move=next(c["name"] for c in popup["controls"] if c["type"]=="Button" and "預ける" in c["name"])
        act(move);req("wait",name="「試験薬」をカード置場に預けました。",type="Text")
        shown=shot("inventory-shown")
        act(id="CloseButton");req("wait",name="「試験薬」をカード置場に預けました。",type="Text",until="absent")
        hidden=shot("inventory-hidden")
        same(shown,hidden,"宿へ戻る")
        req("resize",width=650,height=540);shot("inventory-narrow")
        act(id="inventory-storage-item-0")
        popup=shot("inventory-narrow-action")
        move=next(c["name"] for c in popup["controls"] if c["type"]=="Button" and "引き出す" in c["name"])
        act(move);req("wait",name="「試験薬」を荷物袋へ引き出しました。",type="Text")
        shot("inventory-narrow-notice");act(id="CloseButton")
        req("wait",name="「試験薬」を荷物袋へ引き出しました。",type="Text",until="absent")
        print("PASS",flush=True)
    except Exception:
        try:shot("failure")
        except Exception:pass
        raise
    finally:
        assert req("force-quit")["exited"] is True

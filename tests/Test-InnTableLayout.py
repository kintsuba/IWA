"""An empty inn and a populated inn must keep the same table layout."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import Image, ImageChops

root=Path(__file__).resolve().parents[1]
app=Path(sys.argv[1]).resolve()
dark="--dark" in sys.argv
run=root/"out"/("inn-layout-"+uuid.uuid4().hex[:8])
inns=run/"Inns"
scenarios=run/"Scenario"
inns.mkdir(parents=True)
scenarios.mkdir()
settings=run/"settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,
    DarkMode=dark,OpenLastInn=False,ShareDiscordActivity=False)),encoding="utf8")
for name,count in (("空の宿",0),("員の宿",1),("六の宿",6)):
    party=dict(money=0,backpack=[])
    if count: party["members"]=[dict(name=f"仲間{i+1}",coupons={},level=2) for i in range(count)]
    data=dict(format="reiwa-cardwirth-inn",version=7,name=name,party=party,
        shared_money=4000,last_adventurer_id=count,adventurers=[])
    (inns/f"{count}.json").write_text(json.dumps(data),encoding="utf8")
menus=("パーティ編成","アルバム","冒険の再開","冒険者のギルド","貼紙を見る","カード置場","情報屋","セーブ","宿を出る")
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),
    "-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),
    "-FontSettings",str(settings)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,
    encoding="utf8",cwd=root) as p:
    ready=json.loads(p.stdout.readline());assert ready["ready"],ready
    print("artifacts:",run,flush=True)
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline());assert r["ok"],(command,kw,r)
        return r.get("result")
    def act(name,kind="Button"):
        req("wait",name=name,type=kind);req("activate",name=name,type=kind);time.sleep(.45)
    def capture(count,width):
        time.sleep(.5)
        req("wait",name="パーティ編成",type="Button")
        view=req("state",bounds=True)
        win=view["window"]
        boxes={}
        for name in menus:
            b=next(c["bounds"] for c in view["controls"] if c["type"]=="Button" and c["name"]==name)
            boxes[name]=tuple(round(v) for v in (b["x"]-win["x"],b["y"]-win["y"],b["width"],b["height"]))
        assert any(c["name"]=="荷物袋" and c["type"]=="Button" for c in view["controls"]) == (count>0)
        req("screenshot",path=str(run/f"{width}-{count}.png"))
        return boxes
    try:
        req("resize",width=1600,height=900)
        act("スタート")
        dims=((1600,900),(1120,790),(1000,720),(650,540))
        expected={}
        for name,count in (("空の宿",0),("員の宿",1),("六の宿",6)):
            req("resize",width=1600,height=900)
            act(name,"ListItem");act("入る")
            for width,height in dims:
                req("resize",width=width,height=height)
                actual=capture(count,width)
                if count==0:
                    expected[width]=actual
                else:
                    for menu,box in actual.items():
                        old=expected[width][menu]
                        assert max(abs(a-b) for a,b in zip(box,old))<=2,(count,width,menu,old,box)
                    # The illustration is to the left of the first card in these layouts.
                    # Compare its interior pixels, not merely the neighboring button bounds.
                    x,y,w,h=expected[width]["パーティ編成"]
                    scale=w/132
                    cx=x-round(160*scale)
                    cy=y+h+round(7*scale)
                    region=(cx-round(80*scale),cy-round(54*scale),cx+round(80*scale),cy+round(54*scale))
                    a=Image.open(run/f"{width}-0.png").convert("RGB").crop(region)
                    b=Image.open(run/f"{width}-{count}.png").convert("RGB").crop(region)
                    assert all(hi<=2 for lo,hi in ImageChops.difference(a,b).getextrema()),(count,width,region)
                print(count,width,actual["パーティ編成"],flush=True)
            req("resize",width=1600,height=900)
            act("宿を出る");req("wait",name="入る",type="Button")
        print("Menu layout stable for empty, one and six members.",flush=True)
    except Exception:
        try: req("screenshot",path=str(run/"failure.png"))
        except Exception: pass
        raise
    finally:
        assert req("force-quit")["exited"];p.wait(timeout=15)

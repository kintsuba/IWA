"""Check the optical alignment of the portrait action glyphs in real screenshots."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import Image

root=Path(__file__).resolve().parents[1]
app=Path(sys.argv[1]).resolve()
dark="--dark" in sys.argv
large="--large-text" in sys.argv
baseline="--baseline" in sys.argv
run=root/"out"/("portrait-actions-"+uuid.uuid4().hex[:8])
inns=run/"Inns"
scenarios=run/"Scenario"
inns.mkdir(parents=True)
scenarios.mkdir()
settings=run/"settings.json"
cfg=dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,DarkMode=dark,
         OpenLastInn=False,ShareDiscordActivity=False)
if large:
    cfg["button"]={"scale":1.5}
settings.write_text(json.dumps(cfg),encoding="utf8")
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),
    "-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),
    "-FontSettings",str(settings)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,
    text=True,encoding="utf8",cwd=root) as p:
    ready=json.loads(p.stdout.readline());assert ready["ready"],ready
    print("artifacts:",run,flush=True)

    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline());assert r["ok"],(command,kw,r)
        return r.get("result")

    def act(name,kind="Button"):
        req("wait",name=name,type=kind);req("activate",name=name,type=kind);time.sleep(.3)

    def capture(label):
        time.sleep(.5)
        view=req("state",bounds=True)
        win=view["window"]
        path=run/(label+".png")
        req("screenshot",path=str(path))
        pixels=Image.open(path).convert("RGB")
        for name in ("顔画像の一覧","画像を選ぶ…"):
            b=next(c["bounds"] for c in view["controls"] if c["type"]=="Button" and c["name"]==name)
            x,y,w,h=map(round,(b["x"]-win["x"],b["y"]-win["y"],b["width"],b["height"]))
            assert w>55 and h>=28,(label,name,b)
            scale=min(1,h/36)
            def center(left,right):
                rows=[]
                for yy in range(y+4,y+h-4):
                    for xx in range(left,right):
                        rgb=pixels.getpixel((xx,yy))
                        if (sum(rgb)/3>150 if dark else sum(rgb)/3<130):
                            rows.append(yy)
                assert rows,(label,name,b,left,right)
                return (min(rows)+max(rows))/2
            # The glyph is 20px wide, with a five-pixel gap before the label.
            icon=center(x+round(8*scale),x+round(30*scale))
            text=center(x+round(34*scale),x+w-round(6*scale))
            diff=icon-text
            print(label,name,"icon",icon-y,"label",text-y,"offset",diff,flush=True)
            if not baseline:
                assert abs(diff)<=2.0,(label,name,diff)
    try:
        req("resize",width=1600,height=900)
        act("スタート");act("宿を新規作成")
        req("set",name="宿の名前",type="Edit",value="顔画像確認の宿")
        act("作成");act("顔画像確認の宿","ListItem");act("入る");act("パーティ編成");act("新規登録")
        req("wait",name="顔画像の一覧",type="Button")
        capture("wide")
        if not baseline:
            req("resize",width=650,height=600)
            # The narrow form has a jump to the portrait block below the basic fields.
            controls=req("state")["controls"]
            jump=next(c for c in controls if c["type"]=="Button" and c["name"].startswith("顔画像") and c["name"] not in ("顔画像の一覧","顔画像を解除"))
            act(jump["name"])
            req("wait",name="画像を選ぶ…",type="Button")
            capture("narrow")
        act("中止")
    except Exception:
        try: req("screenshot",path=str(run/"failure.png"))
        except Exception: pass
        raise
    finally:
        assert req("force-quit")["exited"];p.wait(timeout=15)

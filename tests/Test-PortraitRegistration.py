"""Register, reject unreadable art, clear, and reopen an isolated inn."""
import argparse, hashlib, json, subprocess, time, uuid
from pathlib import Path
from PIL import Image, ImageDraw
ROOT=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser(description=__doc__);p.add_argument("app",type=Path);p.add_argument("--baseline",action="store_true");p.add_argument("--narrow",action="store_true");p.add_argument("--persist",action="store_true");args=p.parse_args()
run=ROOT/"out"/("portrait-registration-"+uuid.uuid4().hex[:8]);inns=run/"Inns";inns.mkdir(parents=True);scenarios=run/"Scenario";scenarios.mkdir()
catalog=run/"Portraits"/"Common";catalog.mkdir(parents=True)
good=catalog/"000-portrait.bmp";im=Image.new("RGB",(74,94),(0,255,0));ImageDraw.Draw(im).rectangle((10,10,63,83),fill=(232,19,77));im.save(good)
bad=catalog/"001-broken.png";bad.write_bytes(b"bad-image")
source_hash=hashlib.sha256(good.read_bytes()).hexdigest()
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow,HasFolderSettings=True)),"utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({r:dict(scale=1.5) for r in ("body","heading","button","input","label")} if args.narrow else {}),"utf8")
print("artifacts:",run,flush=True)
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=ROOT) as proc:
    ready=json.loads(proc.stdout.readline());assert ready["ready"],ready
    def req(command,**kw):
        proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush()
        result=json.loads(proc.stdout.readline());assert result.get("ok"),(command,kw,result);return result["result"]
    def act(name,typ="Button"):
        req("wait",name=name,type=typ);req("activate",name=name,type=typ);time.sleep(.3)
    def capture(label):
        time.sleep(.7);path=run/(label+".png");req("screenshot",path=str(path));return Image.open(path).convert("RGB")
    def count(im,c):return sum(n for n,color in im.getcolors(20000000) if color==c)
    try:
        req("resize",width=650 if args.narrow else 1300,height=600 if args.narrow else 900)
        act("スタート");act("宿を新規作成");req("set",name="宿の名前",type="Edit",value="Portrait registration");act("作成")
        act("Portrait registration","ListItem");act("入る");act("パーティ編成");act("新規登録")
        if args.narrow:
            jump=next(c for c in req("state")["controls"] if c["type"]=="Button" and c["name"].startswith("顔画像") and c["name"] not in ("顔画像の一覧","顔画像を解除"))
            act(jump["name"])
        current=capture("selected")
        assert count(current,(232,19,77))>100, "fixture did not load"
        if not args.baseline:
            assert count(current,(0,255,0))==0
            act("次の顔画像");rejected=capture("broken-rejected")
            assert count(rejected,(232,19,77))>100,"valid selection lost"
        act("顔画像を解除");cleared=capture("cleared")
        assert count(cleared,(232,19,77))==0
        control=next(c for c in req("state")["controls"] if c["name"]=="顔画像を解除" and c["type"]=="Button")
        assert not control["enabled"],control
        act("次の顔画像");reselected=capture("reselected");assert count(reselected,(232,19,77))>100
        assert hashlib.sha256(good.read_bytes()).hexdigest()==source_hash
        if args.persist:
            def register(name):
                req("set",name="名前",type="Edit",value=name)
                act("次へ");act("次へ");act("登録");req("wait",name="新規登録",type="Button")
                time.sleep(.7)
            register("With portrait")
            act("新規登録")
            if args.narrow:
                jump=next(c for c in req("state")["controls"] if c["type"]=="Button" and c["name"].startswith("顔画像") and c["name"] not in ("顔画像の一覧","顔画像を解除"));act(jump["name"])
            req("wait",name="顔画像を解除",type="Button")
            act("顔画像を解除")
            register("Without portrait")
            capture("registered")
            data=json.loads(next(inns.glob("*.json")).read_text("utf8"))
            people={m["name"]:m["registration"]["profile"].get("portrait") for m in data["adventurers"]}
            assert people["Without portrait"] is None,people
            copied=run/"Portraits"/people["With portrait"]
            assert hashlib.sha256(copied.read_bytes()).hexdigest()==source_hash
        else:
            act("中止")
    finally:
        assert req("force-quit")["exited"];proc.wait(timeout=15)

if args.persist:
    # A fresh process must recreate the two portraits from the saved inn.
    with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=ROOT) as proc:
        ready=json.loads(proc.stdout.readline());assert ready["ready"],ready
        try:
            req("resize",width=1300,height=900)
            act("スタート");act("Portrait registration","ListItem");act("入る");act("パーティ編成")
            req("wait",name="With portraitを編入",type="Button")
            req("wait",name="Without portraitを編入",type="Button")
            im=capture("reopened")
            assert count(im,(232,19,77))>30
            assert count(im,(0,255,0))==0
        finally:
            assert req("force-quit")["exited"];proc.wait(timeout=15)

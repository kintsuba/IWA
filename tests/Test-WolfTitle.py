"""Optional real-scenario reproduction for a locally supplied copy of the wolf scenario.

No scenario assets are bundled by this test. Use the local authorized copy.
"""
import argparse,json,subprocess,time,uuid
from pathlib import Path

ROOT=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser(description=__doc__)
p.add_argument("app",type=Path)
p.add_argument("library",type=Path)
p.add_argument("--narrow",action="store_true")
args=p.parse_args()
library=args.library.resolve();assert library.is_dir(),library
run=ROOT/"out"/("wolf-title-"+uuid.uuid4().hex[:8]);inns=run/"Inns";inns.mkdir(parents=True)
(inns/"test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="タイトル確認",
    party=dict(money=0,backpack=[],members=[dict(name="冒険者1",level=6,coupons={}),dict(name="冒険者2",level=6,coupons={})]),
    adventurers=[]),ensure_ascii=False),encoding="utf8")
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,
    ShareDiscordActivity=False,DarkMode=args.narrow,HasFolderSettings=True)),encoding="utf8")
fonts=run/"fonts.json"
fonts.write_text(json.dumps({r:{"scale":1.5} for r in ("dialog","body","heading","button","choice","listDetail","listItem","tab","status","input")} if args.narrow else {}),"utf8")
print("artifacts:",run,flush=True)
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),
        "-InnDirectory",str(inns),"-ScenarioDirectory",str(library),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,
        encoding="utf8",cwd=ROOT) as proc:
    ready=json.loads(proc.stdout.readline());assert ready["ready"],ready
    def req(command,**kw):
        proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush()
        result=json.loads(proc.stdout.readline());assert result.get("ok"),result;return result["result"]
    def act(name,typ="Button"):
        req("wait",name=name,type=typ);req("activate",name=name,type=typ)
    def shot(name):
        req("screenshot",path=str(run/(name+".png")))
    def state():return req("state",text=True,bounds=True)
    def has_title(s):
        return any("CardWirth Scenario" in c.get("name","") for c in s["controls"])
    try:
        req("resize",width=700 if args.narrow else 1300,height=560 if args.narrow else 900)
        act("スタート");act("タイトル確認","ListItem");act("入る");act("貼紙を見る");act("汝は人狼なりや？","ListItem")
        if args.narrow:
            s=state()
            if any(c["name"]=="詳細" and c["type"]=="Button" for c in s["controls"]):act("詳細")
        act("依頼を受ける")
        for i in range(200):
            s=state()
            if has_title(s):
                shot("title")
                (run/"title.json").write_text(json.dumps(s,ensure_ascii=False),"utf8")
                break
            names=[c["name"] for c in s["controls"] if c["type"]=="Button" and c.get("enabled")]
            for action in ("はい","ＯＫ","OK","次へ"):
                if action in names:
                    req("activate",name=action,type="Button");time.sleep(.25);break
            else:time.sleep(.08)
        else:raise AssertionError("title was not reached")
        deadline=time.monotonic()+12
        while time.monotonic()<deadline:
            s=state()
            if not has_title(s):
                shot("after-title");(run/"after-title.json").write_text(json.dumps(s,ensure_ascii=False),"utf8")
                break
            time.sleep(.15)
        else:raise AssertionError("title did not advance")
        print("PASS title appeared and next scene reached",flush=True)
    except Exception:
        try:shot("failure")
        except Exception:pass
        raise
    finally:
        assert req("force-quit")["exited"]

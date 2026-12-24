from pathlib import Path
import os, sys, subprocess, json, shutil, time, uuid, argparse
root=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser()
parser.add_argument("--executable",type=Path,required=True)
parser.add_argument("--engine",type=Path,required=True)
parser.add_argument("--skin-root",type=Path,required=True)
parser.add_argument("--skin",choices=["BloodWirth","JUDGMENT"],default="BloodWirth")
parser.add_argument("--narrow",action="store_true")
args=parser.parse_args()
engine=args.engine.resolve()
exe=args.executable.resolve()
skin_name=args.skin
race="黒曜の血族" if skin_name=="BloodWirth" else "愚者"
initial_cash=0 if skin_name=="BloodWirth" else 4000
run=root/"out"/("skin-ui-"+uuid.uuid4().hex[:10])
run.mkdir(parents=True)
inns=run/"Inns";inns.mkdir()
skin=run/"Skin"/skin_name;skin.mkdir(parents=True)
shutil.copyfile(args.skin_root/skin_name/"Skin.xml",skin/"Skin.xml")
(run/"settings.json").write_text(json.dumps({"PlayMusic":False,"PlayEffects":False}),encoding="utf8")
env=os.environ.copy();env["CARDWIRTHRE_ENGINE"]=str(engine)
p=subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(exe),"-InnDirectory",str(inns)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",env=env)
def ask(command,**fields):
 p.stdin.write(json.dumps(dict(command=command,**fields),ensure_ascii=False)+"\n");p.stdin.flush()
 line=p.stdout.readline()
 if not line: raise RuntimeError("inspector closed")
 reply=json.loads(line)
 if not reply.get("ok",False): raise RuntimeError(reply)
 return reply.get("result")
def state():return ask("state",text=True)
def names():return [(c["name"],c["type"]) for c in state()["controls"] if c["enabled"]]
def find_any(options,types=None,timeout=12):
 end=time.monotonic()+timeout
 while time.monotonic()<end:
  hits=[c for c in state()["controls"] if any(c["name"]==option or c["name"].startswith(option) for option in options) and c["enabled"] and (types is None or c["type"]==types) and c["type"]!="Text"]
  if hits:return hits[0]
  time.sleep(.2)
 raise RuntimeError(f"missing {options}: {names()}")
def click(*names,typ=None):
 c=find_any(names,typ)
 ask("activate",name=c["name"],type=c["type"])
try:
 ready=json.loads(p.stdout.readline());print(ready,flush=True)
 click("スタート",typ="Button")
 click("宿を新規作成",typ="Button")
 find_any(["スキン"],"ComboBox")
 ask("set",name="宿の名前",type="Edit",value="血族検証宿")
 click("スキン",typ="ComboBox")
 print("Skin choices:",names(),flush=True)
 click(skin_name)
 print("create UI",names(),flush=True)
 click("作成","宿を作成","新規作成",typ="Button")
 click("入る",typ="Button")
 click("パーティ編成",typ="Button")
 print("formation UI",names(),flush=True)
 click("冒険者の登録","冒険者を登録","登録","新規登録",typ="Button")
 find_any(["種族"],"ComboBox")
 if args.narrow: ask("resize",width=850,height=700)
 ask("set",name="名前",type="Edit",value="血族テスト")
 click("種族",typ="ComboBox")
 print("race choices",names(),flush=True)
 click(race)
 ask("screenshot",path=str(run/"skin-registration.png"))
 click("次へ",typ="Button")
 click("次へ",typ="Button")
 click("登録",typ="Button")
 end=time.monotonic()+10
 while time.monotonic()<end:
  files=list(inns.glob("*.json"))
  if files:
   j=json.loads(files[0].read_text(encoding="utf8"))
   people=j.get("adventurers",[])
   if people:
    assert j["skin"]["id"]==skin_name,j
    assert people[0]["coupons"]["＠Ｒ"+race]==0,people
    assert j.get("shared_money",0)==initial_cash,j
    print(f"IWA {skin_name} created and registered:",run,flush=True);break
  time.sleep(.2)
 else:raise RuntimeError("registration not saved")
finally:
 try:
  exited=ask("force-quit");print("force-quit",exited,flush=True);assert exited["exited"]
 finally:
  p.stdin.close();p.wait(timeout=15)

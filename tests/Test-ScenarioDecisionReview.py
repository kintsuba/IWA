"""Issue #133 review cases through actual IWA UI (isolated WSN fixture)."""
import argparse,json,os,subprocess,sys,time,uuid
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT.parent/"CardWirthRE"/"tests"))
from field_card_consumption import fixture
from wsn_flag_value import branches,comparison
p=argparse.ArgumentParser();p.add_argument("app",type=Path);p.add_argument("--narrow",action="store_true");args=p.parse_args()
run=ROOT/"out"/("trace-review-"+uuid.uuid4().hex[:8])
inns=run/"Inns";inns.mkdir(parents=True)
scenarios=run/"Scenario";scenarios.mkdir()
yes="\u25cb";no="\u00d7"
comp=comparison(branches(),"Hidden","Hidden").replace('<Branch type="FlagValue"','<Branch name="'+no+'" type="FlagValue"',1)
coupon='<Branch type="Coupon" coupon="Test" targets="Party" name="'+no+'"><Contents><Talk type="Message" name="'+yes+'"><Text>unexpected</Text></Talk>'+comp+'</Contents></Branch>'
owned='<Branch type="Item" id="1" number="2" targets="Party"><Contents><Talk type="Message" name="'+yes+'"><Text>unexpected</Text></Talk>'+coupon+'</Contents></Branch>'
menu='<Event><Ignitions><KeyCodes matchingtype="Or">A\nB\nC\nD\nProbeKey</KeyCodes></Ignitions><Contents>'+owned+'</Contents></Event>'
fixture(scenarios/"probe.wsn",menu_event=menu)
(inns/"test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=8,name="Trace review",party=dict(money=100,members=[dict(name="Tester",level=3,coupons={})],backpack=[]),shared_money=0,storage=[])),encoding="utf8")
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow)),encoding="utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({r:dict(scale=1.5) for r in ("dialog","body","heading","button","choice","listItem","listDetail","tab","status","input")} if args.narrow else {}),encoding="utf8")
print("artifacts",run,flush=True)
proc=subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=ROOT)
def req(command,**kw):
    proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush();r=json.loads(proc.stdout.readline());assert r.get("ok"),(command,kw,r);return r["result"]
def act(name=None,id=None,kind="Button"):
    q=dict(id=id) if id else dict(name=name,type=kind);req("wait",**q);req("activate",**q);time.sleep(.25)
def state():return req("state",text=True,bounds=True)
def shot(name):
    time.sleep(.3);req("screenshot",path=str(run/(name+".png")));v=state();(run/(name+".json")).write_text(json.dumps(v,ensure_ascii=False),encoding="utf8");return v
def inspect(search,expected,name,choose=None):
    req("set",id="TraceSearch",value=search);time.sleep(.4)
    v=state()
    rows=[c for c in v["controls"] if c["type"]=="ListItem" and (choose is None or choose in c["name"])]
    assert rows,(search,v)
    act(rows[0]["name"],kind="ListItem")
    req("scroll",id="TraceDetailScroll",percent=0)
    v=shot(name+"-top")
    content="\n".join(c["name"] for c in v["controls"])
    assert all(x in content for x in expected),(expected,content)
    if args.narrow:
        req("scroll",id="TraceDetailScroll",percent=30);shot(name+"-details")
try:
    assert json.loads(proc.stdout.readline())["ready"]
    req("resize",width=650 if args.narrow else 1600,height=680 if args.narrow else 900)
    act("\u30b9\u30bf\u30fc\u30c8");act("Trace review",kind="ListItem");act("\u5165\u308b")
    if args.narrow:
        try:req("key",key="D",ctrl=True,shift=True);time.sleep(.5)
        except AssertionError:
            act(id="InnOperationMenu");act(id="ToggleDebugMode")
    else:
        act(id="InnOperationMenu");act(id="ToggleDebugMode")
    act("\u8cbc\u7d19\u3092\u898b\u308b")
    if args.narrow:act("\u8a73\u7d30")
    act("\u4f9d\u983c\u3092\u53d7\u3051\u308b")
    act("通常プレイ")
    req("wait",name="Visible",type="Button")
    act(id="AdventurePartyMember0");act(id="inventory-member-0-item-0");act("\u4f7f\u3046");act(id="FieldMenuTarget0")
    req("wait",name="OK",type="Button")
    act("\u5192\u967a\u306e\u30e1\u30cb\u30e5\u30fc");act(id="AdventureTrace");req("select-window",title="\u30a4\u30d9\u30f3\u30c8\u5b9f\u884c\u5c65\u6b74")
    if args.narrow:
        req("resize",width=500,height=480);act(id="TraceDetail")
    time.sleep(1)
    inspect("use_item",["ProbeKey","\u63a1\u7528 1","\u8a55\u4fa1\u6e08\u307f 1 \u4ef6\u306e\u8a73\u7d30\u3092\u7701\u7565","\u63a1\u7528"],"keycode")
    inspect("WsnCardBranch",["ID 1","\u5fc5\u8981 2 \u679a","1 \u679a","\u4e0d\u6210\u7acb"],"owned")
    inspect("WsnCouponBranch",["Test","\u4e0d\u6210\u7acb","0/1"],"coupon")
    inspect("WsnCompareFlags",["Hidden","\u6bd4\u8f03"],"compare")
    inspect("CheckFlag",["disabled","\u4e0d\u6210\u7acb"],"check",choose="\u4e8b\u524d\u5224\u5b9a")
    req("select-window",main=True);req("wait",name="OK",type="Button")
    print("PASS: all review details through UI, dialogue still waiting",flush=True)
except Exception:
    try:shot("failure")
    except Exception:pass
    raise
finally:
    assert req("force-quit")["exited"];proc.stdin.close();proc.wait(timeout=15)

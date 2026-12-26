"""Measure IWA board opening, search and UI virtualization with synthetic catalogs.

Run with an isolated data root, not a real scenario library. UI timings include
UI Automation round trips, so they are not frame or in-process search timings.
"""
import argparse, json, os, subprocess, time
from pathlib import Path
from datetime import datetime, timezone, timedelta

p=argparse.ArgumentParser()
p.add_argument("app",type=Path)
p.add_argument("out",type=Path)
p.add_argument("--count",type=int,choices=(1000,3000),default=1000)
p.add_argument("--dark",action="store_true")
p.add_argument("--large-text",action="store_true")
p.add_argument("--folder",action="store_true")
p.add_argument("--label",default="run")
p.add_argument("--verify-new",action="store_true")
args=p.parse_args()
app=args.app.resolve(); root=Path(__file__).resolve().parents[1]
run=args.out.resolve() / f"{args.count}-{'folder' if args.folder else 'flat'}"
inns=run/"Inns"; scenarios=run/"Scenario"; inns.mkdir(parents=True,exist_ok=True); scenarios.mkdir(exist_ok=True)
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.dark)),encoding="utf8")
fonts=run/"fonts.json"; fonts.write_text(json.dumps({role:{"scale":1.5} for role in ("input","status","button","listDetail","listItem","tab","body")} if args.large_text else {}),encoding="utf8")
inn=inns/"test.json"; inn.write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="性能確認の宿",party=dict(money=0,backpack=[],members=[dict(name="検証者",coupons={},level=3)]),adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding="utf8")
if not (run/"fixture-ready").exists():
    entries=[]
    for i in range(args.count):
        name=f"探索 {i:04d}"; author="村の作者" if i%2==0 else "街の作者"; level=(1,3) if i%3==0 else (3,5)
        folder=scenarios/(f"第{i//100:02d}区画" if args.folder else "")/name; (folder/"Area").mkdir(parents=True,exist_ok=True)
        summary=folder/"Summary.xml"; desc="試験用の貼紙です。"
        summary.write_text(f'<Summary dataVersion="4"><Property><Name>{name}</Name><Author>{author}</Author><Level min="{level[0]}" max="{level[1]}"/><Description>{desc}</Description><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
        (folder/"Area/01.xml").write_text('<Area><Property><Id>1</Id><Name>街道</Name></Property></Area>',encoding="utf8")
        if i==0: (folder/"readme.txt").write_text("詳細説明です。\n"*70+"末尾の条件",encoding="utf8")
        work=dict(Path=str(summary),Title=name,Author=author,Description=desc,Format="WSN",LevelMin=level[0],LevelMax=level[1],HasImage=False,Unreadable=False,Missing=False,RequiresCoupons=False,RequirementsMet=True)
        entries.append(dict(Work=work,Favorite=i%5==0,LastPlayed=(datetime.now(timezone.utc)-timedelta(days=i)).replace(microsecond=0).isoformat() if i%4==0 else None,Tags=["短編"] if i%3==0 else ["長編"],Position=i))
    (run/"scenario-library.json").write_text(json.dumps(entries,ensure_ascii=False),encoding="utf8");(run/"fixture-ready").touch()
results={"count":args.count,"folder":args.folder,"dark":args.dark,"large_text":args.large_text,"app":str(app),"list_ms":[],"load_ms":[],"first_ms":[],"search_ms":[],"realized":[]}
engine=app.parent/"cardwirth-engine.exe"
request=json.dumps(dict(version=1,command="list",directory=str(scenarios),inn_path=str(inn)))+"\n"
with subprocess.Popen([str(engine)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=app.parent) as proc:
    for _ in range(3):
        t=time.perf_counter();proc.stdin.write(request);proc.stdin.flush();res=json.loads(proc.stdout.readline());results["list_ms"].append((time.perf_counter()-t)*1000)
        assert len(res["result"]["scenarios"])==args.count,res.keys()
    proc.stdin.close(); proc.wait(timeout=15)
print("list protocol:",results['list_ms'],flush=True)
env=os.environ.copy(); env["IWA_BOARD_PERF_LOG_FILE"]=str(run/(args.label+"-ui.jsonl")); Path(env["IWA_BOARD_PERF_LOG_FILE"]).write_text("",encoding="utf8")
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root,env=env) as proc:
    ready=json.loads(proc.stdout.readline());assert ready["ready"],ready
    def req(command,**kw):
        proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush();r=json.loads(proc.stdout.readline());assert r.get("ok"),(command,kw,r);return r["result"]
    def act(name,typ="Button"):
        req("wait",name=name,type=typ);req("activate",name=name,type=typ)
    def count(n):req("wait",name=f"{n}件",type="Text",timeout=30000)
    def shot(name):req("screenshot",path=str(run/(args.label+"-"+name+".png")))
    def search(value,n):
        req("wait",name="シナリオを検索",type="Edit");t=time.perf_counter();req("set",name="シナリオを検索",type="Edit",value=value);count(n);dt=(time.perf_counter()-t)*1000
        results['search_ms'].append(dict(query=value,count=n,ms=dt)); print('search:',value,n,round(dt,1),flush=True); time.sleep(.25)
    def realized():
        controls=req('state',text=True,bounds=True)['controls'];real=[c for c in controls if c['type']=='ListItem' and c['name'].startswith('探索 ') and 'bounds' in c and c['bounds']['height']>0];results['realized'].append(len(real));print('realized visible controls:',len(real),flush=True)
    try:
        req("resize",width=1600,height=900);act("スタート");act("性能確認の宿","ListItem");act("入る")
        for turn in range(2):
            t=time.perf_counter();act("貼紙を見る")
            req("wait",name="シナリオを検索",type="Edit",timeout=30000)
            for _ in range(300):
                controls=req('state',text=True,bounds=True)['controls']
                if any(c['type']=='ListItem' and (c['name'].startswith('探索 ') or c['name'].endswith('区画')) for c in controls): break
                time.sleep(.05)
            else: raise AssertionError('no visible scenario row')
            first=(time.perf_counter()-t)*1000;results['first_ms'].append(first)
            count(args.count//100 if args.folder else args.count);dt=(time.perf_counter()-t)*1000;results['load_ms'].append(dt);print('open board first/all:',round(first,1),round(dt,1),flush=True)
            if turn==0:
                shot("wide")
                if args.folder:search("探索",args.count)
                realized()
            if turn==0:act("宿へ戻る")
        for i in range(2):
            search("探索",args.count);search("村の作者",args.count//2);search("探索 0000",1);search("該当なし",0);search("短編",(args.count+2)//3);search("",args.count//100 if args.folder else args.count)
        search("探索",args.count);realized();req("resize",width=650,height=540);time.sleep(.3);shot("narrow");realized()
        req("resize",width=1600,height=900);time.sleep(.3);search("探索 0000",1);act("探索 0000","ListItem");act("添付文書");req("scroll",id="ScenarioDocumentReader",percent=100);search("村の作者",args.count//2);req("wait",id="ScenarioDocumentReader");shot("attachment-preserved")
        req("resize",width=550,height=500);time.sleep(.3);shot("small")
        if args.verify_new:
            req("resize",width=1600,height=900);time.sleep(.35);search("探索",args.count)
            req("scroll",name="フォルダーとシナリオ",type="List",percent=50);time.sleep(.55)
            def visible_works():
                controls=req("state",bounds=True)["controls"]
                return sorted([c for c in controls if c["type"]=="ListItem" and c["name"].startswith("探索 ") and "bounds" in c],key=lambda c:c["bounds"]["y"])
            visible=visible_works();assert visible and int(visible[0]["name"].split()[-1])>100,visible
            keep=next(c["name"] for c in visible[:4] if int(c["name"].split()[-1])%2==0)
            act(keep,"ListItem");time.sleep(.3);shot("before-anchor")
            search("村の作者",args.count//2);time.sleep(.35)
            assert keep in [c["name"] for c in visible_works()],(keep,visible_works())
            shot("after-anchor")
            # Different text changes must never apply an older queued result.
            for v in ("探索 0001","探索 0002","探索 0003"):
                req("wait",name="シナリオを検索",type="Edit");req("set",name="シナリオを検索",type="Edit",value=v)
            count(1);req("wait",name="探索 0003",type="ListItem");time.sleep(.25)
            search("該当なし",0);req("wait",name="依頼を受ける",type="Button",until="absent");shot("empty")
    finally:
        (run/(args.label+".json")).write_text(json.dumps(results,ensure_ascii=False,indent=2),encoding="utf8")
        assert req("force-quit")["exited"] is True
(run/(args.label+".json")).write_text(json.dumps(results,ensure_ascii=False,indent=2),encoding="utf8"); print(json.dumps(results,ensure_ascii=False),flush=True)

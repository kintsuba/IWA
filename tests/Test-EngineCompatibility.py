"""Actual IWA/RE compatibility matrix. All saves/scenarios are isolated.

Usage: python tests/Test-EngineCompatibility.py NEW_IWA_DIR OLD_IWA_DIR LEGACY_RE
where each IWA directory includes IWA.exe, cardwirth-engine.exe, versions.json.
An optional --legacy-iwa DIR tests a pre-hello IWA against current RE.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time
import uuid

root = Path(__file__).resolve().parents[1]
repo = root.parent / "CardWirthRE"
fixture = repo / "clients" / "Scenario" / "検証用" / "イベントと画面" / "API接続確認"
sys.path.insert(0, str(repo / "tests"))
from field_card_consumption import fixture as field_fixture, ignition, TALK, USE

def ask(engine, *requests, cache=None):
    env={**os.environ}
    if cache: env["CARDWIRTHRE_CATALOG_CACHE"] = str(cache)
    proc=subprocess.run([str(engine)], input="".join(json.dumps(dict(version=1,**r))+"\n" for r in requests),
        text=True,encoding="utf8",capture_output=True, timeout=90,check=True,env=env)
    replies=[json.loads(line) for line in proc.stdout.splitlines()]
    assert len(replies)==len(requests),(requests,replies,proc.stderr)
    return replies

def ok(engine, *requests, cache=None):
    answers=ask(engine,*requests,cache=cache)
    assert all("result" in reply for reply in answers),answers
    return [reply["result"] for reply in answers]

def make_inn(engine, inn, cache):
    created,=ok(engine,dict(command="inn_create",inn_path=str(inn),name="接続確認の宿"),cache=cache)
    ok(engine,dict(command="inn_add_member",inn_path=str(inn),name="接続確認の冒険者",revision=created["revision"]),cache=cache)

def metadata(folder):
    version=json.loads((folder/"versions.json").read_text(encoding="utf-8-sig"))
    assert not version.get("IwaDirty") and not version.get("CardWirthReDirty"),version
    return version

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

class Client:
    def __init__(self, app, engine, scratch):
        self.scratch=scratch
        self.inns=scratch/"Inns"
        self.scenarios=scratch/"Scenario"
        settings=scratch/"settings.json"
        settings.write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,OpenLastInn=False,
            ShareDiscordActivity=False,InnAutoSave=True)),encoding="utf8")
        self.proc=subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),
            "-Executable",str(app),"-InnDirectory",str(self.inns),"-ScenarioDirectory",str(self.scenarios),
            "-FontSettings",str(settings)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=root,
            env={**os.environ,"CARDWIRTHRE_ENGINE":str(engine)})
        ready=json.loads(self.proc.stdout.readline())
        assert ready["ready"],ready
        self.req("resize",width=1100,height=760)
    def req(self, command, **kw):
        self.proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n")
        self.proc.stdin.flush()
        r=json.loads(self.proc.stdout.readline())
        assert r["ok"],(command,kw,r)
        return r.get("result")
    def act(self,name,kind="Button"):
        self.req("wait",name=name,type=kind)
        self.req("activate",name=name,type=kind)
        time.sleep(.3)
    def state(self):
        return self.req("state",text=True,bounds=True)
    def shot(self,label):
        time.sleep(.4)
        self.req("screenshot",path=str(self.scratch/(label+".png")))
    def wait_text(self, predicate, seconds=20):
        until=time.monotonic()+seconds
        while time.monotonic()<until:
            state=self.state()
            if predicate(state):return state
            time.sleep(.2)
        raise AssertionError(state)
    def close(self):
        assert self.req("force-quit")["exited"]
        self.proc.wait(timeout=15)

def isolated(scratch, case):
    work=scratch/case
    (work/"Inns").mkdir(parents=True)
    (work/"Scenario").mkdir()
    shutil.copytree(fixture,work/"Scenario"/"API接続確認")
    return work

def flow(scratch, case, app_dir, engine, seed_engine):
    work=isolated(scratch,case)
    inn=work/"Inns"/"test.json";cache=work/"api-cache.sqlite3"
    make_inn(seed_engine,inn,cache)
    original=digest(inn)
    if "legacy" not in case:
        check,=ok(engine,dict(command="inn_preflight",inn_path=str(inn)),cache=cache)
        assert check["compatible"] and digest(inn)==original
    c=Client(app_dir/"IWA.exe",engine,work)
    try:
        c.act("スタート");c.act("接続確認の宿","ListItem");c.act("入る")
        c.act("貼紙を見る");c.act("API接続確認","ListItem");c.act("依頼を受ける")
        c.act("引き受けます");c.act("依頼を完了")
        c.req("wait",name="貼紙を見る",type="Button")
        c.shot("returned")
    except Exception:
        c.shot("failure")
        print(c.state(),flush=True)
        raise
    finally:c.close()
    assert digest(inn)!=original,"completed scenario should update the test inn"
    saved,=ok(engine,dict(command="inn_get",inn_path=str(inn)),cache=cache)
    assert saved["members"][0]["name"]=="接続確認の冒険者" and not saved.get("has_checkpoint",False),saved
    # Also check the other engine can preflight the committed, non-suspended inn.
    if "legacy" not in case:
        after=digest(inn)
        assert ok(seed_engine,dict(command="inn_preflight",inn_path=str(inn)),cache=cache)[0]["compatible"]
        assert digest(inn)==after
    print(case,"PASS: selected engine, play, choice, return, persisted inn",flush=True)
    return {"case":case,"iwa":metadata(app_dir)["IWA"],"re_sha256":digest(engine),"result":"pass"}

def rejected(scratch, case, app_dir, engine, seed_engine, future_engine=None):
    work=isolated(scratch,case)
    inn=work/"Inns"/"test.json";cache=work/"api-cache.sqlite3"
    make_inn(seed_engine,inn,cache)
    if future_engine:
        scenario=work/"Scenario"/"future.wsn"
        field_fixture(scenario,menu_event=ignition(TALK))
        start=dict(command="start",path=str(scenario),inn_path=str(inn))
        _,paused,stop=ok(future_engine,start,{**USE,"target_menu_id":0,"spend_noeffect_card":False},dict(command="suspend"),cache=cache)
        assert paused["phase"]=="message" and stop["phase"]=="suspended",(paused,stop)
        # Verify the old RE itself rejects this genuine newer checkpoint.
        result,=ask(engine,dict(command="inn_preflight",inn_path=str(inn)),cache=cache)
        assert result.get("error_code")=="adventure.save_version",result
    before=digest(inn)
    c=Client(app_dir/"IWA.exe",engine,work)
    try:
        c.act("スタート")
        def reason(s):
            names=" ".join(str(i.get("name","")) for i in s["controls"])
            return ("接続確認" in names or "通信仕様" in names) if not future_engine else ("宿を読み込めませんでした" in names or "中断データ" in names)
        state=c.wait_text(reason)
        assert not any(i["type"]=="ListItem" and i["name"]=="接続確認の宿" for i in state["controls"]),state
        assert not any(i["name"]=="入る" and i["enabled"] for i in state["controls"]),state
        c.shot("rejected")
    except Exception:
        c.shot("failure");print(c.state(),flush=True);raise
    finally:c.close()
    assert before==digest(inn)
    print(case,"PASS: error shown, test inn unchanged",flush=True)
    return {"case":case,"iwa":metadata(app_dir)["IWA"],"re_sha256":digest(engine),"result":"rejected_safely"}

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("new",type=Path);parser.add_argument("old",type=Path);parser.add_argument("legacy_re",type=Path)
    parser.add_argument("--legacy-iwa",type=Path)
    parser.add_argument("--case",action="append",help="run only these case names")
    args=parser.parse_args()
    new,old,legacy=args.new.resolve(),args.old.resolve(),args.legacy_re.resolve()
    ne,oe=new/"cardwirth-engine.exe",old/"cardwirth-engine.exe"
    scratch=root/"out"/("api-matrix-"+uuid.uuid4().hex[:8]);scratch.mkdir()
    print("artifacts:",scratch,flush=True)
    old_hello,=ask(legacy,dict(command="hello",supported_versions=[1],client_capabilities=[]))
    assert "error" in old_hello,old_hello
    rows=[]
    jobs=[("old-old",flow,old,oe,oe),("old-new",flow,old,ne,oe),
          ("new-old",flow,new,oe,oe),("new-new",flow,new,ne,oe),
          ("new-legacy-re",rejected,new,legacy,oe),
          ("new-old-future-save",rejected,new,oe,oe,ne),
          ("old-old-future-save",rejected,old,oe,oe,ne)]
    if args.legacy_iwa:jobs.append(("legacy-iwa-new",flow,args.legacy_iwa.resolve(),ne,oe))
    for name,func,*params in jobs:
        if args.case and name not in args.case:continue
        rows.append(func(scratch,name,*params))
        (scratch/"results.json").write_text(json.dumps({"rows":rows,"old":metadata(old),"new":metadata(new)},ensure_ascii=False,indent=2),encoding="utf8")
    assert rows
    print("Matrix complete:",scratch/"results.json")

if __name__=="__main__":main()

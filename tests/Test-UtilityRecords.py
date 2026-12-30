"""IWA utility funds and exact-name completion stamps in an isolated inn."""
import argparse
import json
import os
import subprocess
import time
import uuid
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("app", type=Path)
parser.add_argument("--narrow", action="store_true")
parser.add_argument("--baseline", action="store_true")
parser.add_argument("--empty", action="store_true", help="Shared funds with no party")
args = parser.parse_args()
ROOT = Path(__file__).resolve().parents[1]
run = ROOT / "out" / ("utility-records-" + uuid.uuid4().hex[:8])
inns = run / "Inns"; inns.mkdir(parents=True)
scenario_dir = run / "Scenario"; scenario_dir.mkdir()
title = "街道の冒険"
folder = scenario_dir / title; (folder / "Area").mkdir(parents=True)
(folder / "Summary.xml").write_text(f'<Summary dataVersion="4"><Property><Name>{title}</Name><Author>検証</Author><StartAreaId>1</StartAreaId></Property></Summary>', encoding="utf8")
(folder / "Area" / "01.xml").write_text('<Area><Property><Id>1</Id><Name>Probe</Name></Property></Area>', encoding="utf8")
save = inns / "test.json"
inn_name = "ユーティリティ資金検証の宿"
fixture = dict(format="reiwa-cardwirth-inn",version=8,name=inn_name,
    party=dict(money=0 if args.empty else 120, backpack=[], members=None if args.empty else [dict(name="検証者",coupons={},level=3)]),
    shared_money=200,adventurers=[],gossips=["保存するゴシップ"],completion_stamps=["別作品"],last_adventurer_id=1)
save.write_text(json.dumps(fixture,ensure_ascii=False),encoding="utf8")
settings = run / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,OpenLastInn=False,ShareDiscordActivity=False,
    InnAutoSave=True,DarkMode=args.narrow,HasFolderSettings=True)),encoding="utf8")
fonts=run/"fonts.json"
fonts.write_text(json.dumps({r:dict(scale=1.5) for r in
    ("dialog","heading","body","input","status","button","menuItem","listItem","listDetail","tab")} if args.narrow else {}),encoding="utf8")
print("artifacts:",run,flush=True)
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),
    "-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario_dir),"-FontSettings",str(fonts)],
    stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=ROOT) as proc:
    ready=json.loads(proc.stdout.readline());assert ready["ready"],ready
    def req(command,**kw):
        proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush()
        r=json.loads(proc.stdout.readline());assert r.get("ok"),(command,kw,r);return r["result"]
    def query(name=None,id=None,kind="Button"):
        return dict(id=id) if id else dict(name=name,type=kind)
    def act(name=None,id=None,kind="Button"):
        q=query(name,id,kind);req("wait",**q);req("activate",**q);time.sleep(.2)
    def wait(name=None,id=None,kind="Button",until="enabled"):
        req("wait",until=until,**query(name,id,kind))
    def shot(label):
        time.sleep(.4);req("screenshot",path=str(run/(label+".png")))
    def read():
        return json.loads(save.read_text("utf8"))
    def funds():
        data=read();return data["shared_money"],data["party"]["money"]
    def eventual(predicate):
        for _ in range(60):
            if predicate(): return
            time.sleep(.1)
        raise AssertionError("Saved state did not update")
    def toggle():
        act(id="InnOperationMenu");act(id="ToggleUtilityMode");wait("貼紙を見る")
    def open_funds():
        if args.empty:
            act("資金の変更")
        else:
            act("資金の振り分け");act("総額変更")
        wait(id="UtilitySharedMoneyInput",kind="Edit")
    def setentry(id,value):
        req("set",id=id,value=str(value))
    def stamp_menu():
        time.sleep(.7);act(id="ScenarioOrganizeMenu");act(id="ScenarioUtilityStamp")
        wait("キャンセル")
    try:
        req("resize",width=650 if args.narrow else 1300,height=650 if args.narrow else 900)
        act("スタート");act(inn_name,kind="ListItem");act("入る")
        shot("normal-inn")
        if not args.empty:
            act("資金の振り分け")
            wait(id="PartyMoneyInput")
            wait("総額変更",until="absent")
            shot("normal-funds")
            act("キャンセル")
        if args.baseline:
            assert funds()==(200,0 if args.empty else 120)
        else:
            toggle();open_funds()
            shot("utility-direct")
            before=save.read_bytes()
            setentry("UtilitySharedMoneyInput",10_000_000)
            wait("変更する",until="disabled")
            shot("invalid-balance")
            setentry("UtilitySharedMoneyInput",1150)
            if not args.empty: setentry("UtilityPartyMoneyInput",2050)
            shot("valid-balance")
            act("キャンセル");assert save.read_bytes()==before
            open_funds();setentry("UtilitySharedMoneyInput",1500)
            if not args.empty: setentry("UtilityPartyMoneyInput",2500)
            act("変更する")
            expected=(1500,0 if args.empty else 2500)
            eventual(lambda:funds()==expected)
            wait("貼紙を見る")
            shot("utility-saved")
            act("貼紙を見る");wait(title,kind="ListItem");act(title,kind="ListItem")
            if args.narrow: act("詳細")
            stamp_menu();wait("済印を付与");shot("stamp-add")
            before=save.read_bytes();act("キャンセル");assert save.read_bytes()==before
            stamp_menu();act("済印を付与");eventual(lambda:title in read()["completion_stamps"])
            stamp_menu();wait("済印を削除");shot("stamp-remove");act("済印を削除")
            eventual(lambda:title not in read()["completion_stamps"])
            assert read()["completion_stamps"]==["別作品"] and read()["gossips"]==fixture["gossips"]
            assert funds()==expected
            wait("宿へ戻る");act("宿へ戻る");wait("貼紙を見る")
            toggle()
            if not args.empty:
                act("資金の振り分け");wait("総額変更",until="absent");act("キャンセル")
            else: wait("資金の変更",until="absent")
            act("貼紙を見る");act(title,kind="ListItem")
            if args.narrow:act("詳細")
            act(id="ScenarioOrganizeMenu");wait(id="ScenarioUtilityStamp",until="absent")
    except Exception:
        try:
            shot("failure"); (run/"failure.json").write_text(json.dumps(req("state",text=True,bounds=True),ensure_ascii=False),"utf8")
            if any(c["name"]=="エラーの詳細" for c in req("state",text=True)["controls"]):
                act("エラーの詳細"); shot("error-detail"); (run/"error-detail.json").write_text(json.dumps(req("state",text=True,bounds=True),ensure_ascii=False),"utf8")
        except Exception: pass
        raise
    finally:
        assert req("force-quit")["exited"];proc.wait(timeout=15)

"""Integrated utility-mode coupon editor regression, using only test inn data."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import time
import uuid

p=argparse.ArgumentParser(description=__doc__)
p.add_argument("app",type=Path)
p.add_argument("--narrow",action="store_true")
args=p.parse_args()
root=Path(__file__).resolve().parents[1]
run=root/"out"/("utility-coupons-"+uuid.uuid4().hex[:8])
inns=run/"Inns";inns.mkdir(parents=True)
scenarios=run/"Scenario";scenarios.mkdir()
padfile=run/"pad.txt";padfile.touch()
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,
    DarkMode=args.narrow,OpenLastInn=False,ShareDiscordActivity=False,HasFolderSettings=True)),encoding="utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({r:dict(scale=1.5) for r in
    ("dialog","body","heading","button","input","listItem","listDetail","menuItem","status","tab")} if args.narrow else {}),encoding="utf8")
profile=dict(sex="男性",age="若者",aptitude="標準型",traits=["秀麗"],portrait=None)
fixture=dict(format="reiwa-cardwirth-inn",version=8,name="称号確認の宿",
    party=dict(money=100,backpack=[],members=[dict(name="冒険者甲",level=3,
        coupons={"達成":1,"＿秘密":-1,"＿♂":0,"＠ＥＰ":2},coupon_order=["＿秘密","達成","＿♂","＠ＥＰ"],
        registration=dict(id=1,profile=profile))]),
    shared_money=200,adventurers=[dict(name="冒険者乙",level=2,coupons={"待機称号":1},registration=dict(id=2,profile=profile))],
    last_adventurer_id=2)
save=inns/"test.json";save.write_text(json.dumps(fixture,ensure_ascii=False),encoding="utf8")
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),
    "-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],
    stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=root,env=dict(os.environ,IWA_PAD_TEST_INPUT=str(padfile))) as proc:
    ready=json.loads(proc.stdout.readline());assert ready["ready"],ready
    print("artifacts:",run,flush=True)
    def req(command,**kw):
        proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush()
        row=json.loads(proc.stdout.readline());assert row["ok"],(command,kw,row);return row.get("result")
    def act(name=None,id=None,kind="Button"):
        q={"id":id} if id else dict(name=name,type=kind)
        req("wait",**q);req("activate",**q);time.sleep(.35)
    def wait(id,until="enabled"):req("wait",id=id,until=until)
    def shot(name):
        time.sleep(.5);req("screenshot",path=str(run/(name+".png")))
    def pad(action):
        for _ in range(30):
            try:
                with padfile.open("a",encoding="utf8") as stream:stream.write(action+"\n")
                break
            except PermissionError:time.sleep(.05)
        time.sleep(.4)
    def controls():return req("state",text=True)["controls"]
    def inspect(waiting=False):
        if waiting:req("focus",id="roster-adventurer-2")
        else:req("focus",name="冒険者甲",type="Button")
        pad("Inspect")
        if waiting and args.narrow:wait("FormationDetailBack")
        else:wait("InspectorClose");act(id="InspectorPersonTab1")
    def names():return [row["name"] for row in controls()]
    def close():act(id="InspectorClose");wait("InspectorClose","absent")
    def toggle(item):
        act(id="InnOperationMenu");act(id=item)
    def open_edit():
        act(id="FormationCouponEdit" if args.narrow and any(c["id"]=="FormationDetailBack" for c in controls()) and not any(c["id"]=="InspectorClose" for c in controls()) else "InspectorCouponEdit");wait("CouponEditorSelection")
    def member(waiting=False):
        data=json.loads(save.read_text(encoding="utf8"))
        return data["adventurers"][0] if waiting else data["party"]["members"][0]
    def select(caption):
        act(id="CouponEditorSelection")
        # Native ComboBox options expose ListItem through UI Automation.
        req("wait",name=caption,type="ListItem")
        req("activate",name=caption,type="ListItem")
        wait("CouponEditorValue")
    try:
        req("resize",width=650 if args.narrow else 1300,height=600 if args.narrow else 900)
        act("スタート");act("称号確認の宿",kind="ListItem");act("入る")
        inspect()
        assert "＿秘密" not in names() and "達成" in names()
        assert not any(row["id"]=="InspectorCouponEdit" for row in controls())
        shot("standard");close()
        toggle("ToggleUtilityMode");inspect();shot("utility")
        assert "＿秘密" not in names()
        before=save.read_bytes()
        open_edit();shot("editor-new")
        req("set",id="CouponEditorName",value="＿新しい口調")
        req("set",id="CouponEditorValue",value="7")
        act("キャンセル");wait("CouponEditorSelection","absent");assert before==save.read_bytes()
        open_edit();req("set",id="CouponEditorName",value="＿新しい口調");req("set",id="CouponEditorValue",value="7")
        shot("add-preview");act("追加");wait("CouponEditorSelection","absent")
        assert member()["coupons"]["＿新しい口調"]==7 and member()["level"]==3
        wait("InspectorCouponEdit");open_edit();select("達成（+1点）")
        req("set",id="CouponEditorValue",value="3");shot("score-preview")
        act("得点を変更");wait("CouponEditorSelection","absent")
        assert member()["coupons"]["達成"]==3
        wait("InspectorCouponEdit");open_edit();select("達成（+3点）");shot("delete-preview")
        act("削除");wait("CouponEditorSelection","absent")
        assert "達成" not in member()["coupons"] and member()["coupons"]["＠ＥＰ"]==2
        wait("InspectorCouponEdit");close()
        toggle("ToggleDebugMode");inspect();wait("InspectorCouponEdit")
        for _ in range(10):
            if "＿秘密" in names():break
            time.sleep(.25)
        assert "＿秘密" in names() and "＠ＥＰ" not in names();shot("debug-hidden");close()
        toggle("ToggleDebugMode");inspect()
        assert "＿秘密" not in names() and not any(row["id"]=="InspectorCouponEdit" for row in controls())
        close();toggle("ToggleUtilityMode");act("パーティ編成")
        inspect(waiting=True);open_edit();req("set",id="CouponEditorName",value="待機追加")
        req("set",id="CouponEditorValue",value="-2");act("追加")
        for _ in range(20):
            if member(waiting=True)["coupons"].get("待機追加")==-2:break
            time.sleep(.25)
        assert member(waiting=True)["coupons"]["待機追加"]==-2
        print("PASS standard/utility/debug title visibility, add/cancel/set/delete, waiting adventurer",flush=True)
    finally:
        assert req("force-quit")["exited"];proc.wait(timeout=15)

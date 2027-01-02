"""Isolated WSN return and level-up UI: fixture, screenshots, persisted state.

Run with --baseline against the historical client/engine pair. The same
fixture has two growing members; older RE intentionally skipped standard
growth. --stopped additionally tests setting confirmation/cancellation.
"""
import argparse
import io
import json
import os
from pathlib import Path
import subprocess
import time
import uuid
from PIL import Image, ImageDraw

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("app", type=Path)
parser.add_argument("--baseline", action="store_true")
parser.add_argument("--narrow", action="store_true")
parser.add_argument("--stopped", action="store_true")
parser.add_argument("--instant", action="store_true")
parser.add_argument("--pad", action="store_true")
parser.add_argument("--effects", action="store_true", help="exercise the real recovery sound with music disabled")
parser.add_argument("--no-growth", action="store_true", help="ordinary full recovery without a level-up message")
args = parser.parse_args()
if args.baseline and (args.stopped or args.instant):
    parser.error("baseline is the ordinary historical return path")
root = Path(__file__).resolve().parents[1]
run = root / "out" / ("return-growth-" + uuid.uuid4().hex[:8])
inns = run / "Inns"; inns.mkdir(parents=True)
scenario = run / "Scenario" / "成長の依頼"
(scenario / "Area").mkdir(parents=True)
portrait = Image.new("RGB", (95,130), (218,220,210))
draw = ImageDraw.Draw(portrait)
draw.ellipse((22,12,72,68), fill=(169,128,87))
draw.rectangle((15,70,80,115), fill=(47,79,104))
draw.ellipse((36,34,42,40),fill=(20,20,20)); draw.ellipse((53,34,59,40),fill=(20,20,20))
buf=io.BytesIO();portrait.save(buf,format="PNG")
members=[
    dict(name="検証者",level=1,coupons={"前回の称号":4},aptitudes=dict(physical=[6]*6,mental=[0]*5),
         source_profile=dict(portraits=[list(buf.getvalue())])),
    dict(name="同伴者",level=1,coupons={},aptitudes=dict(physical=[6]*6,mental=[0]*5),
         source_profile=dict(portraits=[list(buf.getvalue())]))
]
if args.no_growth:
    for member in members: member["coupons"] = {}
if args.effects:
    audio = args.app.resolve().parent / "ClassicAudio"
    assert any(p.is_file() for p in (audio / "Harvest.ogg", audio / "システム・収穫.ogg")), "return SE missing from build"
save=inns/"test.json"
save.write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=11,name="成長検証の宿",
    party=dict(money=123,backpack=[],members=members),shared_money=456),ensure_ascii=False),encoding="utf8")
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=args.effects,InnAutoSave=True,
    OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow,HasFolderSettings=True)),encoding="utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({role:{"scale":1.5} for role in
    ("dialog","choice","body","button","heading","cardCaption","status","input","listItem","listDetail")} if args.narrow else {}),encoding="utf8")
(scenario/"Summary.xml").write_text('<Summary dataVersion="4"><Property><Name>成長の依頼</Name><Author>検証</Author><Level min="1" max="8"/><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
message="" if args.instant else '<Talk type="Message"><Text>依頼を終えました。宿へ帰ります。</Text></Talk>'
(scenario/"Area"/"01.xml").write_text('<Area><Property><Id>1</Id><Name>帰宿前</Name></Property><Events><Event>'
    '<Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine>'
    + ('' if args.no_growth else '<Get type="Coupon" targets="Party" coupon="依頼の達成" value="2"/>')
    +message+'<End complete="True"/></ContentsLine></Contents></Event></Events></Area>',encoding="utf8")

print("artifacts:",run,flush=True)
padfile=run/"pad.txt";padfile.touch()
env=dict(os.environ,CARDWIRTHRE_CATALOG_CACHE=str(run/"catalog.sqlite3"))
if args.pad: env["IWA_PAD_TEST_INPUT"]=str(padfile)
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),
    "-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario.parent),
    "-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root,env=env) as p:
    ready=json.loads(p.stdout.readline());assert ready["ready"],ready
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        response=json.loads(p.stdout.readline());assert response.get("ok"),(command,kw,response)
        return response["result"]
    def wait(name=None,typ="Button",id=None,**kw):
        req("wait",**{k:v for k,v in dict(name=name,type=typ,id=id,**kw).items() if v is not None})
    def act(name=None,typ="Button",id=None):
        wait(name,typ,id);req("activate",**{k:v for k,v in dict(name=name,type=typ,id=id).items() if v is not None})
    def shot(name):
        req("screenshot",path=str(run/(name+".png")))
        (run/(name+".json")).write_text(json.dumps(req("state",text=True,bounds=True),ensure_ascii=False),encoding="utf8")
    def pad():
        with padfile.open("a", encoding="utf8") as f:f.write("Accept\n")
    try:
        req("resize",width=650 if args.narrow else 1600,height=540 if args.narrow else 900)
        act("スタート");act("成長検証の宿","ListItem");act("入る")
        if args.stopped:
            act("パーティ編成");act(id="PartySettings")
            wait(id="PartyLevelupSuspended",typ="CheckBox");shot("setting-before")
            act(id="PartyLevelupSuspended",typ="CheckBox");act("キャンセル")
            wait("キャンセル",until="absent");wait(id="PartySettings")
            assert not json.loads(save.read_text(encoding="utf8"))["party"].get("levelup_suspended",False)
            act(id="PartySettings");act(id="PartyLevelupSuspended",typ="CheckBox");act("保存")
            wait("保存",until="absent")
            deadline=time.monotonic()+5
            while not json.loads(save.read_text(encoding="utf8"))["party"].get("levelup_suspended",False):
                assert time.monotonic()<deadline,"setting was not saved"
                time.sleep(.1)
            wait(id="PartySettings");shot("setting-saved")
            # Formation rebuild after the update; re-open to confirm value,
            # then cancel without changing it.
            act(id="PartySettings");wait(id="PartyLevelupSuspended",typ="CheckBox");time.sleep(.2);shot("setting-reopened");act("キャンセル")
            act("戻る")
        wait("貼紙を見る");shot("inn-before");act("貼紙を見る")
        wait("成長の依頼","ListItem")
        if args.narrow:
            act("詳細")
        act("依頼を受ける")
        if not args.instant:
            wait(id="AdventureChoice-0")
            shot("before-return")
            act(id="AdventureChoice-0")
            # Save evidence close to the beginning of the animation as well as
            # after it; the capture itself can consume some of the animation.
            shot("return-transition")
        if not args.baseline and not args.no_growth:
            for name,level in [("検証者",3),("同伴者",2)]:
                wait(id="ReturnLevelupOK")
                state=req("state",text=True)
                assert any(c.get("id")=="AdventureMessage" and f"{name}はレベル{level}になった" in c["name"] for c in state["controls"]),state
                shot(f"level-{level}")
                if args.pad:pad()
                else:act(id="ReturnLevelupOK")
                time.sleep(.3)
        wait("貼紙を見る");shot("inn-returned")
        if args.effects: time.sleep(1.2)  # allow the last return cue to end in the inn
        data=json.loads(save.read_text(encoding="utf8"))
        expected=[1,1] if args.baseline or args.stopped or args.no_growth else [3,2]
        assert [m.get("level",1) for m in data["party"]["members"]]==expected,data
        if not args.baseline and not args.no_growth:
            assert [m["coupons"]["＠ＥＰ"] for m in data["party"]["members"]]==[20,10],data
            assert [m["coupons"]["＠レベル原点"] for m in data["party"]["members"]]==[3,2],data
            assert bool(data["party"].get("levelup_suspended",False))==args.stopped
        print("PASS return growth",expected,flush=True)
    except Exception:
        shot("failure")
        raise
    finally:
        assert req("force-quit").get("exited") is True

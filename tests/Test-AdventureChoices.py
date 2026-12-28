"""Exercise default vertical choices, authored columns, whitespace, overflow and mode switches in IWA."""
import argparse
import json
from pathlib import Path
import subprocess
import time
import uuid
from xml.sax.saxutils import escape

parser=argparse.ArgumentParser()
parser.add_argument("app", type=Path)
parser.add_argument("--scale",type=float,default=1)
parser.add_argument("--dark",action="store_true")
args=parser.parse_args()
app=args.app.resolve()
root=Path(__file__).resolve().parents[1]
scratch=root/"out"/("choice-layout-"+uuid.uuid4().hex[:8])
scenario=scratch/"Scenarios"/"選択肢検証"
(scenario/"Area").mkdir(parents=True)
inns=scratch/"Inns";inns.mkdir()
(scratch/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,
    OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.dark)),encoding="utf8")
fonts=scratch/"fonts.json"; fonts.write_text(json.dumps({r:{"scale":args.scale} for r in ("choice","dialog","button","heading","body","status","input","listItem","tab")}),encoding="utf8")
(inns/"test.json").write_text(json.dumps(dict(
    format="reiwa-cardwirth-inn",version=7,name="選択肢試験の宿",
    party=dict(money=0,backpack=[],members=[dict(name=f"冒険者{i+1}",coupons={},level=1) for i in range(6)]),
    adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=6)),encoding="utf8")
(scenario/"Summary.xml").write_text('''<Summary dataVersion="4"><Property><Name>選択肢検証</Name>
<Author>検証用</Author><Description>選択肢</Description><Level min="1" max="3"/><StartAreaId>1</StartAreaId>
</Property></Summary>''',encoding="utf8")
main=["口調変更","スキン/バリアントをご使用中の方へ","　","多数の選択肢","キャンセル"]
labels=["一","少し長い選択肢","とても長い選択肢に対して折り返して全体を表示してください","二",
    "普通の長さの選択肢","三","さらに長い文章の選択肢も幅に応じて複数行に折り返し可能です","四",
    "短い選択肢","五","六","最後の選択肢"]
branches=''.join(f'<Talk type="Message" name="{escape(label)}"><Text>選択結果：{i}</Text></Talk>' for i,label in enumerate(labels))
def dialogue(label,columns):
    return f'<Talk type="Message" name="{escape(label)}"{columns}><Text>選んでください</Text><Contents>{branches}</Contents></Talk>'
(scenario/"Area"/"01.xml").write_text(f'''<Area dataVersion="4"><Property><Id>1</Id><Name>選択肢</Name></Property>
<Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><Talk type="Message" centeringx="True" centeringy="True">
<Text>アルフ　男性口調
一人称/俺　二人称/お前

相手の名前「ベル」

SideAを開始します</Text><Contents>
{dialogue(main[0],' columns="3"')}
<Talk type="Message" name="{main[1]}"><Text>設定の説明</Text></Talk>
<Talk type="Message" name="　"><Text>空白を選択しました</Text></Talk>
{dialogue(main[3],'')}
<Talk type="Message" name="{main[4]}"><Text>キャンセルを選択しました</Text></Talk>
</Contents></Talk></Contents></Event></Events></Area>''',encoding="utf8")
print("artifacts",scratch,flush=True)
p=subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),
    "-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario.parent),"-FontSettings",str(fonts)],
    stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root)
def req(command,**kwargs):
    p.stdin.write(json.dumps(dict(command=command,**kwargs))+"\n");p.stdin.flush()
    line=p.stdout.readline();assert line,(command,p.poll());r=json.loads(line);assert r.get("ok"),(command,kwargs,r);return r.get("result")
def activate(name,kind="Button"):
    req("wait",name=name,type=kind);req("activate",name=name,type=kind);time.sleep(.3)
def snapshot(name):
    time.sleep(.4);v=req("state",text=True,bounds=True)
    req("screenshot",path=str(scratch/(name+".png")))
    (scratch/(name+".json")).write_text(json.dumps(v,ensure_ascii=False),encoding="utf8")
    print(name,flush=True);return v
def choices(v):
    return [c for c in v["controls"] if c["type"]=="Button" and c.get("id","").startswith("AdventureChoice-")]
def by_name(v):
    return {c["name"]:c["bounds"] for c in choices(v) if c.get("bounds")}
def vertical(v,complete=False):
    rows=choices(v);assert rows and (not complete or len(rows)==5),rows
    b=[c["bounds"] for c in rows]
    assert len({round(b0["x"]) for b0 in b})==1,b
    # ScrollViewer may clip bounds of partially visible/offscreen controls;
    # only compare on-screen nonempty rectangles, preserving authored order.
    visible=[r for r in b if r["height"]>1]
    assert all(y["y"]>=x["y"]-2 for x,y in zip(visible,visible[1:])),b
    names=[c["name"] for c in rows]
    assert all(name in main for name in names),rows
    indices=[main.index(name) for name in names];assert indices==sorted(indices),rows
def scroll_choices(percent):
    try: req("scroll",id="AdventureChoices",percent=percent)
    except AssertionError as error:
        if "cannot scroll vertically" not in str(error): raise
    time.sleep(.35)
def page_bottom(): scroll_choices(100)
def verify_message(text):
    v=req("state",text=True)
    assert any(text in c["name"] for c in v["controls"] if c.get("id")=="AdventureMessage"),v
def toggle():
    activate("冒険のメニュー");activate("互換レイアウトを使う","MenuItem")
try:
    assert json.loads(p.stdout.readline())["ready"]
    req("resize",width=1600,height=900)
    activate("スタート");activate("選択肢試験の宿","ListItem");activate("入る");activate("貼紙を見る");activate("依頼を受ける")
    req("wait",name=main[0],type="Button")
    req("wait",id="AdventureChoices",until="focused")
    initial=snapshot("normal-initial")
    assert not any(c.get("hasFocus") for c in choices(initial)),initial
    # Explicitly focusing a choice should still reveal the highlight.
    req("focus",name=main[0],type="Button")
    wide=snapshot("normal-wide");vertical(wide,complete=args.scale<=1)
    assert any(c.get("hasFocus") and c["name"]==main[0] for c in choices(wide)),wide
    if args.scale>1:
        req("scroll",id="AdventureMessageScroll",percent=100);snapshot("message-bottom")
        req("scroll",id="AdventureMessageScroll",percent=0)
    req("resize",width=650,height=540);small=snapshot("normal-narrow");vertical(small)
    page_bottom();bottom=snapshot("normal-narrow-bottom")
    assert main[-1] in by_name(bottom),bottom
    assert set(by_name(small)) | set(by_name(bottom)) == set(main) or args.scale>1,(small,bottom)
    scroll_choices(0)
    req("resize",width=1600,height=900);toggle();classic=snapshot("classic-wide")
    vertical(classic)
    req("resize",width=650,height=540);snapshot("classic-narrow")
    toggle();req("resize",width=1600,height=900);restored=snapshot("normal-restored")
    # The shared outline must not change the width or reading position when
    # returning from the independently laid out compatibility mode.
    before=by_name(wide); after=by_name(restored)
    for name in set(before)&set(after):
        if before[name]["height"]>1 and after[name]["height"]>1:
            assert abs(before[name]["x"]-after[name]["x"])<=2,(name,before[name],after[name])
            assert abs(before[name]["width"]-after[name]["width"])<=2,(name,before[name],after[name])
    if args.scale>=2:
        # Blank is a real choices entry; choose its id, not a heuristic based on text.
        # A large scaled list can scroll; use the actual blank item rather than a fabricated caption.
        blank=next((c for c in choices(req("state",text=True,bounds=True)) if not c["name"].strip()),None)
        if blank is None:
            scroll_choices(50)
            blank=next(c for c in choices(req("state",text=True,bounds=True)) if not c["name"].strip())
        req("activate",id=blank["id"]);req("wait",name="OK",type="Button")
        verify_message("空白を選択しました");single=snapshot("blank-selected")
        assert not any(c.get("hasFocus") for c in choices(single)),single
    else:
        activate(main[0]);req("wait",name=labels[0],type="Button")
        grid=snapshot("authored-three-column-wide");b=by_name(grid)
        assert not any(c.get("hasFocus") for c in choices(grid)),grid
        # All three columns are explicitly specified by the author.
        row=[b[x] for x in labels[:3]];assert len({round(x["x"]) for x in row})==3,row
        assert max(x["y"] for x in row)-min(x["y"] for x in row)<3,row
        req("resize",width=650,height=540);snapshot("authored-three-column-narrow")
        page_bottom();snapshot("authored-grid-bottom")
        toggle();req("resize",width=1600,height=900);c=by_name(snapshot("classic-three-column"))
        assert len({round(c[x]["x"]) for x in labels[:3]})==3,c
        toggle();req("resize",width=650,height=540);page_bottom()
        activate(labels[-1]);req("wait",name="OK",type="Button");verify_message("選択結果：11")
        single=snapshot("selected")
        assert not any(c.get("hasFocus") for c in choices(single)),single
    print("Choice layout verified",flush=True)
except Exception:
    try:snapshot("failure")
    except Exception:pass
    raise
finally:
    assert req("force-quit")["exited"];p.stdin.close();p.wait(timeout=15)

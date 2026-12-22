"""Verify live 1x/2x/4x Py density selection, logical card extent and lower-density fallback."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import Image, ImageDraw

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
scratch = root / "out" / ("density-variants-" + uuid.uuid4().hex[:8])
scenario = scratch / "Scenarios" / "画像倍率試験"
material = scenario / "Material"; material.mkdir(parents=True)
(scenario / "Area").mkdir()
inns = scratch / "Inns"; inns.mkdir()
settings = scratch / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
    OpenLastInn=False, ShareDiscordActivity=False)), encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="倍率の宿",
    party=dict(money=0,backpack=[],members=[dict(name="冒険者",coupons={},level=1)]),
    adventurers=[],gossips=[],completion_stamps=[])),encoding="utf8")
(scenario / "Summary.xml").write_text(
    '<Summary dataVersion="4" scaledimage="True"><Property><Name>画像倍率試験</Name><Author>検証用</Author><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
colors = {1:(238,20,28),2:(24,213,61),4:(28,71,236)}
for density,color in colors.items():
    image=Image.new("RGBA",(74*density,94*density))
    ImageDraw.Draw(image).rectangle((8*density,8*density,65*density,85*density),fill=color)
    image.save(material/("art.png" if density==1 else f"art.x{density}.png"))
    bg=Image.new("RGB",(632*density,420*density),{1:(20,24,30),2:(60,26,32),4:(25,60,32)}[density])
    bg.save(material/("back.png" if density==1 else f"back.x{density}.png"))
# Third size uses separate asset without valid 4x to test smaller fallback.
for filename in ("art.png","art.x2.png"):
    (material/filename.replace("art","fallback")).write_bytes((material/filename).read_bytes())
(material/"fallback.x4.png").write_bytes(b"corrupt optional image")
missing_only = Image.new("RGBA",(296,376), (250,120,20,255))
missing_only.save(material/"absent.x4.png")
def menu(label,x,scale,path="art.png"):
    return f'''<MenuCard><Property><Name>{label}</Name><ImagePaths><ImagePath>Material/{path}</ImagePath></ImagePaths>
    <Location left="{x}" top="10"/><Size scale="{scale}%"/></Property><Events><Event><Ignitions><Number>1</Number></Ignitions>
    <Contents><ContentsLine><Talk type="Message"><ImagePaths><ImagePath positiontype="Center">Material/art.png</ImagePath></ImagePaths>
    <Text>画像の倍率</Text></Talk><Change type="Area" id="2"/></ContentsLine></Contents></Event></Events></MenuCard>'''
(scenario/"Area/01.xml").write_text(f'''<Area><Property><Id>1</Id><Name>倍率</Name></Property>
    <BgImages><BgImage mask="False"><ImagePath>Material/back.png</ImagePath><Location left="0" top="0"/><Size width="632" height="420"/></BgImage></BgImages>
    <MenuCards spreadtype="Custom">{menu("一倍札",4,100)}{menu("二倍札",100,200)}{menu("四倍札",285,350)}</MenuCards></Area>''',encoding="utf8")

(scenario/"Area/02.xml").write_text(f'''<Area><Property><Id>2</Id><Name>代替</Name></Property>
    <MenuCards spreadtype="Custom">{menu("四倍札",20,350,"fallback.png")}{menu("欠損札",320,350,"absent.png")}</MenuCards></Area>''',encoding="utf8")

with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(app),
        "-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario.parent),"-FontSettings",str(settings)],
        stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root) as p:
    ready=json.loads(p.stdout.readline()); assert ready["ready"],ready
    def req(command,**kwargs):
        for i in range(4):
            p.stdin.write(json.dumps(dict(command=command,**kwargs))+"\n");p.stdin.flush()
            reply=json.loads(p.stdout.readline())
            if reply.get("ok"):return reply.get("result")
            if "FromHandle" not in reply.get("error",""):break
            time.sleep(.5)
        raise AssertionError((command,kwargs,reply))
    def act(name,kind="Button"):
        req("wait",name=name,type=kind);req("activate",name=name,type=kind);time.sleep(.4)
    def take(label):
        time.sleep(1.5)
        state=req("state",bounds=True)
        cards={c["name"]:c["bounds"] for c in state["controls"] if c.get("name") in ("一倍札","二倍札","四倍札")}
        path=scratch/(label+".png"); req("screenshot",path=str(path))
        with Image.open(path) as im:
            # UIA bounds are screen coordinates; subtract title window screen origin.
            # Exact-color clusters identify the three equally colored logical art sizes.
            color_count=dict((rgb,count) for count,rgb in im.convert("RGB").getcolors(20_000_000))
        print(label,cards,{density:color_count.get(rgb,0) for density,rgb in colors.items()},flush=True)
        return color_count,cards
    req("resize",width=1600,height=1000);act("スタート");act("倍率の宿","ListItem");act("入る")
    act("貼紙を見る");act("依頼を受ける");req("wait",name="四倍札",type="Button")
    wide,wide_bounds=take("wide")
    assert all(wide.get(c,0)>100 for c in colors.values()),wide_bounds
    assert wide.get((20,24,30),0)>100
    req("resize",width=540,height=560); narrow,narrow_bounds=take("narrow")
    assert narrow.get(colors[1],0)>100 and narrow.get(colors[4],0)==0
    assert narrow.get((20,24,30),0)>100
    assert narrow_bounds["四倍札"]["width"]<wide_bounds["四倍札"]["width"]
    req("resize",width=1600,height=1000); wide_again,_=take("wide-again")
    assert all(wide_again.get(c,0)>100 for c in colors.values())
    req("resize",width=2400,height=1400); high,_=take("large-background")
    assert high.get((60,26,32),0)>100, "background switches to its 2x image"
    req("resize",width=1600,height=1000);act("一倍札");req("wait",name="OK",type="Button")
    talk_wide,_=take("talk-wide")
    assert talk_wide.get(colors[2],0)>100 and talk_wide.get(colors[1],0)==0
    req("resize",width=540,height=560);talk_narrow,_=take("talk-narrow")
    assert talk_narrow.get(colors[1],0)>100 and talk_narrow.get(colors[2],0)==0
    req("resize",width=1600,height=1000);act("OK");req("wait",name="四倍札",type="Button")
    fall,_=take("corrupt-4x-fallback")
    assert fall.get(colors[2],0)>100 and fall.get(colors[4],0)==0
    assert fall.get((250,120,20),0)>100, "missing base permits its authored 4x variant"
    req("resize",width=540,height=560); missing_small,_=take("missing-base-narrow")
    assert missing_small.get((250,120,20),0)==0, "missing base cannot force ineligible 4x variant"
    req("quit")
print(f"Density variants verified: {scratch}")

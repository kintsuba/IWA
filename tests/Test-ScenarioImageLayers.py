"""IWA regression for Py multi-layer card art, corner masking, clipping and saved inventory."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import Image, ImageDraw

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
scratch = root / "out" / ("image-layers-" + uuid.uuid4().hex[:8])
scenario = scratch / "Scenarios" / "画像合成試験"
material = scenario / "Material"
material.mkdir(parents=True)
(scenario / "Area").mkdir()
(scenario / "ItemCard").mkdir()
inns = scratch / "Inns"; inns.mkdir()
settings = scratch / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False, ShareDiscordActivity=False)), encoding="utf8")
# Opaque original corner (green) must disappear before blending the second image.
base = Image.new("RGB", (74, 94), (0,255,0)); ImageDraw.Draw(base).rectangle((6,6,68,88), fill=(234,12,31))
base.save(material / "base.png")
high=base.resize((148,188),Image.Resampling.NEAREST)
ImageDraw.Draw(high).rectangle((20,130,45,145),fill=(4,210,220))
high.save(material / "base.x2.png")
# Centered small image with transparent border, visible blue and semi-alpha center.
overlay = Image.new("RGBA", (40,40)); ImageDraw.Draw(overlay).rectangle((4,4,35,35), fill=(0,70,240,255));
ImageDraw.Draw(overlay).rectangle((15,15,24,24), fill=(255,255,0,128)); overlay.save(material / "overlay.png")
# A distinct final layer verifies ordered blit, top-left alignment, and transparent pixels.
last = Image.new("RGBA", (74,94)); ImageDraw.Draw(last).rectangle((50,10,66,24), fill=(230,0,210,255))
last.save(material / "last.png")
(inns / "test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="画像合成の宿",
 party=dict(money=0,backpack=[],members=[dict(name="冒険者",coupons={},level=1)]),adventurers=[],gossips=[],completion_stamps=[])),encoding="utf8")
(scenario / "Summary.xml").write_text('''<Summary dataVersion="4" scaledimage="True"><Property><Name>画像合成試験</Name><Author>検証用</Author><StartAreaId>1</StartAreaId></Property></Summary>''',encoding="utf8")
layers='''<ImagePaths><ImagePath>Material/base.png</ImagePath><ImagePath positiontype="Center">Material/overlay.png</ImagePath><ImagePath positiontype="TopLeft">Material/last.png</ImagePath></ImagePaths>'''
(scenario / "Area" / "01.xml").write_text(f'''<Area><Property><Id>1</Id><Name>画像合成</Name></Property><MenuCards spreadtype="Custom"><MenuCard><Property><Name>重ね札</Name>{layers}<Location left="220" top="60"/><Size scale="100%"/></Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine><Talk type="Message"><ImagePaths><ImagePath positiontype="Center">Material/overlay.png</ImagePath></ImagePaths><Text>中央配置</Text></Talk><Get type="Item" id="1" targets="Backpack"/><End complete="True"/></ContentsLine></Contents></Event></Events></MenuCard></MenuCards></Area>''',encoding="utf8")
(scenario / "ItemCard" / "01.xml").write_text(f'''<ItemCard scaledimage="True"><Property><Id>1</Id><Name>重ね札</Name>{layers}<UseLimit>0</UseLimit></Property></ItemCard>''',encoding="utf8")

with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root / "Inspect-IWA.ps1"),"-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario.parent),"-FontSettings",str(settings)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root) as p:
    ready=json.loads(p.stdout.readline()); assert ready["ready"],ready
    def req(command, **kwargs):
        p.stdin.write(json.dumps(dict(command=command,**kwargs))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline());assert r.get("ok"),(command,kwargs,r);return r.get("result")
    def activate(name,kind="Button"):
        req("wait",name=name,type=kind); req("activate",name=name,type=kind)
    def take(label):
        time.sleep(1.0)
        path=scratch/(label+".png"); req("screenshot",path=str(path));
        with Image.open(path) as im:
            colors={rgb:count for count,rgb in im.convert("RGB").getcolors(20_000_000)}
        for rgb in [(234,12,31),(0,70,240),(230,0,210)]:
            assert colors.get(rgb,0)>40,(label,rgb,colors.get(rgb,0))
        assert colors.get((0,255,0),0)==0,(label,"corner mask")
        if label == "menu-narrow":
            assert colors.get((4,210,220),0)==0,(label,"2x asset should not be selected at narrow scale")
    req("resize",width=1200,height=800)
    activate("スタート");activate("画像合成の宿","ListItem");activate("入る")
    activate("貼紙を見る");activate("依頼を受ける");req("wait",name="重ね札",type="Button")
    take("menu-wide")
    req("resize",width=540,height=560);take("menu-narrow")
    req("resize",width=1200,height=800);activate("重ね札")
    # Static Center belongs at the horizontal middle of the whole message
    # window, independently of the small portrait viewport.
    req("wait",name="OK",type="Button")
    time.sleep(0.7); center=scratch/"dialogue-centered.png";req("screenshot",path=str(center))
    with Image.open(center) as im:
        im=im.convert("RGB")
        blue=[(x,y) for y in range(im.height) for x in range(im.width) if im.getpixel((x,y))==(0,70,240)]
        assert blue, "centered layer is visible"
        assert abs((min(x for x,y in blue)+max(x for x,y in blue))/2-im.width/2)<12, (im.size,blue[:4])
    activate("OK")
    # The click is asynchronous. Wait for the inn menu rather than making a
    # second click against the previous dialogue while the scene is updating.
    activate("荷物袋")
    req("wait",name="重ね札",type="Button"); take("inventory")
    req("quit")
print(f"Py multi-image card layers verified: {scratch}")

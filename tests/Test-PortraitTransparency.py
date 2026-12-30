"""Portrait compatibility: direct files, imported bytes, missing art and authored dialogue."""
import argparse, hashlib, io, json, subprocess, time, uuid
from pathlib import Path
from zipfile import ZipFile
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("app", type=Path)
parser.add_argument("--baseline", action="store_true")
parser.add_argument("--narrow", action="store_true")
parser.add_argument("--second-set", action="store_true")
parser.add_argument("--layered", action="store_true")
parser.add_argument("--capture", action="store_true")
parser.add_argument("--album", action="store_true")
args = parser.parse_args()
run = ROOT / "out" / ("portrait-transparency-" + uuid.uuid4().hex[:8])
inns = run / "Inns"; inns.mkdir(parents=True)
art = run / "Art"; art.mkdir()
scenario = run / "Scenario" / "probe.wsn"; scenario.parent.mkdir()
GREEN=(0,255,0); MARK=(232,19,77); NEAR=(8,249,8); ORANGE=(255,96,0)
def opaque(form, name):
    im=Image.new("RGB",(74,94),GREEN);d=ImageDraw.Draw(im)
    d.rectangle((10,10,63,83),fill=MARK);d.rectangle((20,20,35,35),fill=GREEN)
    d.rectangle((40,40,55,55),fill=NEAR)
    if form=="P": im=im.quantize(colors=3)
    path=art/name;im.save(path);return path
bmp=opaque("RGB","mask.bmp");rgb=opaque("RGB","mask.png");pal=opaque("P","palette.png")
clear=art/"clear.png";Image.new("RGBA",(74,94),(0,0,0,0)).save(clear)
solid=art/"solid.bmp";Image.new("RGB",(74,94),GREEN).save(solid)
rgba=art/"rgba.png";im=Image.new("RGBA",(74,94),ORANGE+(255,));ImageDraw.Draw(im).rectangle((20,20,50,60),fill=MARK+(128,));im.save(rgba)
trns=art/"trns.png";im=Image.new("P",(74,94),0);im.putpalette(list(ORANGE+MARK+GREEN)+[0]*759);ImageDraw.Draw(im).rectangle((15,15,60,80),fill=1);ImageDraw.Draw(im).rectangle((25,25,40,40),fill=2);im.save(trns,transparency=2)
jpg=art/"photo.jpg";Image.new("RGB",(74,94),(32,72,230)).save(jpg,quality=100)
bad=art/"bad.png";bad.write_bytes(b"broken")
# The original cache filename must not force an alpha PNG to use a corner key.
oldcache=art/"old.cwkey";im=Image.new("RGBA",(74,94),ORANGE+(255,));ImageDraw.Draw(im).rectangle((16,16,57,77),fill=MARK+(255,));buffer=io.BytesIO();im.save(buffer,format="PNG");oldcache.write_bytes(buffer.getvalue())
opaque_rgba=art/"opaque-rgba.png";im.save(opaque_rgba)
files = [None, bmp, rgb, clear, rgba, jpg] if not args.second_set else [None, solid, pal, trns, bad, art/"absent.png"]
names=["None", "BMP", "RGB", "Alpha", "RGBA", "JPEG"] if not args.second_set else ["None", "Solid", "Palette", "tRNS", "Broken", "Missing"]
if args.layered:
    files=[None,oldcache,jpg,jpg,opaque_rgba,trns]
    names=["None","Legacy cache","Layered JPEG","Direct JPEG","Opaque RGBA","tRNS"]
members=[]
for i,(name,path) in enumerate(zip(names,files)):
    member=dict(name=name, level=4, coupons={f"probe{i}":1})
    if path is not None and i==2:
        data=list(path.read_bytes())
        member["source_profile"]=dict(portraits=[data])
        if args.layered:
            member["source_profile"]["portrait_layers"]=[dict(path="portrait.jpg", position="default",density=1,image=data)]
    else:
        member["registration"]=dict(id=i+1, profile=dict(sex="男性",age="若者",aptitude="標準型",traits=[],portrait=str(path) if path else None))
    members.append(member)
save=inns/"test.json"
fixture=dict(format="reiwa-cardwirth-inn",version=8,name="Portrait test",party=dict(money=123,backpack=[],members=members),adventurers=[],shared_money=4321,last_adventurer_id=6)
if args.album:
    fixture["version"]=9
    fixture["album"]=[dict(name="Album BMP",level=4,coupons={},source_profile=dict(portraits=[list(bmp.read_bytes())])),
        dict(name="Album None",level=4,coupons={})]
save.write_text(json.dumps(fixture,ensure_ascii=False),"utf8")
hashes={p:hashlib.sha256(p.read_bytes()).hexdigest() for p in art.iterdir()}
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow,HasFolderSettings=True)),"utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({role:dict(scale=1.5) for role in ("dialog","body","heading","button","choice","listItem","listDetail","tab","status","input")} if args.narrow else {}),"utf8")
# The same text for all six speakers lets us compare the painted text's starting x.
menu=[];cells=[]
for i,name in enumerate(names):
    talk='<Talk type="Dialog" targetm="Selected"><Dialogs><Dialog><Text>ABCDEFGHIJKLMNOPQRSTUVWXYZ 1234567890 ABCDEFGHIJKLMNOPQRSTUVWXYZ</Text></Dialog></Dialogs></Talk>'
    select=f'<Branch type="Select" method="Valued"><Coupons><Coupon value="1">probe{i}</Coupon></Coupons><Contents><Start name="○"><Contents>{talk}</Contents></Start></Contents></Branch>'
    menu.append(f'<MenuCard><Property><Name>Talk {i}</Name><ImagePaths><PCNumber>{i+1}</PCNumber></ImagePaths><Location left="{8+i*103}" top="116"/><Size scale="100%"/></Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents>{select}</Contents></Event></Events></MenuCard>')
    cells.append(f'<PCCell expand="True"><PCNumber>{i+1}</PCNumber><Location left="{12+i*103}" top="5"/><Size width="74" height="94"/><Layer>3</Layer></PCCell>')
summary='<Summary dataVersion="5"><Property><Name>Portrait probe</Name><Author>Test</Author><StartAreaId>1</StartAreaId></Property></Summary>'
bg='<ColorCell><Color r="16" g="87" b="173" a="255"/><Location left="0" top="0"/><Size width="632" height="420"/><Layer>0</Layer></ColorCell>'
if args.capture:
    # Force the logical stage raster path over the party cards without altering
    # their intended colors: an additive black cell is a no-op.
    cells.append('<ColorCell><BlendMode>Add</BlendMode><Color r="0" g="0" b="0" a="255"/><Location left="0" top="280"/><Size width="632" height="140"/><Layer>201</Layer></ColorCell>')
area=f'<Area><Property><Id>1</Id><Name>Probe</Name></Property><BgImages>{bg}{"".join(cells)}</BgImages><MenuCards spreadtype="Custom">{"".join(menu)}</MenuCards></Area>'
with ZipFile(scenario,"w") as z:z.writestr("Summary.xml",summary);z.writestr("Area/01.xml",area)
print("artifacts:",run,flush=True)
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario.parent),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=ROOT) as proc:
    ready=json.loads(proc.stdout.readline());assert ready["ready"],ready
    def req(command,**kw):
        proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush()
        result=json.loads(proc.stdout.readline());assert result.get("ok"),(command,kw,result)
        return result["result"]
    def act(name,typ="Button"):
        req("wait",name=name,type=typ);req("activate",name=name,type=typ)
    def capture(label):
        time.sleep(.8);path=run/(label+".png");req("screenshot",path=str(path))
        return Image.open(path).convert("RGB")
    def count(im, rgb):return sum(n for n,c in im.getcolors(20000000) if c==rgb)
    def verify(im,label):
        counts={str(c):count(im,c) for c in (GREEN,MARK,NEAR,ORANGE)}
        print(label,counts,flush=True)
        if not args.baseline:
            assert counts[str(GREEN)]==0,(label,counts)
            assert counts[str(MARK)]>10,(label,counts)
            if not args.second_set and not args.layered: assert counts[str(NEAR)]>10,(label,counts)
            assert counts[str(ORANGE)]>10,(label,counts)
    try:
        req("resize",width=650 if args.narrow else 1300,height=540 if args.narrow else 900)
        act("スタート");act("Portrait test","ListItem");act("入る")
        verify(capture("inn"),"inn")
        if args.album:
            act("アルバム")
            capture("album-none")
            act("Album BMP　Lv. 4","ListItem")
            im=capture("album-bmp")
            assert count(im,MARK)>20 and count(im,GREEN)==0
            act("宿へ戻る")
        act("貼紙を見る")
        if args.narrow: act("詳細")
        act("依頼を受ける");req("wait",name="Talk 0",type="Button")
        verify(capture("field"),"field")
        starts=[]
        for i,name in enumerate(names):
            act(f"Talk {i}");req("wait",name="OK",type="Button")
            im=capture("talk-"+str(i))
            # Only the first lines of dialogue contain white ink in this fixture.
            band=im.crop((0,round(im.height*.15),im.width,round(im.height*.23)))
            xs=[x for y in range(band.height) for x in range(band.width)
                if min(band.getpixel((x,y)))>210]
            assert xs, name
            starts.append(min(xs))
            if not args.baseline and args.layered and i in (2,3):
                # Solid JPEG uses an opaque blue block. Inspect the actual
                # dialogue portrait column (not the blue backdrop/party row).
                area=im.crop((starts[0],round(im.height*.24),starts[1],round(im.height*.40)))
                blue=sum(n for n,c in area.getcolors(20000000) if c[2]>180 and c[0]<65 and c[1]<100)
                assert blue>100,(name,blue)
            act("OK");req("wait",name=f"Talk {i}",type="Button")
        print("dialogue text starts:",starts,flush=True)
        # Fully transparent images retain the exact same inset as visible art.
        # Missing/corrupt files, by contrast, use the same width as no image.
        for i in ([4,5] if args.second_set else []):
            assert abs(starts[i]-starts[0])<=2,starts
        for i in ([1,2,3] if args.second_set else [1,2,3,4,5]):
            assert starts[i]-starts[0]>40 and abs(starts[i]-starts[1])<=2,starts
        assert hashes=={p:hashlib.sha256(p.read_bytes()).hexdigest() for p in art.iterdir()}
    finally:
        assert req("force-quit")["exited"];proc.wait(timeout=15)

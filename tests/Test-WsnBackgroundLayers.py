"""Validate WSN scene layers in the real IWA window, without third-party assets."""
import argparse
import json
from pathlib import Path
import subprocess
import time
import uuid
from zipfile import ZipFile

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
COVER = (21, 117, 203)
FRONT = (192, 41, 144)


def fixture(path):
    def cell(layer, rgb, x, width, flag=""):
        r,g,b=rgb
        return f'<ColorCell><BlendMode>Normal</BlendMode><Color r="{r}" g="{g}" b="{b}" a="255"/><Flag>{flag}</Flag><Location left="{x}" top="0"/><Size width="{width}" height="{420 if layer==0 else 145}"/><Layer>{layer}</Layer></ColorCell>'

    def card(name, x, layer, effect=""):
        event = (f'<Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine>{effect}</ContentsLine></Contents></Event></Events>' if effect else '')
        return f'<MenuCard><Property><Name>{name}</Name><CardGroup>{name}</CardGroup><Location left="{x}" top="15"/><Size scale="100%"/><Layer>{layer}</Layer></Property>{event}</MenuCard>'

    cells = cell(0,(18,38,30),0,632) + cell(101,COVER,0,325,"show") + cell(201,FRONT,330,302)
    hide = '<Set type="Flag" flag="show" value="False"/><Redisplay/><Talk type="Message"><Text>Cleared</Text></Talk>'
    show = '<Set type="Flag" flag="show" value="True"/><Redisplay/><Move type="Card" cardgroup="Lower" positiontype="Relative" x="15" y="0" layer="100" cardspeed="10" overridecardspeed="True"/>'
    cards = card("Lower",20,100,hide)+card("Same",120,101)+card("Above",220,102,show)+card("Front lower",350,199)+card("Front upper",460,202)
    summary = '<Summary dataVersion="4" wsnversion="4"><Property><Name>Layer probe</Name><Author>Test</Author><StartAreaId>1</StartAreaId></Property><Flags><Flag default="True"><Name>show</Name><True>On</True><False>Off</False></Flag></Flags></Summary>'
    area = f'<Area><Property><Id>1</Id><Name>Area</Name></Property><BgImages>{cells}</BgImages><MenuCards spreadtype="Custom">{cards}</MenuCards></Area>'
    path.parent.mkdir(parents=True,exist_ok=True)
    with ZipFile(path,"w") as z:
        z.writestr("Summary.xml",summary)
        z.writestr("Area/01.xml",area)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("app", type=Path)
    parser.add_argument("--dark",action="store_true")
    parser.add_argument("--narrow",action="store_true")
    parser.add_argument("--large-text",action="store_true")
    args=parser.parse_args()
    run=ROOT/"out"/("wsn-bg-layers-"+uuid.uuid4().hex[:8])
    inns=run/"Inns";inns.mkdir(parents=True)
    scenario=run/"Scenario"/"Layer.wsn";fixture(scenario)
    settings=run/"settings.json"
    settings.write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.dark)),encoding="utf8")
    fonts=run/"fonts.json"
    fonts.write_text(json.dumps({role:{"scale":1.5} for role in ("heading","input","listItem","listDetail","button","status","body","tab")} if args.large_text else {}),encoding="utf8")
    (inns/"test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="Layer test",party=dict(money=0,backpack=[],members=[dict(name="Hero",coupons={},level=2)]),adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding="utf8")
    with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario.parent),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=ROOT) as p:
        ready=json.loads(p.stdout.readline());assert ready["ready"],ready
        print("artifacts:",run,flush=True)
        def req(command,**kw):
            p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
            reply=json.loads(p.stdout.readline());assert reply.get("ok"),(command,kw,reply);return reply["result"]
        def act(name,kind="Button"):
            req("wait",name=name,type=kind);req("activate",name=name,type=kind);time.sleep(.5)
        def shot(label):
            file=run/(label+".png");req("screenshot",path=str(file))
            view=req("state",text=True,bounds=True)
            (run/(label+".json")).write_text(json.dumps(view,ensure_ascii=False),encoding="utf8")
            return file,view
        def fraction(capture,name,rgb):
            file,view=capture
            card,=[c for c in view["controls"] if c["name"]==name and c["type"]=="Button"]
            b=card["bounds"];w=view["window"]
            # Interior crop avoids the theme border and focus ring.
            x=b["x"]-w["x"];y=b["y"]-w["y"]
            box=tuple(round(v) for v in (x+b["width"]*.2,y+b["height"]*.2,x+b["width"]*.8,y+b["height"]*.8))
            with Image.open(file) as im:
                crop=im.convert("RGB").crop(box)
                good=sum(n for n,c in crop.getcolors(crop.width*crop.height) if all(abs(a-b)<=5 for a,b in zip(c,rgb)))
                return good/(crop.width*crop.height)
        try:
            req("resize",width=650 if args.narrow else 1600,height=540 if args.narrow else 900)
            act("スタート");act("Layer test","ListItem");act("入る");act("貼紙を見る")
            if args.narrow: act("詳細")
            act("依頼を受ける")
            req("wait",name="Lower",type="Button");time.sleep(.8)
            before=shot("before")
            for name,rgb,covered in [("Lower",COVER,True),("Same",COVER,False),("Above",COVER,False),("Front lower",FRONT,True),("Front upper",FRONT,False)]:
                f=fraction(before,name,rgb)
                assert f>.95 if covered else f<.1,(name,f,covered)
            # A covered card is deliberately still a clickable authored hit region.
            act("Lower");req("wait",name="OK",type="Button");shot("dialogue");act("OK")
            req("wait",name="Lower",type="Button");time.sleep(.7)
            after=shot("after");assert fraction(after,"Lower",COVER)<.1
            act("Above");req("wait",name="Lower",type="Button");time.sleep(.7)
            restored=shot("restored");assert fraction(restored,"Lower",COVER)>.95
            def lower_x(capture):
                return next(c["bounds"]["x"] for c in capture[1]["controls"] if c["type"]=="Button" and c["name"]=="Lower")
            assert lower_x(restored)>lower_x(after)+5, (lower_x(restored),lower_x(after))
            print("Layer 100/101/102 and 199/201/202, covered-card input, redisplay and move passed",flush=True)
        except Exception:
            try:shot("failure")
            except Exception:pass
            raise
        finally:
            assert req("force-quit")["exited"] is True


if __name__=="__main__":
    main()

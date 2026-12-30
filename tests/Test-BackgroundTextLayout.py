"""Background text layout: authored height, font fallback, line spacing and clip."""
import argparse
import json
import os
import subprocess
import time
import uuid
from pathlib import Path
from xml.sax.saxutils import escape
from zipfile import ZipFile
from PIL import Image

ROOT=Path(__file__).resolve().parents[1]
MISSING="REIWA Missing Fixture Font 20261231"
TITLE="Scenario Title\n　　　　　　日本語の題名？"


def text_cell(text, x, y, w, h, size, font=MISSING, color=(255,255,255), border=None, bold=False):
    r,g,b=color
    outline=""
    if border:
        outline=f'<Bordering type="{border}" width="2"><Color r="25" g="220" b="25" a="255"/></Bordering>'
    return (f'<TextCell><Text>{escape(text)}</Text><Font size="{size}" bold="{str(bold)}">{escape(font)}</Font>'
            f'<Vertical>False</Vertical><Color r="{r}" g="{g}" b="{b}" a="255"/>{outline}'
            '<Antialias>True</Antialias><UpdateType>Fixed</UpdateType>'
            f'<Location left="{x}" top="{y}"/><Size width="{w}" height="{h}"/><Layer>3</Layer></TextCell>')


def fixture(path):
    cells='<ColorCell><BlendMode>Normal</BlendMode><Color r="0" g="0" b="0" a="255"/><Location left="0" top="0"/><Size width="632" height="420"/><Layer>0</Layer></ColorCell>'
    cells+=text_cell(TITLE,40,5,546,79,37)
    cells+=text_cell(TITLE,40,90,546,110,37)
    cells+=text_cell("Outline\n\n終端？",20,204,278,92,23,font="Arial",border="Outline")
    cells+=text_cell("Inline\n\n終端？",322,204,278,92,23,border="Inline")
    cells+=text_cell("CLIP\nSECOND",320,305,180,23,37,color=(255,30,30))
    cells+=text_cell("Single",320,345,180,36,23,font="Arial",color=(255,210,20),bold=True)
    menu='<MenuCard><Property><Name>Probe</Name><Location left="520" top="280"/><Size scale="100%"/><Layer>100</Layer></Property></MenuCard>'
    summary='<Summary dataVersion="5"><Property><Name>Text layout probe</Name><Author>Test</Author><StartAreaId>1</StartAreaId></Property></Summary>'
    area=f'<Area><Property><Id>1</Id><Name>Probe</Name></Property><BgImages>{cells}</BgImages><MenuCards spreadtype="Custom">{menu}</MenuCards></Area>'
    path.parent.mkdir(parents=True)
    with ZipFile(path,"w") as archive:
        archive.writestr("Summary.xml",summary)
        archive.writestr("Area/01.xml",area)


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("app",type=Path)
    p.add_argument("--narrow",action="store_true")
    p.add_argument("--baseline",action="store_true",help="Record measurements from the old build; assert the missing lower glyphs.")
    p.add_argument("--compare-old",type=Path,help="Baseline artifacts from the same width; ensure the first and second glyphs retain their full ink.")
    args=p.parse_args()
    run=ROOT/"out"/("text-layout-"+uuid.uuid4().hex[:8]);inns=run/"Inns";inns.mkdir(parents=True)
    scenario=run/"Scenario"/"probe.wsn";fixture(scenario)
    (run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,
        OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow,HasFolderSettings=True)),"utf8")
    fonts=run/"fonts.json"
    fonts.write_text(json.dumps({role:{"scale":1.5} for role in
        ("dialog","body","heading","button","choice","listItem","listDetail","tab","status","input")} if args.narrow else {}),"utf8")
    (inns/"probe.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="Text test",
        party=dict(money=0,backpack=[],members=[dict(name="Tester",level=2,coupons={})]),adventurers=[])),"utf8")
    print("artifacts:",run,flush=True)
    with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),
            "-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario.parent),"-FontSettings",str(fonts)],
            stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=ROOT) as proc:
        ready=json.loads(proc.stdout.readline());assert ready["ready"],ready
        def req(command,**kw):
            proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush()
            result=json.loads(proc.stdout.readline());assert result.get("ok"),result
            return result["result"]
        def act(name,typ="Button"):
            req("wait",name=name,type=typ);req("activate",name=name,type=typ)
        try:
            req("resize",width=650 if args.narrow else 1300,height=540 if args.narrow else 900)
            act("スタート");act("Text test","ListItem");act("入る");act("貼紙を見る")
            if args.narrow:
                act("詳細")
            act("依頼を受ける");req("wait",name="Probe",type="Button");time.sleep(.7)
            screenshot=run/"layout.png";req("screenshot",path=str(screenshot));snapshot=req("state",text=True,bounds=True)
            (run/"state.json").write_text(json.dumps(snapshot,ensure_ascii=False),"utf8")
            card=next(c for c in snapshot["controls"] if c["type"]=="Button" and c["name"]=="Probe")
            b=card["bounds"];w=snapshot["window"];scale=b["width"]/80
            ox=b["x"]-w["x"]-520*scale;oy=b["y"]-w["y"]-280*scale
            im=Image.open(screenshot).convert("RGB")
            def crop(x,y,w,h):
                return im.crop(tuple(round(a) for a in (ox+x*scale,oy+y*scale,ox+(x+w)*scale,oy+(y+h)*scale)))
            def measure(image,predicate):
                rows=[sum(predicate(pixel) for pixel in [image.getpixel((x,y)) for x in range(image.width)]) for y in range(image.height)]
                occupied=[y for y,n in enumerate(rows) if n>=2]
                return dict(count=sum(rows),top=occupied[0] if occupied else None,bottom=occupied[-1] if occupied else None,rows=rows)
            white=lambda p:min(p)>135
            red=lambda p:p[0]>130 and p[1]<90 and p[2]<90
            yellow=lambda p:p[0]>150 and p[1]>130 and p[2]<90
            green=lambda p:p[1]>140 and p[0]<110 and p[2]<110
            short=crop(40,5,546,79);tall=crop(40,90,546,110)
            short.save(run/"short.png");tall.save(run/"reference.png")
            a=measure(short,white);b=measure(tall,white)
            cut=measure(crop(320,305,180,23),red)
            leak=measure(crop(320,328,180,14),red)
            multiline=[]
            for x in (20,322):
                sample=crop(x,204,278,92);sample.save(run/f"border-{x}.png")
                info=measure(sample,white);outline=measure(sample,green)
                multiline.append((info,outline))
            single=measure(crop(320,345,180,36),yellow)
            report=dict(scale=scale,short=a,reference=b,clip=cut,leak=leak,multiline=multiline,single=single)
            (run/"metrics.json").write_text(json.dumps(report,indent=2),"utf8")
            print("scale",scale,"short",a["count"],"reference",b["count"],"last ink",a["bottom"],b["bottom"],"clip",cut["count"],"leak",leak["count"],flush=True)
            if args.baseline:
                assert a["count"] < b["count"]*.9 and b["bottom"]>=short.height,report
            else:
                assert a["count"] >= b["count"]*.90 and a["count"] <= b["count"]*1.10,report
                # With the fixture's default face, the first line has a
                # visible top margin. Compression must not clip its top edge.
                assert a["top"] is not None and a["top"] > 0,report
                assert a["bottom"] is not None and b["bottom"] is not None and abs(a["bottom"]-b["bottom"])<=3,report
                assert b["bottom"]<short.height,report
                if args.compare_old:
                    baseline=json.loads((args.compare_old/"metrics.json").read_text(encoding="utf8"))
                    assert abs(baseline["scale"]-scale)<.02,baseline["scale"]
                    def line_stats(info):
                        occupied=[i for i,n in enumerate(info["rows"]) if n>=2]
                        assert len(occupied)>2
                        split=max(range(1,len(occupied)),key=lambda i:occupied[i]-occupied[i-1])
                        return [(len(group),sum(info["rows"][i] for i in group)) for group in (occupied[:split],occupied[split:])]
                    reference_stats=line_stats(baseline["reference"])
                    actual_stats=line_stats(b)
                    print("old line ink/height",reference_stats,"new",actual_stats,flush=True)
                    for (old_height,old_count),(height,count) in zip(reference_stats,actual_stats):
                        assert abs(height-old_height)<=max(2,round(scale*2)),(reference_stats,actual_stats)
                        assert .92 <= count/old_count <= 1.08,(reference_stats,actual_stats)
                assert cut["count"]>10 and leak["count"]<5,report
                assert single["count"]>10,report
                for info,outline in multiline:
                    assert info["count"]>20 and outline["count"]>20,report
                    # The empty middle line must remain empty even when a line
                    # has a border. Require a gap well beyond ordinary glyphs.
                    occupied=[i for i,n in enumerate(info["rows"]) if n>=2]
                    assert any(y-x > max(5,round(17*scale)) for x,y in zip(occupied,occupied[1:])),report
            print("PASS",flush=True)
        finally:
            assert req("force-quit")["exited"]


if __name__=="__main__":
    main()

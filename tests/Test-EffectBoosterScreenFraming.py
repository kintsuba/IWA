"""Check real IWA full-screen EffectBooster at 1600x900 and a narrow window."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from contextlib import contextmanager
from PIL import Image, ImageChops

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
base = (24, 35, 48)
for width, height in ((1600, 900), (1000, 720)):
    scratch = root / 'out' / ('eb-screen-framing-' + uuid.uuid4().hex[:8])
    inns = scratch / 'Inns'; inns.mkdir(parents=True)
    scenario = scratch / 'Scenario' / '全画面演出検証'; (scenario / 'Area').mkdir(parents=True)
    settings = scratch / 'settings.json'
    settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
        OpenLastInn=False, ShareDiscordActivity=False, NumericDisplay=1, HasFolderSettings=True)), encoding='utf8')
    (inns / 'test.json').write_text(json.dumps(dict(format='reiwa-cardwirth-inn', version=7,
        name='検証の宿', party=dict(money=0, backpack=[], members=[dict(name='一人目', coupons={}, level=2),
        dict(name='二人目', coupons={}, level=2)]), adventurers=[], gossips=[], completion_stamps=[],
        last_adventurer_id=1)), encoding='utf8')
    (scenario / 'Summary.xml').write_text('<Summary dataVersion="4"><Property><Name>全画面演出検証</Name><Author>検証用</Author><Description>全画面演出</Description><StartAreaId>1</StartAreaId></Property></Summary>', encoding='utf8')
    base_cell = '<ColorCell><BlendMode>Normal</BlendMode><Color r="24" g="35" b="48" a="255"/><Location left="0" top="0"/><Size width="632" height="420"/></ColorCell>'
    def cell(path):
        return f'<BgImage mask="False"><ImagePath>{path}</ImagePath><Location left="0" top="0"/><Size width="632" height="420"/></BgImage>'
    (scenario / 'Area' / '01.xml').write_text(f'<Area><Property><Id>1</Id><Name>検証</Name></Property><BgImages>{base_cell}</BgImages><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine><Talk type="Message"><Text>開始</Text></Talk><Change type="BgImage"><BgImages>{cell("fade.jpy1")}</BgImages></Change><Talk type="Message"><Text>演出完了</Text></Talk><Change type="BgImage"><BgImages>{cell("pattern.jpy1")}</BgImages></Change><Talk type="Message"><Text>模様あり</Text></Talk><End complete="True"/></ContentsLine></Contents></Event></Events></Area>', encoding='utf8')
    (scenario / 'fade.jpy1').write_text('[init]\nbackwidth=632\nbackheight=420\nbackcolor=#182330\n[dark]\nwidth=632\nheight=420\ncolor=#000000\ntransparent=0\nvisible=0\npaintmode=3\nalpha=128\nanimation=3\nanimeposition=0,0\nwait=-1\n[flash]\nwidth=632\nheight=420\ncolor=#ffffff\ntransparent=0\nvisible=0\npaintmode=3\nalpha=64\nanimation=3\nanimeposition=0,0\nwait=-1\n', encoding='ascii')
    pattern = Image.new('RGB', (632,420), base); pattern.paste((180,50,20), (240,15,390,70)); pattern.save(scenario/'pattern.bmp')
    (scenario / 'pattern.jpy1').write_text('[init]\nbackwidth=632\nbackheight=420\nbackcolor=#182330\n[pattern]\nfilename=pattern.bmp\ntransparent=0\nposition=0,0\n', encoding='ascii')
    @contextmanager
    def client():
        with subprocess.Popen(['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),
                '-Executable',str(app),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenario.parent),
                '-FontSettings',str(settings)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,
                encoding='utf8',cwd=root) as p:
            ready=json.loads(p.stdout.readline()); assert ready['ready'], ready
            def req(command,**kw):
                p.stdin.write(json.dumps(dict(command=command,**kw))+'\n');p.stdin.flush()
                r=json.loads(p.stdout.readline());assert r.get('ok'),(command,kw,r);return r.get('result')
            def act(name,kind='Button'):
                req('wait',name=name,type=kind);req('activate',name=name,type=kind);time.sleep(.4)
            def shot(name):
                time.sleep(.7); path=scratch/(name+'.png'); meta=req('screenshot',path=str(path))
                return Image.open(path).convert('RGB'),meta
            try:
                req('resize',width=width,height=height)
                yield req,act,shot
            finally:
                if p.poll() is None:
                    result=req('force-quit');assert result['exited'],result;p.wait(timeout=15)
    with client() as (req,act,shot):
        act('スタート');act('入る');act('貼紙を見る');act('依頼を受ける');req('wait',name='OK',type='Button')
        before,meta=shot('before');act('OK');req('wait',name='演出を続ける',type='Button');dark,_=shot('dark')
        act('冒険を中断');act('中断して宿へ戻る');req('wait',name='冒険の再開',type='Button')
    with client() as (req,act,shot):
        act('スタート');act('入る');act('冒険の再開');req('wait',name='演出を続ける',type='Button');resumed,_=shot('resumed')
        # Real pointer input also covers the newly letterboxed margin; opt in
        # when Windows permits moving the pointer. Otherwise use the accessible
        # action without disturbing the user's physical inputs.
        pointer = '--pointer' in sys.argv
        if pointer:
            req('left-click' if width == 1600 else 'right-click',x=50,y=90)
        else:
            act('演出を続ける')
        req('wait',name='演出を続ける',type='Button');flash,_=shot('flash')
        if pointer:
            if width == 1600: req('left-click',x=350,y=740)
            else: req('key',key='Space')
        else:
            act('演出を続ける')
        req('wait',name='OK',type='Button');req('wait',name='演出を続ける',type='Button',until='absent');after,_=shot('after')
        act('OK');req('wait',name='OK',type='Button');pattern,_=shot('pattern')
    print(width,height,scratch, before.size,flush=True)
    assert before.size == (width,height), before.size
    bands = [ch.point(lambda value, wanted=wanted: 255 if abs(value-wanted)<=2 else 0)
             for ch,wanted in zip(before.split(),base)]
    box=ImageChops.multiply(ImageChops.multiply(bands[0],bands[1]),bands[2]).getbbox()
    assert box, scratch
    x,y,x2,y2=box
    zoom=(x2-x)/632
    assert abs(y2-y-420*zoom)<=3,(box,zoom)
    # All fills cover the authored stage, including the space beside the party,
    # while the aspect-ratio letterbox remains unchanged.
    points=[(x+12,y+25),(x2-12,y+25),(x+6,y2-12),(x2-6,y2-12)]
    for pt in points:
        assert before.getpixel(pt)==base,(pt,before.getpixel(pt))
        assert dark.getpixel(pt)==resumed.getpixel(pt),(pt,dark.getpixel(pt),resumed.getpixel(pt))
        assert all(abs(d-b*127/255)<=2 for b,d in zip(base,dark.getpixel(pt)))
        assert all(abs(f-(b*191+255*64)/255)<=2 for b,f in zip(base,flash.getpixel(pt)))
        assert after.getpixel(pt)==before.getpixel(pt),(pt,after.getpixel(pt),before.getpixel(pt))
    outside=(meta['clientLeft']+12,meta['clientTop']+25)
    if outside[0]<x or outside[1]<y:
        assert all(im.getpixel(outside)==(20,22,21) for im in (before,dark,resumed,flash,after,pattern))
    # The former button occupied the center of the upper stage near its bottom.
    # Use the logical coordinates; this band lies above the fixed party row.
    for im in (dark,resumed,flash):
        color=im.getpixel(points[0]); band=im.crop((width//2-65,round(y+210*zoom),width//2+65,round(y+270*zoom)))
        assert band.getextrema()==tuple((c,c) for c in color),band.getextrema()
    face=before.getpixel((round(x+30*zoom),round(y+340*zoom)))
    def card_bounds(im):
        area=im.crop((x,round(y+285*zoom),x2,y2))
        mask=[ch.point(lambda value, wanted=wanted: 255 if abs(value-wanted)<=3 else 0) for ch,wanted in zip(area.split(),face)]
        return ImageChops.multiply(ImageChops.multiply(mask[0],mask[1]),mask[2]).getbbox()
    assert card_bounds(before) is not None
    assert card_bounds(before)==card_bounds(after),(card_bounds(before),card_bounds(after))
    footer=(200,height-25)
    assert len({im.getpixel(footer) for im in (before,dark,resumed,flash,after)})==1
    print('authored stage color and card bounds preserved, letterbox unchanged',flush=True)

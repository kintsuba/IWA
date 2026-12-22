"""Exercise actual IWA framing in hidden/revealed/hidden menu states and plain areas."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import Image

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
scratch = root / 'out' / ('scene-framing-' + uuid.uuid4().hex[:8])
scenario = scratch / 'Scenario' / '座標枠検証'
(scenario / 'Area').mkdir(parents=True)
inns = scratch / 'Inns'; inns.mkdir()
settings = scratch / 'settings.json'
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
                                    OpenLastInn=False, ShareDiscordActivity=False)), encoding='utf8')
(inns / 'test.json').write_text(json.dumps(dict(
    format='reiwa-cardwirth-inn', version=7, name='座標試験の宿',
    party=dict(money=0, backpack=[], members=[dict(name='冒険者', coupons={}, level=1)]),
    adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=1,
)), encoding='utf8')
(scenario / 'Summary.xml').write_text('''<Summary dataVersion="4"><Property><Name>座標枠検証</Name>
<Author>検証用</Author><Description>座標表示</Description><Level min="1" max="3"/><StartAreaId>1</StartAreaId>
</Property><Flags><Flag default="False"><Name>表示</Name><True>Show</True><False>Hide</False></Flag></Flags></Summary>''', encoding='utf8')
# A uniform color is a direct proxy for background extent, independent of transient dialogue/cards.
base_rgb=(32, 160, 111)
Image.new('RGB',(632,420),base_rgb).save(scenario/'Base.bmp')
Image.new('RGB',(74,94),(160,40,20)).save(scenario/'Card.bmp')
base='<BgImages><BgImage><ImagePath>Base.bmp</ImagePath><Location left="0" top="0"/><Size width="632" height="420"/></BgImage></BgImages>'
(scenario / 'Area' / 'Area1.xml').write_text(f'''<Area dataVersion="4"><Property><Id>1</Id><Name>検証</Name></Property>{base}
<Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine>
<Talk type="Message"><Text>表示前</Text></Talk><Set type="Flag" flag="表示" value="True"/><Redisplay/>
</ContentsLine></Contents></Event></Events><MenuCards spreadtype="Custom"><MenuCard><Property>
<Name>露出札</Name><Flag>表示</Flag><ImagePath>Card.bmp</ImagePath><Location left="490" top="14"/><Size scale="100%"/>
</Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine>
<Talk type="Message"><Text>押せました</Text></Talk><Set type="Flag" flag="表示" value="False"/><Redisplay/>
<Talk type="Message"><Text>非表示後</Text></Talk><Change type="Area" id="2"/>
</ContentsLine></Contents></Event></Events></MenuCard></MenuCards></Area>''', encoding='utf8')
(scenario/'Area'/'Area2.xml').write_text(f'''<Area><Property><Id>2</Id><Name>背景のみ</Name></Property>{base}
<Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine>
<Talk type="Message"><Text>全面背景</Text></Talk><End complete="True"/>
</ContentsLine></Contents></Event></Events></Area>''',encoding='utf8')

with subprocess.Popen(['powershell.exe','-NoProfile','-File', str(root/'Inspect-IWA.ps1'),
                       '-Executable',str(app),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenario.parent),
                       '-FontSettings',str(settings)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding='utf8',cwd=root) as p:
    ready=json.loads(p.stdout.readline()); assert ready['ready'], ready
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+'\n');p.stdin.flush();r=json.loads(p.stdout.readline())
        assert r.get('ok'),(command,kw,r);return r.get('result')
    def act(name, kind='Button'):
        req('wait',name=name,type=kind);req('activate',name=name,type=kind);time.sleep(.3)
    def shot(n):
        time.sleep(.7)
        path=scratch/(n+'.png');meta=req('screenshot',path=str(path))
        if 'compat' in n: return None
        im=Image.open(path).convert('RGB')
        ys=range(meta['clientTop']+2,meta['clientTop']+15)
        xs=[x for x in range(meta['clientLeft'],im.width-meta['clientLeft'])
            if any(sum(abs(a-b) for a,b in zip(im.getpixel((x,y)),base_rgb))<8 for y in ys)]
        assert xs,(path,meta)
        return (min(xs),max(xs)+1)
    def pair(n):
        req('resize',width=1040,height=700);wide=shot(n+'-wide')
        req('resize',width=550,height=500);narrow=shot(n+'-narrow')
        req('resize',width=1040,height=700)
        print(n,wide,narrow,flush=True)
        return wide,narrow
    def check_same(a,b):
        assert all(abs(p-q)<=2 for x,y in zip(a,b) for p,q in zip(x,y)),(a,b)
    print('artifact',scratch,flush=True)
    req('resize',width=1040,height=700)
    act('スタート');act('座標試験の宿','ListItem');act('入る');act('貼紙を見る');act('依頼を受ける')
    req('wait',name='OK',type='Button');before=pair('before')
    act('OK');req('wait',name='露出札',type='Button');visible=pair('visible');check_same(before,visible)
    act('露出札');req('wait',name='OK',type='Button');clicked=pair('clicked');check_same(before,clicked)
    act('OK');req('wait',name='OK',type='Button');hidden=pair('hidden');check_same(before,hidden)
    act('冒険のメニュー');act('一時的に原作のレイアウトを使う','MenuItem');pair('compat')
    act('冒険のメニュー');act('一時的に原作のレイアウトを使う','MenuItem');check_same(before,pair('normal-again'))
    act('OK');req('wait',name='OK',type='Button');plain=pair('plain')
    assert plain[0][1]-plain[0][0] >= 1000,plain
    assert before[0][1]-before[0][0] < plain[0][1]-plain[0][0],(before,plain)
    act('OK');req('wait',name='貼紙を見る',type='Button');req('quit')
print('scene framing verified:',scratch)

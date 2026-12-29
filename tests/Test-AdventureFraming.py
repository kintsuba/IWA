"""Adventure field coordinates stay fixed in both dialogue modes and all non-battle states."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import Image, ImageChops

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
scratch = root / 'out' / ('scene-framing-' + uuid.uuid4().hex[:8])
scenario = scratch / 'Scenario' / '座標枠検証'
(scenario / 'Area').mkdir(parents=True)
inns = scratch / 'Inns'; inns.mkdir()
settings = scratch / 'settings.json'
fonts = scratch / 'fonts.json'
fonts.write_text(json.dumps({r: {'scale': 1.5} for r in ('choice','dialog','button','heading','body','status','input','listItem','tab')} if '--large-text' in sys.argv else {}), encoding='utf8')
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
                                    OpenLastInn=False, ShareDiscordActivity=False, DarkMode='--dark' in sys.argv)), encoding='utf8')
(inns / 'test.json').write_text(json.dumps(dict(
    format='reiwa-cardwirth-inn', version=7, name='座標試験の宿',
    party=dict(money=0, backpack=[], members=[dict(name=f'冒険者{i+1}', coupons={}, level=1) for i in range(6)]),
    adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=6,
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
<Talk type="Message"><Text>全面背景</Text></Talk><Start type="Battle" id="1"/>
</ContentsLine></Contents></Event></Events></Area>''',encoding='utf8')

# A deterministic one-enemy battle. The opening event eliminates the enemy;
# starting the round triggers the victory event and returns to the same stage.
(scenario/'Battle').mkdir()
(scenario/'CastCard').mkdir()
kill = ('<Branch type="RandomSelect"><CastRanges><CastRange>Enemy</CastRange></CastRanges>'
        '<Contents><ContentsLine><Start name="○"/><Effect targetm="Selected" effecttype="None" resisttype="Unfail">'
        '<Motions><Motion type="Damage" damagetype="Max" value="1"/></Motions></Effect>'
        '</ContentsLine></Contents></Branch>')
(scenario/'Battle'/'01.xml').write_text(f'<Battle><Property><Id>1</Id><Name>検証戦闘</Name></Property><EnemyCards spreadtype="Auto"><EnemyCard><Property><Id>1</Id></Property></EnemyCard></EnemyCards><Events><Event><Ignitions><Number>5</Number></Ignitions><Contents>{kill}</Contents></Event><Event><Ignitions><Number>1</Number></Ignitions><Contents><Change type="Area" id="3"/></Contents></Event></Events></Battle>',encoding='utf8')
(scenario/'CastCard'/'01.xml').write_text('<CastCard><Property><Id>1</Id><Name>敵</Name><Level>1</Level><Life max="20">20</Life><Status><Bind duration="20"/></Status></Property></CastCard>',encoding='utf8')
(scenario/'Area'/'Area3.xml').write_text(f'<Area><Property><Id>3</Id><Name>戦闘後</Name></Property>{base}<Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine><Talk type="Message"><Text>戦闘後に戻りました</Text></Talk><End complete="True"/></ContentsLine></Contents></Event></Events></Area>',encoding='utf8')

with subprocess.Popen(['powershell.exe','-NoProfile','-File', str(root/'Inspect-IWA.ps1'),
                       '-Executable',str(app),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenario.parent),
                       '-FontSettings',str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding='utf8',cwd=root) as p:
    ready=json.loads(p.stdout.readline()); assert ready['ready'], ready
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+'\n');p.stdin.flush();r=json.loads(p.stdout.readline())
        assert r.get('ok'),(command,kw,r);return r.get('result')
    def act(name, kind='Button'):
        for attempt in range(3):
            req('wait',name=name,type=kind)
            try: req('activate',name=name,type=kind);break
            except AssertionError as error:
                if attempt==2 or 'control is disabled' not in str(error): raise
                time.sleep(.4)
        time.sleep(.3)
    def bounds(view, id):
        b = next(c["bounds"] for c in view["controls"] if c.get("id") == id and "bounds" in c)
        return (b["x"] - view["window"]["x"], b["y"] - view["window"]["y"], b["width"], b["height"])
    def shot(n, menu=False):
        time.sleep(.8)
        path=scratch/(n+'.png');meta=req('screenshot',path=str(path))
        im=Image.open(path).convert('RGB')
        # A uniform, distinctive color makes the exact stage bounds observable
        # even when dialogue or the party obscures its center.
        bands = [ch.point(lambda value, wanted=wanted: 255 if abs(value-wanted)<=5 else 0)
                 for ch,wanted in zip(im.split(),base_rgb)]
        box=ImageChops.multiply(ImageChops.multiply(bands[0],bands[1]),bands[2]).getbbox()
        assert box,(path,meta)
        x,y,x2,y2=box
        zoom=(x2-x)/632
        assert abs((y2-y)-420*zoom)<=3,(n,box,zoom)
        view=req('state',text=True,bounds=True)
        party=[bounds(view,f'AdventurePartyMember{i}') for i in range(6)]
        for i,(px,py,pw,ph) in enumerate(party):
            # UIA bounds can include a small focus border; the logical card
            # positions must still match the visible background transform.
            assert abs(px-(x+(9+104*i)*zoom))<=4,(n,i,box,party)
            assert abs(py-(y+285*zoom))<=5,(n,i,box,party)
            assert abs(pw-95*zoom)<=4 and abs(ph-130*zoom)<=4,(n,i,box,party)
        card=None
        if menu:
            b=next(c['bounds'] for c in view['controls'] if c['name']=='露出札' and c['type']=='Button')
            card=(b['x']-view['window']['x'],b['y']-view['window']['y'],b['width'],b['height'])
            assert abs(card[0]-(x+490*zoom))<=4 and abs(card[1]-(y+14*zoom))<=4,(n,box,card)
        result=(box,tuple(party),card)
        print(n,box,party[0],party[-1],card,flush=True)
        return result
    def pair(n,menu=False):
        result=[]
        for w,h in ((1600,900),(1040,700),(550,500)):
            req('resize',width=w,height=h);result.append(shot(n+'-'+str(w),menu))
        req('resize',width=1040,height=700)
        return result
    def check_same(a,b):
        for (ab,ap,ac),(bb,bp,bc) in zip(a,b):
            assert all(abs(p-q)<=3 for p,q in zip(ab,bb)),(a,b)
            assert all(abs(p-q)<=3 for x,y in zip(ap,bp) for p,q in zip(x,y)),(a,b)
            if ac is not None and bc is not None:
                assert all(abs(p-q)<=3 for p,q in zip(ac,bc)),(ac,bc)
    def toggle():
        act('冒険のメニュー');act('互換レイアウトを使う','MenuItem')
    print('artifact',scratch,flush=True)
    try:
        req('resize',width=1040,height=700)
        act('スタート');act('座標試験の宿','ListItem');act('入る');act('貼紙を見る');act('依頼を受ける')
        req('wait',name='OK',type='Button');before=pair('before')
        act('OK');req('wait',name='露出札',type='Button');visible=pair('visible',True);check_same(before,visible)
        toggle();check_same(visible,pair('visible-compat',True))
        toggle();check_same(visible,pair('visible-normal-again',True))
        act('露出札');req('wait',name='OK',type='Button');clicked=pair('clicked');check_same(before,clicked)
        act('OK');req('wait',name='OK',type='Button');hidden=pair('hidden');check_same(before,hidden)
        toggle();check_same(before,pair('dialogue-compat'))
        toggle();check_same(before,pair('dialogue-normal-again'))
        act('OK');req('wait',name='OK',type='Button');plain=pair('plain');check_same(before,plain)
        act('OK');req('wait',id='BattleStartRound');req('screenshot',path=str(scratch/'battle.png'))
        req('activate',id='BattleStartRound');req('wait',name='OK',type='Button')
        check_same(before,pair('after-battle'))
        act('OK');req('wait',name='貼紙を見る',type='Button')
    finally:
        assert req('force-quit')['exited']
print('scene framing verified:',scratch)

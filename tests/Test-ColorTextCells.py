"""Pixel-check cell blending and text outline in a real IWA window (original fixtures)."""
import argparse,json,subprocess,time,uuid
from pathlib import Path
from zipfile import ZipFile
from PIL import Image

ROOT=Path(__file__).resolve().parents[1]
BASE=(40,80,120)

def cell(layer,mode,rgba,x,y,w,h,flag='',end=None):
    r,g,b,a=rgba
    gradient=''
    if end:
        r2,g2,b2,a2=end
        gradient=f'<Gradient direction="LeftToRight"><EndColor r="{r2}" g="{g2}" b="{b2}" a="{a2}"/></Gradient>'
    return f'<ColorCell><BlendMode>{mode}</BlendMode><Color r="{r}" g="{g}" b="{b}" a="{a}"/>{gradient}<Flag>{flag}</Flag><Location left="{x}" top="{y}"/><Size width="{w}" height="{h}"/><Layer>{layer}</Layer></ColorCell>'

def fixture(path):
    cells=cell(0,'Normal',(*BASE,255),0,0,632,420)
    cells+=cell(1,'Add',(100,50,10,255),-20,0,220,120,'show')
    cells+=cell(2,'Multiply',(128,64,255,255),100,0,200,120,'show')
    cells+=cell(1,'Subtract',(20,40,80,128),300,0,100,120,'show')
    cells+=cell(1,'Add',(0,0,0,255),400,0,200,120,'show',end=(200,100,0,255))
    cells+=cell(1,'Normal',(245,245,245,255),20,150,400,100)
    cells+=cell(101,'Add',(0,30,50,255),440,145,100,130,'show')
    cells+='<TextCell><Text>OUTLINE ABC</Text><Font size="30" bold="True">Arial</Font><Vertical>False</Vertical><Color r="255" g="255" b="255" a="255"/><Bordering type="Outline" width="1"><Color r="0" g="0" b="0" a="255"/></Bordering><Antialias>True</Antialias><UpdateType>Fixed</UpdateType><Location left="40" top="170"/><Size width="370" height="60"/><Layer>3</Layer></TextCell>'
    summary='<Summary dataVersion="5"><Property><Name>Color cell probe</Name><Author>Test</Author><StartAreaId>1</StartAreaId></Property><Flags><Flag default="True"><Name>show</Name><True>On</True><False>Off</False></Flag></Flags></Summary>'
    card='<MenuCard><Property><Name>Toggle</Name><Location left="520" top="280"/><Size scale="100%"/><Layer>100</Layer></Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine><Reverse type="Flag" flag="show"/><Redisplay/></ContentsLine></Contents></Event></Events></MenuCard>'
    card+='<MenuCard><Property><Name>Covered</Name><Location left="450" top="155"/><Size scale="100%"/><Layer>100</Layer></Property></MenuCard>'
    card+='<MenuCard><Property><Name>Battle</Name><Location left="400" top="280"/><Size scale="100%"/><Layer>100</Layer></Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><Start type="Battle" id="1"/></Contents></Event></Events></MenuCard>'
    area=f'<Area><Property><Id>1</Id><Name>Area</Name></Property><BgImages>{cells}</BgImages><MenuCards spreadtype="Custom">{card}</MenuCards></Area>'
    path.parent.mkdir(parents=True)
    battlecells=cell(0,'Normal',(*BASE,255),0,0,632,420)+cell(101,'Add',(0,30,50,255),90,60,115,160)
    foes=''.join(f'<EnemyCard><Property><Id>{i}</Id><Location left="{x}" top="70"/><Size scale="100%"/><Layer>100</Layer></Property></EnemyCard>' for i,x in ((1,100),(2,280)))
    battle=f'<Battle><Property><Id>1</Id><Name>Battle</Name></Property><EnemyCards spreadtype="Custom">{foes}</EnemyCards><Events><Event><Ignitions><Number>5</Number></Ignitions><Contents><Change type="BgImage"><BgImages>{battlecells}</BgImages></Change></Contents></Event></Events></Battle>'
    with ZipFile(path,'w') as z:
        z.writestr('Summary.xml',summary);z.writestr('Area/1.xml',area);z.writestr('Battle/1.xml',battle)
        for i in (1,2):z.writestr(f'CastCard/{i}.xml',f'<CastCard><Property><Id>{i}</Id><Name>Foe {i}</Name><Level>1</Level><Life max="30">30</Life></Property></CastCard>')

def main():
    parser=argparse.ArgumentParser();parser.add_argument('app',type=Path);parser.add_argument('--narrow',action='store_true');args=parser.parse_args()
    run=ROOT/'out'/('cell-blend-'+uuid.uuid4().hex[:8]);inns=run/'Inns';inns.mkdir(parents=True);scenario=run/'Scenario'/'test.wsn';fixture(scenario)
    (run/'settings.json').write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.narrow)),'utf8')
    font=run/'font.json';font.write_text(json.dumps({r:{'scale':1.5} for r in ('heading','button','body','status','input','listItem','listDetail','tab')} if args.narrow else {}),'utf8')
    (inns/'test.json').write_text(json.dumps(dict(format='reiwa-cardwirth-inn',version=7,name='Cell test',party=dict(money=0,backpack=[],members=[dict(name='Tester',coupons={},level=2)]),adventurers=[])),encoding='utf8')
    p=subprocess.Popen(['powershell.exe','-NoProfile','-File',str(ROOT/'Inspect-IWA.ps1'),'-Executable',str(args.app.resolve()),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenario.parent),'-FontSettings',str(font)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding='utf8',cwd=ROOT)
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+'\n');p.stdin.flush();reply=json.loads(p.stdout.readline());assert reply.get('ok'),reply;return reply['result']
    def act(name,kind='Button'):
        req('wait',name=name,type=kind);req('activate',name=name,type=kind);time.sleep(.4)
    def shot(name):
        req('wait',name='Toggle',type='Button');time.sleep(1);file=run/(name+'.png');req('screenshot',path=str(file));v=req('state',text=True,bounds=True);(run/(name+'.json')).write_text(json.dumps(v,ensure_ascii=False),'utf8')
        card=next(c for c in v['controls'] if c['type']=='Button' and c['name']=='Toggle');b=card['bounds'];w=v['window'];scale=b['width']/80;ox=b['x']-w['x']-520*scale;oy=b['y']-w['y']-280*scale
        with Image.open(file) as im:
            im=im.convert('RGB'); pts={x:im.getpixel((round(ox+x*scale),round(oy+60*scale))) for x in (50,150,250,350,500,610)}
            box=tuple(round(a) for a in (ox+40*scale,oy+170*scale,ox+410*scale,oy+230*scale)); crop=im.crop(box); covered=im.getpixel((round(ox+465*scale),round(oy+205*scale))); dark=sum(n for n,c in crop.getcolors(crop.width*crop.height) if max(c)<70)
        print(name,pts,'outline dark pixels',dark,flush=True);return pts,dark,covered
    try:
        assert json.loads(p.stdout.readline())['ready'];print(run,flush=True);req('resize',width=650 if args.narrow else 1600,height=540 if args.narrow else 900)
        act('スタート');act('Cell test','ListItem');act('入る');act('貼紙を見る')
        if args.narrow: act('詳細')
        act('依頼を受ける')
        pts,dark,blended_card=shot('combined'); expected={50:(140,130,130),150:(70,33,130),250:(20,20,120),350:(30,60,80),500:(140,130,120),610:BASE}
        for x,rgb in expected.items():assert all(abs(a-b)<=4 for a,b in zip(pts[x],rgb)),(x,pts[x],rgb)
        assert dark>20,dark
        act('Toggle');pts,dark,plain_card=shot('hidden');assert all(all(abs(a-b)<=3 for a,b in zip(c,BASE)) for c in pts.values()),pts;assert dark>20,dark
        print('card color',plain_card,'->',blended_card,flush=True)
        assert all(abs(a-min(255,b+c))<=6 for a,b,c in zip(blended_card,plain_card,(0,30,50))),(blended_card,plain_card)
        act('Battle');req('wait',id='BattleStartRound');time.sleep(1)
        file=run/'battle.png';req('screenshot',path=str(file));v=req('state',text=True,bounds=True);(run/'battle.json').write_text(json.dumps(v,ensure_ascii=False),'utf8')
        def enemy_pixel(index):
            c=next(c for c in v['controls'] if c.get('id')==f'BattleEnemy{index}');b=c['bounds'];w=v['window']
            with Image.open(file) as im:return im.convert('RGB').getpixel((round(b['x']-w['x']+b['width']*.18),round(b['y']-w['y']+b['height']*.45)))
        first,second=enemy_pixel(0),enemy_pixel(1);print('battle card color',second,'->',first,flush=True)
        assert all(abs(a-min(255,b+c))<=8 for a,b,c in zip(first,second,(0,30,50))),(first,second)
    finally:
        assert req('force-quit')['exited'];p.stdin.close();p.wait(timeout=15)
    print('Color cell and text outline passed',flush=True)
if __name__=='__main__':main()

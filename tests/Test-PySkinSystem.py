from pathlib import Path
import os,sys,subprocess,json,shutil,time,uuid,argparse
import xml.etree.ElementTree as ET
root=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser()
parser.add_argument('--executable',type=Path,required=True)
parser.add_argument('--engine',type=Path,required=True)
parser.add_argument('--skin-root',type=Path,required=True)
parser.add_argument('--skin',default='JUDGMENT',choices=['JUDGMENT','BloodWirth'])
parser.add_argument('--narrow',action='store_true')
parser.add_argument('--battle',action='store_true')
parser.add_argument('--background',action='store_true',help='Exercise background return and a large card in a test-only JUDGMENT copy')
args=parser.parse_args()
run=root/'out'/('skin-system-ui-'+uuid.uuid4().hex[:10]);run.mkdir(parents=True)
inns=run/'Inns';inns.mkdir();skins=run/'Skin';skins.mkdir()
source=args.skin_root/args.skin
skin=skins/args.skin;skin.mkdir()
shutil.copyfile(source/'Skin.xml',skin/'Skin.xml')
# Only locally installed image/XML/script resources. Never play or copy music.
ignore=shutil.ignore_patterns('*.wav','*.ogg','*.mid','*.midi','*.mp3','*.rmi','*.flac')
for directory in ('Resource','Table','EffectBooster'):
    if (source/directory).is_dir():
        shutil.copytree(source/directory,skin/directory,ignore=ignore)
if args.background:
    assert args.skin=='JUDGMENT' and not args.battle
    for area in (skin/'Resource/Xml/Area').glob('*.xml'):
        tree=ET.parse(area); prop=tree.find('./Property')
        if prop is None or prop.findtext('Id')!='10001':continue
        ET.SubElement(prop,'BackgroundAction').text='ReturnSystemArea'
        menu=tree.find('./MenuCards/MenuCard')
        assert menu is not None
        menu.tag='LargeMenuCard'
        tree.write(area,encoding='utf-8',xml_declaration=True)
        break
    else:raise AssertionError('missing JUDGMENT custom area 10001')
world=ET.parse(skin/'Skin.xml').findtext('./Property/Type')
party=dict(money=0,backpack=[])
if args.skin=='JUDGMENT' or args.battle:party.update(money=100,members=[dict(name='検証冒険者',coupons={},level=1)])
path=inns/'Skin-test.json';path.write_text(json.dumps(dict(format='reiwa-cardwirth-inn',version=13,name='スキン検証宿',skin=dict(id=args.skin,type=world),party=party)),encoding='utf8')
(run/'settings.json').write_text(json.dumps({'PlayMusic':False,'PlayEffects':False,'InnAutoSave':False,'OpenLastInn':False,'ShareDiscordActivity':False}),encoding='utf8')
env=os.environ.copy();env['CARDWIRTHRE_ENGINE']=str(args.engine.resolve())
launch=['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),'-Executable',str(args.executable.resolve()),'-InnDirectory',str(inns)]
if args.battle:
    sys.path.insert(0,str(root.parent/'CardWirthRE'/'tests'))
    from wsn_branch_battle import fixture,event
    scenarios=run/'Scenario';scenarios.mkdir()
    fixture(scenarios/'battle.wsn',battle=event('',5))
    launch+=['-ScenarioDirectory',str(scenarios)]
p=subprocess.Popen(launch,stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding='utf8',env=env)
def ask(command,**fields):
    p.stdin.write(json.dumps(dict(command=command,**fields),ensure_ascii=False)+'\n');p.stdin.flush()
    line=p.stdout.readline()
    if not line:raise RuntimeError('inspector closed')
    reply=json.loads(line)
    if not reply.get('ok',False):raise RuntimeError(reply)
    return reply.get('result')
def state():return ask('state',text=True)
def find(name,typ=None,timeout=14):
    end=time.monotonic()+timeout
    while time.monotonic()<end:
        current=state(); hits=[c for c in current['controls'] if c['enabled'] and (c['name']==name or c['name'].startswith(name)) and c['type']!='Text' and (typ is None or c['type']==typ)]
        if hits:return hits[0]
        time.sleep(.2)
    raise RuntimeError(f'missing {name}: {[(c["name"],c["type"]) for c in current["controls"] if c["enabled"]]}')
def click(name,typ=None):
    c=find(name,typ);ask('activate',name=c['name'],type=c['type'])
try:
    print(json.loads(p.stdout.readline()),flush=True)
    click('スタート','Button');click('入る','Button')
    if args.battle:
        click('貼紙を見る','Button');click('依頼を受ける','Button')
        ask('wait',id='BattleStartRound');time.sleep(.8)
        hand=[c for c in state()['controls'] if c['id'].startswith('BattleCard') and c['type']=='Button']
        print('skin hand:',[(c['id'],c['name']) for c in hand],flush=True)
        assert any('攻撃' in c['name'] or 'クリティカル' in c['name'] or '渾身' in c['name'] or 'フェイント' in c['name'] or '防御' in c['name'] for c in hand),hand
        ask('screenshot',path=str(run/'action-cards.png'))
        offensive=next((c for c in hand if any(n in c['name'] for n in ('攻撃','クリティカル','渾身','フェイント')) and c['enabled']),None)
        if offensive:
            ask('activate',id=offensive['id'],type='Button')
            ask('wait',id='BattleEnemy0');ask('activate',id='BattleEnemy0')
        ask('wait',id='BattleStartRound');ask('activate',id='BattleStartRound')
        time.sleep(1);ask('screenshot',path=str(run/'action-round.png'))
        print('JUDGMENT battle hand and round started',run,flush=True)
        sys.exit(0)
    click('スキンの宿画面','Button')
    find('通常の宿へ戻る','Button')
    if args.narrow:ask('resize',width=850,height=700)
    ask('screenshot',path=str(run/'skin-system.png'))
    if args.skin=='JUDGMENT':
        click('裏メニュー');click('口調設定');find('設定終了')
        ask('screenshot',path=str(run/'tone-utility.png'))
        if args.background:
            import struct
            width,height=struct.unpack('>II',(run/'tone-utility.png').read_bytes()[16:24])
            # Physical pointer input needs a visible, unlocked Windows desktop.
            try:
                ask('right-click',x=int(width*.58),y=int(height*.55))
            except RuntimeError as error:
                if 'Windows did not allow moving the mouse pointer' not in str(error):raise
                print('Physical right-click unavailable; large menu rendered, background action covered by RE API tests.',flush=True)
                click('設定終了')
                find('裏メニュー','Button')
                sys.exit(0)
            find('裏メニュー','Button')
            click('通常の宿へ戻る','Button')
            find('スキンの宿画面','Button')
            print('JUDGMENT test copy: large menu and right-click background return verified',run,flush=True)
            sys.exit(0)
        ask('activate',id='SkinSystemCard0',type='Button');click('丁寧口調','Button')
        find('　　丁寧口調');ask('screenshot',path=str(run/'tone-changed.png'))
        click('設定終了');find('裏メニュー')
        click('通常の宿へ戻る','Button');find('スキンの宿画面')
        saved=[json.loads(f.read_text(encoding='utf8')) for f in inns.glob('*.work')]
        if not saved:saved=[json.loads(path.read_text(encoding='utf8'))]
        assert any('＿丁寧口調' in j['party']['members'][0]['coupons'] for j in saved),saved
        click('スキンの宿画面','Button');find('カード置場');click('カード置場')
        find('宿へ戻る')
        print('JUDGMENT: system menus, custom area, return, storage command verified',run,flush=True)
    else:
        click('Close','Button');click('戻る','Button');find('通常の宿へ戻る','Button')
        click('墓所');find('宿へ戻る')
        print('BloodWirth: direct system album command verified',run,flush=True)
finally:
    try:
        result=ask('force-quit');print('force-quit',result,flush=True);assert result['exited']
    finally:
        p.stdin.close();p.wait(timeout=15)

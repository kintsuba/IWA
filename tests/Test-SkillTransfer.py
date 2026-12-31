"""UIA exercise learned skill transfer in the inn and in a real camp."""
import argparse, json, subprocess, time, uuid, sys
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT.parent/'CardWirthRE'/'tests'))
from skill_roundtrip import NAME, skill_wid, create_use_fixture, create_classic_use_fixture

p=argparse.ArgumentParser(description=__doc__);p.add_argument('app',type=Path);p.add_argument('--narrow',action='store_true');p.add_argument('--next',action='store_true');p.add_argument('--dark',action='store_true');p.add_argument('--functional-only',action='store_true');args=p.parse_args()
run=ROOT/'out'/('skill-transfer-'+uuid.uuid4().hex[:8]);inns=run/'Inns';inns.mkdir(parents=True);scenarios=run/'Scenario';scenarios.mkdir()
summary=(create_use_fixture if args.next else create_classic_use_fixture)(scenarios)
inn=inns/'test.json';skill=dict(id=1,name=NAME,origin=str(run),next_wid=list(skill_wid(run.name)),learned=True)
inn.write_text(json.dumps(dict(format='reiwa-cardwirth-inn',version=8,name='技能確認の宿',party=dict(money=100,members=[dict(name='剣士',level=2,coupons={},skills=[skill]),dict(name='魔術師',level=6,coupons={})],backpack=[]),shared_money=0,storage=[]),ensure_ascii=False),'utf8')
(run/'settings.json').write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.dark)),'utf8')
fonts=run/'fonts.json';fonts.write_text(json.dumps({r:{'scale':1.5} for r in ('dialog','heading','button','body','status','input','listItem','listDetail','tab')} if args.narrow else {}),'utf8')
proc=subprocess.Popen(['powershell.exe','-NoProfile','-File',str(ROOT/'Inspect-IWA.ps1'),'-Executable',str(args.app.resolve()),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenarios),'-FontSettings',str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding='utf8',cwd=ROOT)
def req(command,**kw):
    proc.stdin.write(json.dumps(dict(command=command,**kw))+'\n');proc.stdin.flush();r=json.loads(proc.stdout.readline());assert r.get('ok'),(command,kw,r);return r['result']
def act(name=None,kind='Button',id=None):
    q={'id':id} if id else dict(name=name,type=kind);req('wait',**q);req('activate',**q)
def wait(name=None,id=None,until='enabled'):
    req('wait',until=until,**({'id':id} if id else dict(name=name,type='Button')))
def shot(name):
    req('screenshot',path=str(run/(name+'.png')));v=req('state',text=True,bounds=True);(run/(name+'.json')).write_text(json.dumps(v,ensure_ascii=False),'utf8');return v
def menu(cardid,action,label):
    act(id=cardid);wait(action)
    if not args.functional_only:
        time.sleep(.15);shot(label)
    req('activate',name=action,type='Button')
def select_owner(slot):
    if args.narrow:act('仲間の所有カード')
    act(id=f'InventoryPocketMember{slot}')
def bag():
    if args.narrow:act('共有の荷物袋')
def detail_count(id):
    v=req('state',text=True,bounds=True);return next(c.get('itemStatus','') for c in v['controls'] if c['id']==id)
try:
    assert json.loads(proc.stdout.readline())['ready'];print('artifacts',run,flush=True)
    req('resize',width=650 if args.narrow else 1600,height=680 if args.narrow else 900)
    act('スタート');act('技能確認の宿','ListItem');act('入る');act('荷物袋');wait('宿へ戻る')
    select_owner(0);menu('inventory-member-0-skill-0','荷物袋に戻す','inn-remove')
    wait('宿へ戻る');bag();select_owner(1);bag();menu('inventory-bag-skill-0','魔術師に渡す','inn-give')
    wait('宿へ戻る');select_owner(1);wait(id='inventory-member-1-skill-0');shot('inn-new-owner')
    act('宿へ戻る');wait('貼紙を見る')
    saved=json.loads(inn.read_text('utf8'))['party']['members'];assert not saved[0].get('skills') and saved[1]['skills'][0]['name']==NAME and not saved[1]['skills'][0].get('learned')
    act('貼紙を見る')
    if args.narrow:act('詳細')
    act('依頼を受ける');wait('OK');act('OK');act('キャンプ');act('荷物袋');wait('キャンプへ戻る')
    select_owner(1);wait(id='inventory-member-1-skill-0');shot('camp-original')
    print('camp original:',detail_count('inventory-member-1-skill-0'),flush=True)
    menu('inventory-member-1-skill-0','荷物袋に戻す','camp-remove')
    wait('キャンプへ戻る');select_owner(0);bag();menu('inventory-bag-skill-0','剣士に渡す','camp-other-owner')
    wait('キャンプへ戻る');select_owner(0);wait(id='inventory-member-0-skill-0');assert detail_count('inventory-member-0-skill-0')=='使用不可';shot('camp-zero')
    menu('inventory-member-0-skill-0','荷物袋に戻す','camp-remove-again')
    wait('キャンプへ戻る');select_owner(1);bag();menu('inventory-bag-skill-0','魔術師に渡す','camp-restore')
    wait('キャンプへ戻る');select_owner(1);wait(id='inventory-member-1-skill-0');assert detail_count('inventory-member-1-skill-0')!='使用不可';shot('camp-restored')
    menu('inventory-member-1-skill-0','荷物袋に戻す','camp-before-close');wait('キャンプへ戻る');act('キャンプへ戻る');wait('パーティ情報')
    act('荷物袋');wait('キャンプへ戻る');select_owner(1);bag();menu('inventory-bag-skill-0','魔術師に渡す','camp-reopen')
    wait('キャンプへ戻る');select_owner(1);wait(id='inventory-member-1-skill-0');assert detail_count('inventory-member-1-skill-0')=='使用不可';shot('camp-no-refund')
    act('キャンプへ戻る');act('テーブル');act('宿へ戻る');wait('貼紙を見る')
    saved=json.loads(inn.read_text('utf8'))['party']['members'];assert not saved[0].get('skills') and saved[1]['skills'][0]['name']==NAME
    print('PASS learned skill inn transfer, camp moves, restore, finish and persistence',flush=True)
except Exception:
    try:shot('failure')
    except Exception:pass
    raise
finally:
    assert req('force-quit')['exited'];proc.stdin.close();proc.wait(timeout=15)

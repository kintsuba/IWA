"""Measure actual cold/restart catalog use, including the last cached result.

Uses a dedicated inn, scenario root, and cache. Timings include UIA round trips,
not merely the renderer. With --gate-ms the RE's validation is delayed so a
result must be usable before directory validation starts.
"""
import argparse
import json
import math
import os
from pathlib import Path
import statistics
import subprocess
import time
import uuid

parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('app',type=Path)
parser.add_argument('--count',type=int,default=1500)
parser.add_argument('--reps',type=int,default=2)
parser.add_argument('--reuse',type=Path)
parser.add_argument('--scenarios',type=Path,help='Use a previously generated isolated fixture, with a fresh cache.')
parser.add_argument('--gate-ms',type=int,default=0)
parser.add_argument('--dark',action='store_true')
parser.add_argument('--narrow',action='store_true')
parser.add_argument('--add-three',action='store_true')
parser.add_argument('--quick',action='store_true',help='Measure cached access only; leave before waiting for full verification.')
parser.add_argument('--stale-start',action='store_true',help='With a previously generated, warmed fixture, modify the selected poster before validation and verify departure is rejected.')
args=parser.parse_args()
if args.count<1 or args.reps<1: parser.error('--count and --reps must be positive')
if args.add_three and (not args.reuse or args.scenarios): parser.error('--add-three requires --reuse on a generated fixture')
if args.reuse and args.scenarios: parser.error('--reuse already selects the source')
if args.stale_start and (not args.reuse or not args.gate_ms or args.reps!=1 or args.scenarios): parser.error('--stale-start requires --reuse, --gate-ms and --reps 1 on a generated fixture')
root=Path(__file__).resolve().parents[1]
run=(args.reuse.resolve() if args.reuse else root/'out'/('cache-warm-'+uuid.uuid4().hex[:8]))
if args.reuse and (run.parent != (root/'out').resolve() or not run.name.startswith('cache-warm-')):
    parser.error('--reuse must identify a generated out/cache-warm-* fixture')
inns=run/'Inns'; source=args.scenarios.resolve() if args.scenarios else run/'Scenario'; db=run/'Cache'/'scenario-catalog-v1.sqlite3'; fonts=run/'fonts.json'
inns.mkdir(parents=True,exist_ok=True);source.mkdir(exist_ok=True)

def work_title(i):
    return f'探索 {i:04d}'

def add_work(i):
    name=work_title(i); d=source/name
    for sub in ('Area','SkillCard','CastCard'):(d/sub).mkdir(parents=True,exist_ok=True)
    (d/'Summary.xml').write_text(f'<Summary dataVersion="4"><Property><Name>{name}</Name><Author>検証作者</Author><Description>作品{i:04d}</Description><Level min="1" max="5"/><StartAreaId>1</StartAreaId></Property></Summary>',encoding='utf8')
    (d/'Area/01.xml').write_text(f'<Area><Property><Id>1</Id><Name>入口</Name></Property><Events><Event><Contents><Talk type="Message"><Text>秘密{i:04d}</Text></Talk></Contents></Event></Events></Area>',encoding='utf8')
    (d/'SkillCard/01.xml').write_text(f'<SkillCard><Property><Id>1</Id><Name>技能 {i:04d}</Name><Level>1</Level><Description>回復のための技能{i:04d}</Description><KeyCodes>回復</KeyCodes></Property></SkillCard>',encoding='utf8')
    (d/'CastCard/01.xml').write_text(f'<CastCard><Property><Id>1</Id><Name>人物 {i:04d}</Name><Description>人物の解説{i:04d}</Description><Level>3</Level><Coupons><Coupon>旅人</Coupon></Coupons></Property></CastCard>',encoding='utf8')

if not args.reuse:
    if not args.scenarios:
        for i in range(args.count):add_work(i)
    inn=dict(format='reiwa-cardwirth-inn',version=7,name='キャッシュ検証の宿',party=dict(money=0,backpack=[],members=[dict(name='検証者',coupons={},level=3)]),adventurers=[],gossips=[],last_adventurer_id=1)
else:
    inn=json.loads((inns/'test.json').read_text(encoding='utf8'))
    # A force-quit can leave an edit session that takes precedence over test.json.
    if (inns/'.test.json.iwa-edit-id').exists():
        inns=run/('Inns-'+uuid.uuid4().hex[:8])
        inns.mkdir()
if args.add_three:
    assert not args.quick, 'The addition test must wait for differential validation.'
    for i in range(args.count,args.count+3):add_work(i)
count=args.count+(3 if args.add_three else 0)
# Include newly added works and upgrade fixtures created before spoiler filtering.
inn['completion_stamps']=[work_title(i) for i in range(count)]
(inns/'test.json').write_text(json.dumps(inn,ensure_ascii=False),encoding='utf8')
(run/'settings.json').write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.dark,HasFolderSettings=True)),encoding='utf8')
fonts.write_text(json.dumps({r:{'scale':1.5} for r in ('heading','input','status','button','listDetail','listItem','tab','body')} if args.narrow else {}),encoding='utf8')
print('artifacts:',run,flush=True)

def session(index):
    env=dict(os.environ,CARDWIRTHRE_CATALOG_CACHE=str(db))
    if args.gate_ms:env['CARDWIRTHRE_CACHE_VALIDATE_DELAY_MS']=str(args.gate_ms)
    tag=f'{time.strftime("%H%M%S")}-{index}'
    with subprocess.Popen(['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),'-Executable',str(args.app.resolve()),'-InnDirectory',str(inns),'-ScenarioDirectory',str(source),'-FontSettings',str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding='utf8',cwd=root,env=env) as proc:
        ready=json.loads(proc.stdout.readline());assert ready['ready'],ready
        def req(command,**kw):
            proc.stdin.write(json.dumps(dict(command=command,**kw))+'\n');proc.stdin.flush()
            reply=json.loads(proc.stdout.readline());assert reply.get('ok'),(command,kw,reply);return reply['result']
        def act(name,kind='Button'):
            req('wait',name=name,type=kind);req('activate',name=name,type=kind)
        def state():return req('state',text=True,bounds=True)['controls']
        def until(pred,label,timeout=180):
            deadline=time.monotonic()+timeout
            while time.monotonic()<deadline:
                controls=state()
                found=pred(controls)
                if found:return found
                time.sleep(.1)
            raise AssertionError((label,controls))
        def shot(label):req('screenshot',path=str(run/(tag+'-'+label+'.png')))
        def enabled(name,kind='Edit'):
            return until(lambda cs:next((c for c in cs if c['name']==name and c['type']==kind and c['enabled']),None),name)
        def search(field,value,expected):
            enabled(field);req('set',name=field,type='Edit',value=value)
            return until(lambda cs:next((c for c in cs if c['type']=='ListItem' and expected in c['name']),None),expected)
        def count_ready(label):
            return until(lambda cs:any(c['type']=='Text' and c['name']==label for c in cs),label)
        def elapsed(start):return round((time.perf_counter()-start)*1000,1)
        data={}
        try:
            req('resize',width=650 if args.narrow else 1600,height=540 if args.narrow else 900)
            act('スタート');act('キャッシュ検証の宿','ListItem');act('入る')
            t=time.perf_counter();act('貼紙を見る')
            enabled('シナリオを検索');data['board_input_ms']=elapsed(t)
            row=search('シナリオを検索',f'探索 {args.count-1:04d}',f'探索 {args.count-1:04d}')
            data['board_last_ms']=elapsed(t);req('activate',name=row['name'],type='ListItem');shot('board-last')
            if args.stale_start:
                assert data['board_last_ms']<args.gate_ms, data
                name=f'探索 {args.count-1:04d}'; changed=f'改訂した作品 {args.count-1:04d}'
                summary=source/name/'Summary.xml'
                summary.write_text(summary.read_text(encoding='utf8').replace(f'<Name>{name}</Name>',f'<Name>{changed}</Name>'),encoding='utf8')
                act('依頼を受ける')
                notice=until(lambda cs:next((c for c in cs if c.get('id')=='Message' and c['type']=='Text' and ('変更' in c['name'] or '変わり' in c['name'] or '更新' in c['name'] or '再確認' in c['name'])),None),'stale departure error',25)
                shot('stale-rejected')
                enabled('シナリオを検索')
                search('シナリオを検索',changed,changed)
                shot('stale-refreshed')
                data['stale_rejected']=True
                print('stale start rejected:',notice['name'],flush=True)
                return data
            if not args.quick:
                req('set',name='シナリオを検索',type='Edit',value='');count_ready(f'{count}件')
                until(lambda cs:not any(c.get('id')=='ScenarioLoadProgress' for c in cs),'board validation')
                data['board_complete_ms']=elapsed(t)
            act('宿へ戻る');t=time.perf_counter();act('情報屋')
            enabled('カード名・解説を検索');data['informant_input_ms']=elapsed(t)
            row=search('カード名・解説を検索',f'技能 {args.count-1:04d}',f'技能 {args.count-1:04d}')
            data['card_last_ms']=elapsed(t);req('activate',name=row['name'],type='ListItem');shot('card-last')
            t2=time.perf_counter();act('人物','ListItem')
            row=search('人物名・解説を検索',f'人物 {args.count-1:04d}',f'人物 {args.count-1:04d}')
            data['person_last_ms']=elapsed(t2);data['person_from_open_ms']=elapsed(t);req('activate',name=row['name'],type='ListItem');shot('person-last')
            t2=time.perf_counter();act('シナリオ','ListItem')
            search('全体検索',f'秘密{args.count-1:04d}',f'探索 {args.count-1:04d}')
            data['scenario_last_ms']=elapsed(t2);data['scenario_from_open_ms']=elapsed(t);shot('scenario-last')
            if not args.quick:
                req('set',name='全体検索',type='Edit',value='');count_ready(f'{count}作品')
                act('カード','ListItem');req('set',name='カード名・解説を検索',type='Edit',value='');count_ready(f'{count}枚')
                act('人物','ListItem');req('set',name='人物名・解説を検索',type='Edit',value='');count_ready(f'{count}人')
                data['informant_complete_ms']=elapsed(t)
            if args.gate_ms and not args.add_three:
                assert data['board_last_ms']<args.gate_ms, data
                assert data['card_last_ms']<args.gate_ms, data
                assert data['person_from_open_ms']<args.gate_ms, data
                assert data['scenario_from_open_ms']<args.gate_ms, data
            if args.add_three:
                search('人物名・解説を検索',f'人物 {count-1:04d}',f'人物 {count-1:04d}')
                shot('added-person')
            return data
        except BaseException:
            try:shot('failure')
            except Exception:pass
            raise
        finally:
            assert req('force-quit')['exited']

results=[]
for i in range(args.reps):
    data=session(i);results.append(data);print(json.dumps(data,ensure_ascii=False),flush=True)
    if db.exists():print('database bytes',db.stat().st_size,flush=True)
if len(results)>1:
    warm=results[1:] if not args.reuse else results
    print('warm median',json.dumps({key:statistics.median(row[key] for row in warm) for key in warm[0]}),flush=True)
    print('warm p95',json.dumps({key:sorted(row[key] for row in warm)[math.ceil(.95*len(warm))-1] for key in warm[0]}),flush=True)
(run/('metrics-'+uuid.uuid4().hex[:8]+'.json')).write_text(json.dumps(results,indent=2),encoding='utf8')
print('PASS cache warm',flush=True)

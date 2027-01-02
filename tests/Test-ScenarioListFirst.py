"""Full unfiltered list readiness, separate from search latency.

The fixture uses 1,500 uniquely numbered works, skills and persons. UIA time
is reported separately from the opt-in app phase log. No search text is entered.
"""
import argparse, json, math, os, re, sqlite3, statistics, subprocess, time, uuid
from pathlib import Path

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('app',type=Path);p.add_argument('--source',type=Path)
p.add_argument('--seed-cache',type=Path);p.add_argument('--reuse',type=Path)
p.add_argument('--count',type=int,default=1500);p.add_argument('--reps',type=int,default=1)
p.add_argument('--gate-ms',type=int,default=0);p.add_argument('--initial',choices=('card','scenario'),default='card')
p.add_argument('--dark',action='store_true');p.add_argument('--large-text',action='store_true')
p.add_argument('--narrow',action='store_true')
p.add_argument('--perf-required',action='store_true',help='Require app-side full-ready diagnostics from the new IWA.')
p.add_argument('--same-process',action='store_true',help='Reopen the informant and board in the same app process.')
p.add_argument('--shop',action='store_true',help='Generate a single work with count skills and count people, each with long descriptions.')
args=p.parse_args();root=Path(__file__).resolve().parents[1];out=root/'out'
if args.count<1 or args.reps<1:p.error('count and reps must be positive')
run=args.reuse.resolve() if args.reuse else out/('list-first-'+uuid.uuid4().hex[:8])
if run.parent!=out.resolve() or not run.name.startswith('list-first-'):p.error('reuse must refer to an isolated out/list-first-* fixture')
run.mkdir(parents=True,exist_ok=True);inns=run/'Inns';inns.mkdir(exist_ok=True);cache=run/'Cache';cache.mkdir(exist_ok=True)
meta=run/'fixture.json';db=cache/'scenario-catalog-v1.sqlite3'
if args.reuse:
    if args.seed_cache or args.source:p.error('reuse already specifies the source and cache')
    fixture=json.loads(meta.read_text(encoding='utf8'));source=Path(fixture['source']);assert fixture['count']==args.count
    args.shop=fixture.get('shop',False)
else:
    if args.shop:
        if args.source or args.seed_cache:p.error('--shop generates its own fixture')
        source=run/'Scenario';work=source/'探索 0000'
        for kind in ('Area','SkillCard','CastCard'):(work/kind).mkdir(parents=True,exist_ok=True)
        (work/'Summary.xml').write_text('<Summary dataVersion="4"><Property><Name>探索 0000</Name><Author>検証用</Author><Level min="1" max="5"/><StartAreaId>1</StartAreaId></Property></Summary>',encoding='utf8')
        (work/'Area/01.xml').write_text('<Area><Property><Id>1</Id><Name>店</Name></Property><Events><Event><Contents><Talk type="Message"><Text>'+('店の説明。'*1000)+'</Text></Talk></Contents></Event></Events></Area>',encoding='utf8')
        body='素材の販売と旅の記録を示す説明。'*25
        for i in range(args.count):
            (work/'SkillCard'/f'{i+1}.xml').write_text(f'<SkillCard><Property><Id>{i+1}</Id><Name>技能 {i:04d}</Name><Level>1</Level><Description>{body}{i}</Description><KeyCodes>回復</KeyCodes></Property></SkillCard>',encoding='utf8')
            (work/'CastCard'/f'{i+1}.xml').write_text(f'<CastCard><Property><Id>{i+1}</Id><Name>人物 {i:04d}</Name><Level>3</Level><Description>{body}{i}</Description><Coupons><Coupon>旅人</Coupon></Coupons></Property></CastCard>',encoding='utf8')
    else:
        if not args.source:p.error('supply a numbered test fixture with --source')
        source=args.source.resolve();assert source.is_dir()
    meta.write_text(json.dumps(dict(source=str(source),count=args.count,shop=args.shop)),encoding='utf8')
    if args.seed_cache:
        seed=args.seed_cache.resolve();assert seed.is_file() and seed!=db,seed
        # SQLite backup includes any committed WAL data without copying a live
        # database file by itself. The seed is opened read-only.
        with sqlite3.connect(seed.as_uri()+'?mode=ro',uri=True) as origin, sqlite3.connect(db) as destination:
            origin.backup(destination)
    (inns/'test.json').write_text(json.dumps(dict(format='reiwa-cardwirth-inn',version=7,name='一覧の検証宿',party=dict(money=0,backpack=[],members=[dict(name='検証者',coupons={},level=3)]),adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1),ensure_ascii=False),encoding='utf8')
# This timing test measures the full unlocked definition list.
from xml.etree import ElementTree as ET
inn_file=inns/'test.json'; inn_data=json.loads(inn_file.read_text(encoding='utf8'))
inn_data['completion_stamps']=[ET.parse(p).findtext('Property/Name') for p in source.rglob('Summary.xml')]
inn_file.write_text(json.dumps(inn_data,ensure_ascii=False),encoding='utf8')
(run/'settings.json').write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.dark,HasFolderSettings=True)),encoding='utf8')
fonts=run/'fonts.json';fonts.write_text(json.dumps({r:{'scale':1.5} for r in ('heading','input','status','button','listDetail','listItem','tab','body')} if args.large_text else {}),encoding='utf8')
print('artifacts:',run,flush=True)

def trial(i):
    tag=f'{time.strftime("%H%M%S")}-{i}'
    log=run/(tag+'-phases.jsonl')
    env=dict(os.environ,IWA_LIST_FIRST_PERF_LOG_FILE=str(log))
    if args.gate_ms:env['CARDWIRTHRE_CACHE_VALIDATE_DELAY_MS']=str(args.gate_ms)
    with subprocess.Popen(['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),'-Executable',str(args.app.resolve()),'-InnDirectory',str(inns),'-ScenarioDirectory',str(source),'-FontSettings',str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding='utf8',cwd=root,env=env) as proc:
        ready=json.loads(proc.stdout.readline());assert ready['ready'],ready
        def req(command,**kw):
            proc.stdin.write(json.dumps(dict(command=command,**kw))+'\n');proc.stdin.flush();reply=json.loads(proc.stdout.readline());assert reply.get('ok'),(command,kw,reply);return reply['result']
        def act(name,kind='Button'):
            req('wait',name=name,type=kind);req('activate',name=name,type=kind)
        def state():return req('state',text=True,bounds=True)['controls']
        def until(fn,label,timeout=120):
            deadline=time.monotonic()+timeout
            while time.monotonic()<deadline:
                cs=state();v=fn(cs)
                if v:return v
                time.sleep(.08)
            raise AssertionError((label,[(c['type'],c['name']) for c in cs]))
        def shot(label):
            if i==0 or label=='failure':req('screenshot',path=str(run/(tag+'-'+label+'.png')))
        def elapsed(t):return round((time.perf_counter()-t)*1000,1)
        data={}
        def measure(t,target):
            unit,label,listname,prefix={'board':('件','貼紙','フォルダーとシナリオ','探索'),'scenario':('作品','シナリオ','シナリオ検索結果','探索'),'card':('枚','カード','収録カード一覧','技能'),'person':('人','人物','収録カード一覧','人物')}[target]
            total=1 if args.shop and target in ('board','scenario') else args.count
            status_pattern=re.compile(rf'^{total}{unit}(?:$|[\s　・])')
            def ordered(cs):
                result=[]
                for c in cs:
                    m=re.match(rf'^{prefix} (\d{{4}})(?:$|\s)',c['name']);b=c.get('bounds') or {}
                    if c['type']=='ListItem' and m and b.get('y') is not None and b.get('x') is not None:
                        result.append((b['y'],b['x'],int(m.group(1)),c))
                result.sort(key=lambda v:(round(v[0]/3),v[1]))
                return [(j,c) for _,_,j,c in result]
            def full(cs):return any(c['type']=='Text' and status_pattern.match(c['name']) for c in cs) and ordered(cs)
            visible=until(full,label+' full number');data[target+'_count_ms']=elapsed(t)
            # Focus a neutral control without entering text. A focused virtualized
            # item can otherwise be automatically scrolled back into view by WinUI.
            search_field={'board':'シナリオを検索','card':'カード名・解説を検索','person':'人物名・解説を検索','scenario':'全体検索'}[target]
            if not args.narrow: req('focus',name=search_field,type='Edit')
            # Direct scrollbar movement must reveal the sorted endpoints; never
            # find the last item by typing into search. Retry while initial order settles.
            for percent,expected in ([] if total==1 else ([(100,total-1)] if args.gate_ms else [(0,0),(50,None),(100,total-1)])):
                deadline=time.monotonic()+30
                while time.monotonic()<deadline:
                    try:req('scroll',name=listname,percent=percent)
                    except AssertionError:time.sleep(.15);continue
                    settle=time.monotonic()+2
                    while time.monotonic()<settle:
                        time.sleep(.15)
                        visible=ordered(state());numbers=[n for n,_ in visible]
                        good=numbers and numbers==sorted(numbers) and (expected in numbers if expected is not None else any(total*.35<=n<=total*.65 for n in numbers))
                        if good:break
                    if good:break
                else:raise AssertionError((target,percent,numbers if 'numbers' in locals() else []))
                shot(target+'-'+str(percent))
            data[target+'_last_visible_ms']=elapsed(t)
            row=next(c for n,c in visible if n==total-1)
            req('activate',name=row['name'],type='ListItem')
            if target=='scenario':
                until(lambda cs:any(c['type']=='Text' and c['name']==f'{prefix} {total-1:04d}' for c in cs),target+' last detail')
                shot(target+'-selected')
            else:
                until(lambda cs:any(c['type']=='Text' and c['name'].strip()==f'{prefix} {total-1:04d}' for c in cs),target+' last detail')
                shot(target+'-selected')
            data[target+'_last_select_ms']=elapsed(t)
            if target=='scenario':
                if any(c['type']=='Button' and c['name']=='一覧に戻る' for c in state()):act('一覧に戻る')
            return data[target+'_last_select_ms']
        try:
            req('resize',width=650 if args.narrow else 1600,height=540 if args.narrow else 900)
            act('スタート');act('一覧の検証宿','ListItem');act('入る')
            t=time.perf_counter();act('貼紙を見る');measure(t,'board')
            act('宿へ戻る');t=time.perf_counter();info_open=t;act('情報屋')
            if args.initial=='card':
                measure(t,'card')
                t=time.perf_counter();act('人物','ListItem');measure(t,'person')
                t=time.perf_counter();act('シナリオ','ListItem');measure(t,'scenario')
            else:
                # Include switching from the inn's default card tab in the first scenario timing.
                act('シナリオ','ListItem');measure(t,'scenario')
                t=time.perf_counter();act('カード','ListItem');measure(t,'card')
                t=time.perf_counter();act('人物','ListItem');measure(t,'person')
            data['all_tabs_from_open_ms']=elapsed(info_open)
            if args.same_process and args.initial=='card':
                old=dict(data)
                act('戻る'); t=time.perf_counter(); act('情報屋')
                measure(t,'scenario')
                act('戻る'); t=time.perf_counter(); act('貼紙を見る'); measure(t,'board')
                for k in tuple(data):
                    if k.startswith(('scenario_','board_')):old['same_process_'+k]=data[k]
                data=old
            try:
                import psutil
                data['iwa_peak_working_set_bytes']=psutil.Process(ready['pid']).memory_info().peak_wset
            except (ImportError,AttributeError,OSError):
                pass
            if log.exists():
                phases=[json.loads(line) for line in log.read_text(encoding='utf8').splitlines() if line.strip()]
                # A completed phase is app-side timing, not the time UIA needs
                # to scroll and inspect the end of the virtualized list.
                for item in ('poster','card','person','scenario'):
                    ready=next((v for v in phases if v.get('phase')=='input_ready' and v.get('target')==item and v.get('list_complete') is True and v.get('count')==(1 if args.shop and item in ('poster','scenario') else args.count)),None)
                    if ready is not None:data[item+'_app_ready_ms']=round(ready['elapsed_ms'],1)
                data['detail_query_starts']=sum(v.get('phase')=='query_start' for v in phases)
                assert data['detail_query_starts']==0,phases
            if args.perf_required:
                assert all(x+'_app_ready_ms' in data for x in ('poster','card','person','scenario')),data
            if args.gate_ms:
                assert data['board_last_select_ms']<args.gate_ms,data
                assert data['all_tabs_from_open_ms']<args.gate_ms,data
                assert all(data.get(x+'_app_ready_ms',args.gate_ms)<args.gate_ms for x in ('poster','card','person','scenario')),data
            return data
        except BaseException:
            try:shot('failure')
            except Exception:pass
            raise
        finally:
            assert req('force-quit')['exited']

results=[]
metrics=run/('metrics-'+uuid.uuid4().hex[:8]+'.json')
for i in range(args.reps):
    v=trial(i);results.append(v);metrics.write_text(json.dumps(results,indent=2),encoding='utf8');print(json.dumps(v,ensure_ascii=False),flush=True)
    if db.exists():print('database bytes',db.stat().st_size,flush=True)
if len(results)>1:
    common=set.intersection(*(set(x) for x in results))
    print('median',json.dumps({k:round(statistics.median(x[k] for x in results),1) for k in results[0] if k in common},ensure_ascii=False),flush=True)
    print('p95',json.dumps({k:sorted(x[k] for x in results)[math.ceil(.95*len(results))-1] for k in results[0] if k in common},ensure_ascii=False),flush=True)
print('PASS full listing',flush=True)

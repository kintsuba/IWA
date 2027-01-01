import argparse,json,os,subprocess,sys,time,uuid
from pathlib import Path
from zipfile import ZipFile
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT.parent/'CardWirthRE'/'tests'))
from field_card_consumption import classic_fixture,fixture,ignition,TALK
p=argparse.ArgumentParser();p.add_argument('app',type=Path);p.add_argument('--baseline',action='store_true');p.add_argument('--narrow',action='store_true');p.add_argument('--dark',action='store_true');p.add_argument('--wsn',action='store_true');p.add_argument('--match',action='store_true');p.add_argument('--spend',action='store_true');p.add_argument('--kind',choices=['Item','Skill'],default='Item');p.add_argument('--settings',action='store_true');p.add_argument('--pad',action='store_true');p.add_argument('--default',action='store_true');p.add_argument('--functional-only',action='store_true');p.add_argument('--target',choices=['Enemy','Party','User','None','Both'],default='Enemy');p.add_argument('--allrange',action='store_true');p.add_argument('--disabled',action='store_true');args=p.parse_args()
run=ROOT/'out'/('field-use-'+uuid.uuid4().hex[:8]);inns=run/'Inns';inns.mkdir(parents=True);scenarios=run/'Scenario';scenarios.mkdir()
if args.wsn:
 fixture(scenarios/'probe.wsn',menu_event=ignition(TALK) if args.match else '',kind=args.kind,target=args.target,allrange=args.allrange)
 if args.disabled:
  path=scenarios/'probe.wsn'
  with ZipFile(path) as z:files={n:z.read(n) for n in z.namelist()}
  grant=f'<Get type="{args.kind}" id="1" targets="Party"/>'.encode()
  files['Area/01.xml']=files['Area/01.xml'].replace(grant,grant+b'<Effect targetm="Party" effecttype="None" resisttype="Unfail"><Motions><Motion type="Sleep" element="All" duration="20"/></Motions></Effect>')
  with ZipFile(path,'w') as z:
   for n,data in files.items():z.writestr(n,data)
else:classic_fixture(scenarios/'Classic',match=args.match)
inn=inns/'test.json';inn.write_text(json.dumps(dict(format='reiwa-cardwirth-inn',version=8,name='Field test',party=dict(money=100,members=[dict(name='冒険者',level=3,coupons={})],backpack=[]),shared_money=0,storage=[]),ensure_ascii=False),'utf8')
settings=run/'settings.json';prefs=dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=args.dark)
if not args.default:prefs['SpendNoEffectCard']=args.spend
settings.write_text(json.dumps(prefs),'utf8')
padfile=run/'pad.txt';padfile.touch()
fonts=run/'fonts.json';fonts.write_text(json.dumps({r:{'scale':1.5} for r in ('dialog','heading','button','body','status','input','listItem','listDetail','tab')} if args.narrow else {}),'utf8')
proc=subprocess.Popen(['powershell.exe','-NoProfile','-File',str(ROOT/'Inspect-IWA.ps1'),'-Executable',str(args.app.resolve()),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenarios),'-FontSettings',str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding='utf8',cwd=ROOT,env=dict(os.environ,IWA_PAD_TEST_INPUT=str(padfile)))
def req(command,**kw):
 proc.stdin.write(json.dumps(dict(command=command,**kw))+'\n');proc.stdin.flush();r=json.loads(proc.stdout.readline());assert r.get('ok'),(command,kw,r);return r['result']
def act(name=None,kind='Button',id=None):
 q={'id':id} if id else dict(name=name,type=kind);req('wait',**q);req('activate',**q)
def wait(name=None,id=None,until='enabled'):
 req('wait',until=until,**({'id':id} if id else dict(name=name,type='Button')))
def shot(name):
 time.sleep(.4)
 req('screenshot',path=str(run/(name+'.png')));v=req('state',text=True,bounds=True);(run/(name+'.json')).write_text(json.dumps(v,ensure_ascii=False),'utf8');return v
def pad(action):
 for attempt in range(30):
  try:
   with padfile.open('a',encoding='utf8') as stream:stream.write(action+'\n')
   break
  except PermissionError:
   if attempt==29:raise
   time.sleep(.05)
 time.sleep(.35)
def card():
 id=f'inventory-member-0-{args.kind.lower()}-0'
 act(id='AdventurePartyMember0');wait(id=id)
 v=req('state',text=True);status=next(c.get('itemStatus','') for c in v['controls'] if c.get('id')==id)
 return id,status
def select_use(id, capture=None):
 act(id=id);wait('使う')
 if capture and not args.functional_only:shot(capture)
 req('activate',name='使う',type='Button')
 if args.target in ('Enemy','Both'):wait(id='FieldMenuTarget0')
 elif args.target=='Party' and not args.allrange:wait('取消')
try:
 assert json.loads(proc.stdout.readline())['ready'];print('artifacts',run,flush=True)
 req('resize',width=650 if args.narrow else 1600,height=680 if args.narrow else 900)
 act('スタート');act('Field test','ListItem');act('入る')
 if args.settings:
  initial=prefs.get('SpendNoEffectCard',True)
  act('設定');wait(id='SpendNoEffectCard');shot('setting-before')
  act(id='SpendNoEffectCard');shot('setting-toggled');act('キャンセル');time.sleep(.75);assert json.loads(settings.read_text('utf8')).get('SpendNoEffectCard',True)==initial
  act('設定');act(id='SpendNoEffectCard');act('保存');time.sleep(.75);assert json.loads(settings.read_text('utf8')).get('SpendNoEffectCard',True)!=initial
 act('貼紙を見る')
 if args.narrow:act('詳細')
 act('依頼を受ける');wait('Visible' if args.wsn else 'Door');wait(id='AdventureCamp');shot('table')
 if args.disabled:
  id,before=card();act(id=id);wait('使う',until='disabled');shot('disabled')
 elif not args.baseline:
  id,before=card();shot('owned');select_use(id,'detail')
  direct=args.target in ('User','None') or (args.target=='Party' and args.allrange)
  if not direct:
   shot('target')
   if args.pad:pad('Back')
   else:act('取消')
   wait('Visible' if args.wsn else 'Door');id,cancelled=card();assert cancelled==before,(before,cancelled)
   select_use(id)
   if args.pad:pad('Accept')
   elif args.target=='Party' or args.target=='Both':act(id='AdventurePartyMember0')
   else:act(id='FieldMenuTarget0')
  if args.match:wait('OK');shot('matched');act('OK')
  wait('Visible' if args.wsn else 'Door');shot('after')
  id,remaining=card();shot('remaining')
  spend=prefs.get('SpendNoEffectCard',True) ^ args.settings
  charged=spend or args.match or args.target!='Enemy'
  assert (remaining!=before)==charged,(before,remaining,charged)
  if args.kind=='Item':assert '3' in before and ('2' if charged else '3') in remaining,(before,remaining)
  print('remaining',repr(before),'->',repr(remaining),flush=True)
 print('PASS',flush=True)
except Exception:
 try:shot('failure')
 except Exception:pass
 raise
finally:
 assert req('force-quit')['exited'];proc.stdin.close();proc.wait(timeout=15)

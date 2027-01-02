"""Capture the same result sets across wide, narrow, low and tall viewports."""
import json,os,sys,time,subprocess
from pathlib import Path
root=Path(__file__).resolve().parents[1]; app=Path(sys.argv[1]).resolve(); output=Path(sys.argv[2]).resolve();output.mkdir(parents=True,exist_ok=True)
inns=output/'Inns'; scenarios=output/'Scenario';inns.mkdir(exist_ok=True);scenarios.mkdir(exist_ok=True)
if (inns/'.test.json.iwa-edit-id').exists():
 from tempfile import mkdtemp
 inns=Path(mkdtemp(prefix='Inns-',dir=output))
dark='--dark' in sys.argv; large='--large-text' in sys.argv
only=set(sys.argv[sys.argv.index('--only')+1].split(',')) if '--only' in sys.argv else None
check_form_widths='--form-widths' in sys.argv
(output/'settings.json').write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=dark)),encoding='utf8')
fonts=output/'fonts.json';fonts.write_text(json.dumps({r:{'scale':1.5} for r in ('heading','input','status','button','listDetail','listItem','tab','body','fieldLabel')} if large else {}),encoding='utf8')
titles=[f'依頼{i:02d}' for i in range(32)]
(inns/'test.json').write_text(json.dumps(dict(format='reiwa-cardwirth-inn',version=8,name='配置検証の宿',party=dict(money=123,backpack=[],members=[dict(name='冒険者',level=3,coupons={})]),shared_money=4321,adventurers=[],gossips=[],completion_stamps=titles,last_adventurer_id=1)),encoding='utf8')
for i,title in enumerate(titles):
 d=scenarios/title;(d/'Area').mkdir(parents=True,exist_ok=True);(d/'SkillCard').mkdir(exist_ok=True);(d/'CastCard').mkdir(exist_ok=True)
 (d/'Summary.xml').write_text(f'<Summary dataVersion="4"><Property><Name>{title}</Name><Author>検証作者</Author><Description>検証作品。冒険者たちの物語。</Description><Level min="1" max="4"/><StartAreaId>1</StartAreaId></Property></Summary>',encoding='utf8')
 (d/'Area/01.xml').write_text('<Area><Property><Id>1</Id><Name>街道</Name></Property></Area>',encoding='utf8')
 (d/'SkillCard/01.xml').write_text(f'<SkillCard><Property><Id>1</Id><Name>技能{i:02d}</Name><Level>1</Level><Description>回復の術</Description><KeyCodes>回復</KeyCodes></Property></SkillCard>',encoding='utf8')
 (d/'CastCard/01.xml').write_text(f'<CastCard><Property><Id>1</Id><Name>人物{i:02d}</Name><Description>冒険者</Description><Level>3</Level></Property></CastCard>',encoding='utf8')
 (d/'readme.txt').write_text('添付文書。\n'*30,encoding='utf8')
env=dict(os.environ,CARDWIRTHRE_CATALOG_CACHE=str(output/'catalog.sqlite3'))
with subprocess.Popen(['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),'-Executable',str(app),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenarios),'-FontSettings',str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding='utf8',cwd=root,env=env) as p:
 assert json.loads(p.stdout.readline())['ready']
 def req(command,**kw):
  p.stdin.write(json.dumps(dict(command=command,**kw))+'\n');p.stdin.flush();r=json.loads(p.stdout.readline());assert r.get('ok'),(command,kw,r);return r['result']
 def act(name,kind='Button'):
  req('wait',name=name,type=kind);req('activate',name=name,type=kind);time.sleep(.3)
 def shot(name):
  time.sleep(.3);capture=req('screenshot',path=str(output/(name+'.png')));state=req('state',text=True,bounds=True);state['capture']=capture;(output/(name+'.json')).write_text(json.dumps(state,ensure_ascii=False),encoding='utf8');print(name,flush=True);return state
 def matrix(name):
  if only is not None and name not in only:return
  initial=None; wide_form=None
  sizes=[(1600,900),(650,540),(480,320),(960,540),(1280,720),(720,1200),(1920,1080),(2560,1080),(2560,1032),(3840,2160),(1600,900)]
  for i,(w,h) in enumerate(sizes):
   req('resize',width=w,height=h);state=shot(f'{name}-{w}x{h}'+('-restored' if i==len(sizes)-1 else ''))
   if check_form_widths and name=='cards' and w>=1920 and h>=1000:
    fields=['カード名・解説を検索','カードの種類','使用者','技能レベルの下限','技能レベルの上限','効果（検索）','キーコード（完全一致）']
    bounds={c['name']:c['bounds'] for c in state['controls'] if c['name'] in fields and c['type'] in ('Edit','ComboBox')}
    assert set(bounds)==set(fields),bounds
    widths=[bounds[n]['width'] for n in fields]
    if wide_form is None:wide_form=widths
    else:assert all(abs(a-b)<=2 for a,b in zip(wide_form,widths)),(wide_form,widths)
    assert max(bounds[n]['y'] for n in fields[1:])-min(bounds[n]['y'] for n in fields[1:])<=8,bounds
    assert widths[0]<w*.6 and max(widths[3:5])<widths[0]*.5,bounds
    print('bounded form widths',widths,flush=True)
   if name in ('cards','people'):
    selected=[c['name'] for c in state['controls'] if c['type']=='Button' and '貼紙を開く' in c['name']]
    if i==0: initial=selected
    elif initial and selected: assert selected==initial,(name,initial,selected)
 def wait(name,kind='Text'):req('wait',name=name,type=kind)
 try:
  req('resize',width=1600,height=900);act('スタート');act('配置検証の宿','ListItem');act('入る')
  act('貼紙を見る');wait('依頼00','ListItem');act('依頼00','ListItem');wait('依頼を受ける','Button');matrix('board');act('宿へ戻る')
  act('情報屋');wait('32枚');matrix('cards')
  act('シナリオ','ListItem');wait('32作品');matrix('works')
  act('人物','ListItem');wait('32人');matrix('people');act('戻る')
  act('荷物袋');wait('宿へ戻る','Button');matrix('inventory');act('宿へ戻る')
  print('PASS responsive indexes',flush=True)
 except Exception:
  try:shot('failure')
  except Exception:pass
  raise
 finally:
  assert req('force-quit')['exited'] is True

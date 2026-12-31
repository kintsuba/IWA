"""Compare fixed fixture screenshots of the inn, roster, registration and records.

Run separately for each version/theme. Uses the isolated Inspect-IWA test entry.
"""
import json,sys,time,subprocess
from pathlib import Path
root=Path(__file__).resolve().parents[1]
app=Path(sys.argv[1]).resolve(); output=Path(sys.argv[2]).resolve();output.mkdir(parents=True,exist_ok=True)
dark='--dark' in sys.argv; large='--large-text' in sys.argv
only=set(sys.argv[sys.argv.index('--only')+1].split(',')) if '--only' in sys.argv else None
inns=output/'Inns'; scenarios=output/'Scenario';inns.mkdir(exist_ok=True);scenarios.mkdir(exist_ok=True)
settings=output/'settings.json';fonts=output/'fonts.json'
settings.write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=dark)),encoding='utf8')
fonts.write_text(json.dumps({r:{'scale':1.5} for r in ('heading','input','status','button','listDetail','listItem','tab','body','fieldLabel')} if large else {}),encoding='utf8')
(inns/'test.json').write_text(json.dumps(dict(format='reiwa-cardwirth-inn',version=8,name='統一デザインの宿',party=dict(money=123,backpack=[],members=[dict(name='冒険者'+str(i),level=3,coupons={}) for i in range(1,3)]),shared_money=4321,adventurers=[dict(name='待機者',level=2,coupons={},registration=dict(id=1,profile=dict(sex='女性',age='老人',aptitude='豪傑型',traits=['誠実'],portrait=None)))],gossips=[],completion_stamps=[],last_adventurer_id=2,album=[dict(name="退役者",level=7,coupons={"旅の証":0}),dict(name="記録者",level=3,coupons={})] if "--album-only" in sys.argv else [])),encoding='utf8')
with subprocess.Popen(['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),'-Executable',str(app),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenarios),'-FontSettings',str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding='utf8',cwd=root) as p:
 assert json.loads(p.stdout.readline())['ready']
 def req(command,**kw):
  p.stdin.write(json.dumps(dict(command=command,**kw))+'\n');p.stdin.flush();r=json.loads(p.stdout.readline());assert r.get('ok'),(command,kw,r);return r['result']
 def act(name,kind='Button'):
  req('wait',name=name,type=kind);req('activate',name=name,type=kind);time.sleep(.3)
 def shot(name):
  time.sleep(.3);capture=req('screenshot',path=str(output/(name+'.png')));state=req('state',text=True,bounds=True);state['capture']=capture;(output/(name+'.json')).write_text(json.dumps(state,ensure_ascii=False),encoding='utf8');print(name,flush=True);return state
 def both(name):
  if only is not None and name not in only:return
  shot(name+'-wide')
  sizes=[(650,540,'narrow')]
  if '--responsive' in sys.argv:sizes += [(480,320,'minimum'),(960,540,'short'),(1280,720,'standard'),(720,1200,'portrait'),(1920,1080,'fullhd'),(2560,1080,'ultrawide'),(3840,2160,'4k')]
  for w,h,label in sizes:
   req('resize',width=w,height=h);shot(name+'-'+label)
  req('resize',width=1600,height=900);time.sleep(.2)
 try:
  if '--album-only' in sys.argv:
   req('resize',width=1600,height=900);act('スタート');act('統一デザインの宿','ListItem');act('入る');act('アルバム');req('wait',name='退役者　Lv. 7',type='ListItem');act('退役者　Lv. 7','ListItem')
   if '--album-layout-check' in sys.argv:
    # Exercise the transition near the split breakpoint and then return to stacked/wide.
    for width,height,split in ((1600,900,True),(650,540,False),(850 if large else 700,700,True),(650,540,False),(1600,900,True)):
     req('resize',width=width,height=height);state=shot(f'album-layout-{width}-{height}-{time.monotonic_ns()}')
     row=next(c['bounds'] for c in state['controls'] if c['name']=='退役者　Lv. 7' and c['type']=='ListItem')
     detail=next(c['bounds'] for c in state['controls'] if c['name']=='称号' and c['type']=='Text')
     window=state['window']
     if split:
      assert row['width'] >= (288 if large else 220)-2,(row,detail,window)
      assert detail['width'] >= (432 if large else 320)-2,(row,detail,window)
      assert abs(detail['x']-row['x']-row['width']-16)<=2,(row,detail)
     else:
      assert abs(row['x']-detail['x'])<=2 and detail['y']>=row['y']+row['height'],(row,detail)
      # A stacked list must fill the same usable width on both sides.
      assert abs((row['x']-window['x'])-(window['x']+window['width']-row['x']-row['width']))<=3,(row,window)
   else:both('album-record')
   print('PASS populated album',flush=True);sys.exit(0)
  req('resize',width=1600,height=900);both('title');act('スタート');req('wait',name='統一デザインの宿',type='ListItem');both('picker');act('統一デザインの宿','ListItem');act('入る');both('inn')
  act('パーティ編成');req('wait',name='待機者',type='ListItem');act('待機者','ListItem');both('formation');act('新規登録');req('wait',name='名前',type='Edit');both('registration');act('中止');req('wait',name='新規登録',type='Button');act('戻る')
  act('アルバム');both('album');act('宿へ戻る')
  act('セーブ');req('wait',name='セーブする',type='Button');both('snapshot');act('宿へ戻る')
  act('設定');req('wait',name='保存',type='Button');both('settings')
  act('画面','ListItem');both('settings-display')
  if '--sound' in sys.argv:
   act('サウンド','ListItem');both('settings-sound')
   groups=[c for c in req('state',text=True,bounds=True)['controls'] if c['name']=='MIDIの詳細設定']
   for group in groups:
    try:
     req('activate',name=group['name'],type=group['type']);time.sleep(.3)
     if any(c['name']=='MIDIの再生方法' and c['type']=='ComboBox' for c in req('state',text=True)['controls']):break
    except AssertionError:pass
   req('wait',name='MIDIの再生方法',type='ComboBox');both('settings-midi')
   act('MIDIの再生方法','ComboBox');act('Windows MIDI Services（外部出力）','ListItem');shot('settings-midi-output-wide')
   req('resize',width=650,height=540);shot('settings-midi-output-narrow');req('resize',width=1600,height=900)
  act('一般','ListItem');act('キャンセル')
  print('PASS visual pages',flush=True)
 except Exception:
  try:shot('failure')
  except Exception:pass
  raise
 finally:
  assert req('force-quit')['exited'] is True

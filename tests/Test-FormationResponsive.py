"""Capture representative roster sizes and narrow list/detail navigation."""
import io, json, os, subprocess, sys, time
from PIL import Image, ImageDraw
from pathlib import Path
root=Path(__file__).resolve().parents[1];app=Path(sys.argv[1]).resolve();out=Path(sys.argv[2]).resolve();out.mkdir(parents=True,exist_ok=True)
large='--large-text' in sys.argv;dark='--dark' in sys.argv;baseline='--baseline' in sys.argv
focused='--focused' in sys.argv
fixtures=[(3,12),(6,60)] if focused else [(0,0),(1,1),(3,12),(6,60)]
sizes=[(1600,900),(650,540)] if focused else [(1600,900),(1600,700),(650,540),(480,820),(480,320),(2560,1080),(3840,2160)]
inns=out/'Inns';scenario=out/'Scenario';inns.mkdir(exist_ok=True);scenario.mkdir(exist_ok=True)
(out/'settings.json').write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=dark,NumericDisplay=1 if "--numeric" in sys.argv else 0)),encoding='utf8')
fonts=out/'fonts.json';fonts.write_text(json.dumps({r:{'scale':1.5} for r in ('heading','input','status','button','listDetail','listItem','tab','body','fieldLabel','profileName','profileDetail','rosterName')} if large else {}),encoding='utf8')
portrait=Image.new('RGB',(96,112),'#d6ccb9');draw=ImageDraw.Draw(portrait);draw.ellipse((26,13,68,57),fill='#9b805e');draw.rounded_rectangle((14,58,82,106),radius=14,fill='#405d67');bio=io.BytesIO();portrait.save(bio,format='PNG');picture=list(bio.getvalue())
traits=['秀麗','高貴の出','都会育ち','裕福','厚き信仰','誠実','冷静沈着','貪欲','献身的','秩序派','進取派','神経質','好奇心旺盛','過激','楽観的','勤勉','陽気','派手','高慢','上品','武骨','硬派','お人好し','名誉こそ命']
for members,waiting in fixtures:
 name=f'編成検証 {members}-{waiting}'
 roster=[]
 for i in range(waiting):
  title='同名の冒険者' if i<2 else '長い名前を持つ旅の冒険者'+str(i) if i==2 else f'待機者{i:02}'
  roster.append(dict(name=title,level=3 if i<2 else i%8+1,coupons={'旅の証':0,'冒険の経歴':0},source_profile=dict(description='長い解説です。'*30 if i==0 else '旅の冒険者。',portraits=[picture] if i==0 else []),registration=dict(id=i+1,profile=dict(sex='男性',age='若者',aptitude='勇将型',traits=traits if i==0 else ['誠実'],portrait=None))))
 (inns/f'{members}-{waiting}.json').write_text(json.dumps(dict(format='reiwa-cardwirth-inn',version=8,name=name,party=dict(money=123,backpack=[],members=[dict(name=f'仲間{i+1}',level=3,coupons={}) for i in range(members)] if members else None),shared_money=4321,adventurers=roster,gossips=[],completion_stamps=[],last_adventurer_id=waiting)),encoding='utf8')
pad_file=out/'pad.txt';pad_file.write_text('',encoding='utf8')
with subprocess.Popen(['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),'-Executable',str(app),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenario),'-FontSettings',str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding='utf8',cwd=root,env=dict(os.environ,IWA_PAD_TEST_INPUT=str(pad_file))) as p:
 assert json.loads(p.stdout.readline())['ready']
 def req(command,**kw):
  p.stdin.write(json.dumps(dict(command=command,**kw))+'\n');p.stdin.flush();r=json.loads(p.stdout.readline());assert r.get('ok'),(command,kw,r);return r['result']
 def act(**kw):req('wait',**kw);req('activate',**kw);time.sleep(.25)
 def shot(label):
  time.sleep(.25);capture=req('screenshot',path=str(out/(label+'.png')));state=req('state',text=True,bounds=True);state['capture']=capture;(out/(label+'.json')).write_text(json.dumps(state,ensure_ascii=False),encoding='utf8');print(label,flush=True);return state
 def state():return req('state',text=True,bounds=True)
 def pad(action):
  with pad_file.open('a',encoding='utf8') as f:f.write(action+'\n')
  time.sleep(.55)
 try:
  req('resize',width=1600,height=900);act(name='スタート',type='Button')
  for members,waiting in fixtures:
   tag=f'{members}-{waiting}';act(name=f'編成検証 {tag}',type='ListItem');act(name='入る',type='Button');act(name='パーティ編成',type='Button')
   for w,h in sizes:
    req('resize',width=w,height=h);shot(f'{tag}-{w}x{h}')
   req('resize',width=1600,height=900);time.sleep(.25)
   if waiting and not baseline:
    req('resize',width=650,height=540);time.sleep(.25)
    # At short height + large text the outer waiting pane must scroll before the row is visible.
    for _ in range(5):
     if any(c['id']=='roster-adventurer-1' for c in state()['controls']):break
     pad('ScrollDown')
    req('focus',id='roster-adventurer-1');time.sleep(.25)
    assert not any(c['id']=='FormationDetailBack' for c in state()['controls']),state()
    if waiting>1:
     pad('Down');req('wait',id='roster-adventurer-2',until='focused');assert not any(c['id']=='FormationDetailBack' for c in state()['controls'])
    pad('Inspect');req('wait',id='FormationDetailBack');shot(f'{tag}-detail-narrow')
    pad('Back');req('wait',id='roster-adventurer-2' if waiting>1 else 'roster-adventurer-1',until='focused');shot(f'{tag}-returned')
    req('resize',width=1600,height=900);time.sleep(.25)
   act(name='戻る',type='Button');act(name='宿を出る',type='Button')
  print('PASS formation responsive',flush=True)
 except Exception:
  try:shot('failure')
  except Exception:pass
  raise
 finally:assert req('force-quit')['exited'] is True

from pathlib import Path
import os, subprocess, json, shutil, time, uuid, argparse
import xml.etree.ElementTree as ET
root=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser()
p.add_argument('--executable',type=Path,required=True)
p.add_argument('--engine',type=Path,required=True)
p.add_argument('--skin-root',type=Path,required=True)
args=p.parse_args()
run=root/'out'/('skin-aging-ui-'+uuid.uuid4().hex[:10]);run.mkdir(parents=True)
inns=run/'Inns';inns.mkdir()
skin=run/'Skin'/'BloodWirth';skin.mkdir(parents=True)
shutil.copyfile(args.skin_root/'BloodWirth'/'Skin.xml',skin/'Skin.xml')
definition=ET.parse(skin/'Skin.xml')
ages=[e.findtext('Name') for e in definition.findall('./Periods/Period')]
inn=inns/'Aging.json'
inn.write_text(json.dumps(dict(format='reiwa-cardwirth-inn',version=13,name='年代検証宿',skin=dict(id='BloodWirth',type='MedievalFantasy'),party=dict(money=0,backpack=[]),last_adventurer_id=1,adventurers=[dict(name='Ada',level=2,coupons={'＿'+ages[-2]:0,'＠ＥＰ':30},registration=dict(id=1),aptitudes=dict(physical=[6]*6,mental=[0]*5))])),encoding='utf8')
(run/'settings.json').write_text(json.dumps({'PlayMusic':False,'PlayEffects':False}),encoding='utf8')
env=os.environ.copy();env['CARDWIRTHRE_ENGINE']=str(args.engine.resolve())
p=subprocess.Popen(['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),'-Executable',str(args.executable.resolve()),'-InnDirectory',str(inns)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding='utf8',env=env)
def ask(command,**fields):
    p.stdin.write(json.dumps(dict(command=command,**fields),ensure_ascii=False)+'\n');p.stdin.flush()
    line=p.stdout.readline()
    if not line: raise RuntimeError('inspector closed')
    reply=json.loads(line)
    if not reply.get('ok',False):raise RuntimeError(reply)
    return reply.get('result')
def click(name):
    end=time.monotonic()+15
    while time.monotonic()<end:
        controls=ask('state',text=True)['controls']
        hits=[c for c in controls if c['name']==name and c['enabled'] and c['type']=='Button']
        if hits:
            ask('activate',name=name,type='Button');return
        time.sleep(.2)
    raise RuntimeError((name,[(c['name'],c['type']) for c in controls if c['enabled']]))
def read(): return json.loads(inn.read_bytes())
def wait(test):
    end=time.monotonic()+10
    while time.monotonic()<end:
        if test(read()):return
        time.sleep(.2)
    raise RuntimeError(read())
try:
    print(json.loads(p.stdout.readline()),flush=True)
    click('スタート');click('入る');click('パーティ編成')
    click('年代変更…')
    ask('screenshot',path=str(run/'grow-confirm.png'))
    click('変更する')
    wait(lambda j:'＿'+ages[-1] in j['adventurers'][0]['coupons'])
    click('永眠…')
    ask('screenshot',path=str(run/'retire-confirm.png'))
    click('キャンセル')
    assert read()['adventurers'][0]['name']=='Ada'
    click('永眠…');click('永眠する')
    wait(lambda j:not j.get('adventurers') and j['album'][0]['name']=='Ada')
    print('IWA BloodWirth age and confirmed retirement passed',run,flush=True)
finally:
    try:
        result=ask('force-quit');print('force-quit',result,flush=True);assert result['exited']
    finally:
        p.stdin.close();p.wait(timeout=15)

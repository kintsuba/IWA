"""Inspect and install a local ZIP via the IWA import dialog path entry."""
import json,os,sys,time,subprocess,uuid
from pathlib import Path
from zipfile import ZipFile
root=Path(__file__).resolve().parents[1]
app=Path(sys.argv[1]).resolve();engine=Path(sys.argv[2]).resolve();source=Path(sys.argv[3]).resolve()
run=root/'out'/('skin-import-ui-'+uuid.uuid4().hex[:10]);inns=run/'Inns';inns.mkdir(parents=True)
archive=run/'JUDGMENT.zip'
with ZipFile(archive,'w') as z:z.write(source/'Skin.xml','JUDGMENT/Skin.xml')
(run/'settings.json').write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,OpenLastInn=False)),encoding='utf8')
env=os.environ.copy();env['CARDWIRTHRE_ENGINE']=str(engine)
p=subprocess.Popen(['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),'-Executable',str(app),'-InnDirectory',str(inns)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding='utf8',env=env)
def ask(command,**fields):
    p.stdin.write(json.dumps(dict(command=command,**fields),ensure_ascii=False)+'\n');p.stdin.flush()
    reply=json.loads(p.stdout.readline());assert reply.get('ok'),reply
    return reply.get('result')
def click(name,kind='Button'):
    ask('wait',name=name,type=kind);ask('activate',name=name,type=kind)
def assert_experimental():
    deadline=time.monotonic()+8
    while time.monotonic()<deadline:
        view=ask("state",text=True)
        if "試験的機能" in json.dumps(view,ensure_ascii=False): return
        time.sleep(.2)
    raise AssertionError(("experimental notice missing",view))

try:
    ready=json.loads(p.stdout.readline());print(ready,flush=True)
    click('スタート');click('宿を新規作成');assert_experimental();click('スキンを取り込む…');assert_experimental()
    ask('wait',name='取り込み元のパス',type='Edit');ask('set',name='取り込み元のパス',type='Edit',value=str(archive));ask('screenshot',path=str(run/'choose-import.png'));click('確認')
    ask('wait',name='取り込む',type='Button');assert_experimental();ask('screenshot',path=str(run/'preview.png'));click('取り込む')
    installed=run/'Skin'/'JUDGMENT'/'Skin.xml'
    deadline=time.monotonic()+12
    while not installed.exists() and time.monotonic()<deadline:time.sleep(.2)
    assert installed.read_bytes()==(source/'Skin.xml').read_bytes()
    ask('wait',name='スキン',type='ComboBox');ask('screenshot',path=str(run/'installed.png'))
    print('ZIP path, preview, install and selection succeeded',run,flush=True)
finally:
    try:
        reply=ask('force-quit');print('force-quit',reply,flush=True);assert reply['exited']
    finally:p.stdin.close();p.wait(timeout=15)

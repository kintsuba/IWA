"""Inspect and install a local ZIP via the IWA import dialog path entry."""
import json,os,sys,time,subprocess,uuid
from pathlib import Path
from zipfile import ZipFile
root=Path(__file__).resolve().parents[1]
app=Path(sys.argv[1]).resolve();engine=Path(sys.argv[2]).resolve();source=Path(sys.argv[3]).resolve()
dark="--dark" in sys.argv
narrow="--narrow" in sys.argv
large_text="--large-text" in sys.argv
run=root/'out'/('skin-import-ui-'+uuid.uuid4().hex[:10]);inns=run/'Inns';inns.mkdir(parents=True)
archive=run/'JUDGMENT.zip'
with ZipFile(archive,'w') as z:z.write(source/'Skin.xml','JUDGMENT/Skin.xml')
(run/'settings.json').write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=dark,
    **({role: {"scale": 1.5} for role in ("status", "input", "cardCaption", "body", "listDetail")} if large_text else {}))),encoding='utf8')
env=os.environ.copy();env['CARDWIRTHRE_ENGINE']=str(engine)
p=subprocess.Popen(['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),'-Executable',str(app),'-InnDirectory',str(inns),'-FontSettings',str(run/'settings.json')],stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding='utf8',env=env)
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

def assert_management(opened):
    deadline=time.monotonic()+8
    expected={"スキンを取り込む…", "スキンフォルダーを開く", "再読み込み"}
    while time.monotonic()<deadline:
        view=ask("state",text=True)
        names={c["name"] for c in view["controls"]}
        if {"スキン", "宿の名前", "作成"} <= names and (expected <= names if opened else not expected & names):
            time.sleep(.45)
            return
        time.sleep(.2)
    raise AssertionError(("management visibility", opened, names))

def toggle():
    ask("wait",id="InnSkinManagement")
    ask("activate",id="InnSkinManagement")

try:
    ready=json.loads(p.stdout.readline());assert ready["ready"],ready;print(ready,flush=True)
    if narrow: ask("resize",width=650,height=540)
    else: ask("resize",width=1100,height=760)
    click('スタート');click('宿を新規作成');assert_experimental();assert_management(False)
    ask('screenshot',path=str(run/'collapsed.png'))
    ask('set',name='宿の名前',type='Edit',value='標準の宿')
    click('作成')
    ask('wait',name='標準の宿',type='ListItem')
    standard_files=list(inns.glob('*.json'))
    assert len(standard_files)==1
    standard=json.loads(standard_files[0].read_text(encoding='utf-8-sig'))
    assert standard['name']=='標準の宿' and standard.get('skin') is None, standard
    click('宿を新規作成');assert_management(False)
    ask('set',name='宿の名前',type='Edit',value='スキン検証宿')
    toggle();assert_management(True);assert_experimental()
    ask('screenshot',path=str(run/'expanded.png'))
    toggle();assert_management(False)
    toggle();assert_management(True)
    click('スキンを取り込む…');assert_experimental()
    ask('wait',name='取り込み元のパス',type='Edit');ask('set',name='取り込み元のパス',type='Edit',value=str(archive));ask('screenshot',path=str(run/'choose-import.png'));click('内容を確認')
    ask('wait',name='取り込む',type='Button');assert_experimental();ask('screenshot',path=str(run/'preview.png'));click('取り込む')
    installed=run/'Skin'/'JUDGMENT'/'Skin.xml'
    deadline=time.monotonic()+12
    while not installed.exists() and time.monotonic()<deadline:time.sleep(.2)
    assert installed.read_bytes()==(source/'Skin.xml').read_bytes()
    ask('wait',name='スキン',type='ComboBox');assert_management(True)
    click('再読み込み');assert_experimental()
    ask('screenshot',path=str(run/'installed.png'))
    toggle();assert_management(False)
    # Open the themed dropdown and choose both options, rather than relying
    # on the selection made automatically by the importer.
    def select_skin(fragment):
        click('スキン','ComboBox')
        deadline=time.monotonic()+6
        while time.monotonic()<deadline:
            controls=ask('state',bounds=True)['controls']
            entry=next((c for c in controls if c['type']=='ListItem' and fragment in c['name']),None)
            if entry is not None: break
            time.sleep(.15)
        else: raise AssertionError(('skin dropdown option missing',fragment,controls))
        ask('screenshot',path=str(run/('dropdown-'+fragment+'.png')))
        click(entry['name'],'ListItem')
        time.sleep(.35)
    select_skin('標準（中世ファンタジーⅠ型）')
    select_skin('JUDGMENT')
    click('作成')
    ask('wait',name='スキン検証宿',type='ListItem')
    created=next(data for file in inns.glob('*.json')
                 if (data:=json.loads(file.read_text(encoding='utf-8-sig')))['name']=='スキン検証宿')
    assert created['skin']['id']=='JUDGMENT', created
    click('「スキン検証宿」の管理')
    click('スキンを変更…','MenuItem')
    click('変更先のスキン','ComboBox')
    ask('wait',name='キャンセル',type='Button')
    ask('screenshot',path=str(run/'change-skin-dropdown.png'))
    changed_option=next(c for c in ask('state')['controls'] if c['type']=='ListItem' and 'JUDGMENT' in c['name'])
    click(changed_option['name'],'ListItem')
    time.sleep(.3)
    click('キャンセル')
    time.sleep(.6)
    click('宿を新規作成');assert_management(False);click('宿の選択に戻る')
    print('collapsed default, standard creation, management, ZIP installation, selected skin creation and reset succeeded',run,flush=True)
except Exception:
    try: ask('screenshot',path=str(run/'failure.png'))
    except Exception: pass
    print("failure artifacts",run,flush=True)
    raise
finally:
    try:
        reply=ask('force-quit');print('force-quit',reply,flush=True);assert reply['exited']
    finally:p.stdin.close();p.wait(timeout=15)

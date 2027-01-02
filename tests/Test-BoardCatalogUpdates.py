"""Real board: live filesystem updates, preserved document and no unintended departure."""
import json, os, subprocess, sys, time, uuid, zipfile
from pathlib import Path
root=Path(__file__).resolve().parents[1];app=Path(sys.argv[1]).resolve();dark='--dark' in sys.argv;large='--large-text' in sys.argv
run=root/'out'/('catalog-update-'+uuid.uuid4().hex[:8]);inns=run/'Inns';scenarios=run/'Scenario';inns.mkdir(parents=True);scenarios.mkdir()
(run/'settings.json').write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=dark)),encoding='utf8')
fonts=run/'fonts.json';fonts.write_text(json.dumps({r:{'scale':1.5} for r in ('heading','input','listItem','listDetail','button','status','body','tab')} if large else {}),encoding='utf8')
(inns/'test.json').write_text(json.dumps(dict(format='reiwa-cardwirth-inn',version=7,name='更新確認の宿',party=dict(money=0,backpack=[],members=[dict(name='検証者',coupons={},level=3)]),adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1),ensure_ascii=False),encoding='utf8')
def summary(title):return f'<Summary dataVersion="4"><Property><Name>{title}</Name><Author>検証</Author><Level min="1" max="5"/><StartAreaId>1</StartAreaId></Property></Summary>'
area='<Area><Property><Id>1</Id><Name>入口</Name></Property></Area>'
def loose(name):
    p=scenarios/name;(p/'Area').mkdir(parents=True);(p/'Summary.xml').write_text(summary(name),encoding='utf8');(p/'Area/1.xml').write_text(area,encoding='utf8');return p
keep=loose('保存確認');(keep/'readme.txt').write_text('本文を確認します。\n'*70+'末尾の条件',encoding='utf8');loose('街の探索');loose('森の探索')
archive=scenarios/'追加.zip'
def write_archive(a,b):
    with zipfile.ZipFile(archive,'w') as z:
        for member,title in [('A',a),('B',b)]:z.writestr(member+'/Summary.xml',summary(title));z.writestr(member+'/Area/1.xml',area)
print(run,flush=True)
with subprocess.Popen(['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),'-Executable',str(app),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenarios),'-FontSettings',str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding='utf8',cwd=root) as p:
    ready=json.loads(p.stdout.readline());assert ready['ready'],ready
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+'\n');p.stdin.flush();r=json.loads(p.stdout.readline());assert r.get('ok'),(command,kw,r);return r['result']
    def act(name,typ='Button'):req("activate",wait=True,name=name,type=typ);time.sleep(.25)
    def wait_count(n):req('wait',name=f'{n}件',type='Text',timeout=30000)
    def shot(name):time.sleep(.4);req('screenshot',path=str(run/(name+'.png')));print(name,flush=True)
    try:
        req('resize',width=1600,height=900);req("open-screen",screen="board",inn="更新確認の宿");wait_count(3)
        act('保存確認','ListItem');act('添付文書');req('wait',id='ScenarioDocumentReader');shot('00-attachment');req('scroll',id='ScenarioDocumentReader',percent=100);shot('01-before')
        write_archive('追加作品甲','追加作品乙');wait_count(5);req('wait',id='ScenarioDocumentReader');shot('02-added')
        stamp=archive.stat();write_archive('変更作品甲','追加作品乙');assert archive.stat().st_size==stamp.st_size;os.utime(archive,ns=(stamp.st_atime_ns,stamp.st_mtime_ns))
        req('wait',name='変更作品甲',type='ListItem',timeout=30000);req('wait',name='追加作品甲',type='ListItem',until='absent');req('wait',id='ScenarioDocumentReader');shot('03-replaced')
        req('set',name='シナリオを検索',type='Edit',value='保存確認');wait_count(1);act('保存確認','ListItem')
        (keep/'Summary.xml').unlink();wait_count(0);req('wait',name='依頼を受ける',type='Button',until='absent');shot('04-removed')
        req('set',name='シナリオを検索',type='Edit',value='');wait_count(4);req('resize',width=550,height=500);shot('05-small')
        if any(c['name']=='シナリオの管理' for c in req('state')['controls']):
            act('シナリオの管理');act('シナリオを再確認','MenuItem')
        else:act('シナリオを再確認')
        # The fourth row can be offscreen at 550x500. Verify the refresh in
        # the narrow menu, then expose all rows to UI Automation.
        req('wait',name='シナリオを再確認',type='MenuItem',until='absent')
        wait_count(4);req('resize',width=1600,height=900)
        req('wait',name='変更作品甲',type='ListItem');req('wait',name='追加作品乙',type='ListItem');shot('06-refresh')
    except Exception:
        shot('failure');(run/'failure.json').write_text(json.dumps(req('state',text=True,bounds=True),ensure_ascii=False),encoding='utf8');raise
    finally:assert req('force-quit')['exited'] is True
print('PASS',flush=True)

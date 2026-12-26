"""Real-board notice cache: repeat selection while source is locked, then reopen.

The only files locked/rewritten are generated test images.
"""
import ctypes, json, subprocess, sys, time, uuid
from ctypes import wintypes
from pathlib import Path
from PIL import Image, ImageDraw

root=Path(__file__).resolve().parents[1];app=Path(sys.argv[1]).resolve()
run=(Path(sys.argv[2]).resolve() if len(sys.argv)>2 else root/'out')/('board-notice-cache-'+uuid.uuid4().hex[:8])
inns=run/'Inns'; scenarios=run/'Scenario';inns.mkdir(parents=True);scenarios.mkdir()
(run/'settings.json').write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=True)),encoding='utf8')
(inns/'test.json').write_text(json.dumps(dict(format='reiwa-cardwirth-inn',version=7,name='挿絵確認の宿',party=dict(money=0,backpack=[],members=[dict(name='冒険者',coupons={},level=1)]),adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding='utf8')
def paint(path,color,scale):
    img=Image.new('RGBA',(74*scale,94*scale));ImageDraw.Draw(img).rectangle((8*scale,8*scale,65*scale,85*scale),fill=color+(255,));img.save(path)
red=(235,27,35); green=(23,215,61); blue=(28,65,235)
for name,color in [('Aの貼紙',red),('Bの貼紙',green)]:
    folder=scenarios/name; (folder/'Area').mkdir(parents=True);(folder/'Material').mkdir()
    (folder/'Summary.xml').write_text(f'<Summary dataVersion="4" scaledimage="True"><Property><Name>{name}</Name><Author>確認用</Author><ImagePath>Material/notice.png</ImagePath><Description>挿絵の確認。</Description><StartAreaId>1</StartAreaId></Property></Summary>',encoding='utf8')
    (folder/'Area/01.xml').write_text('<Area><Property><Id>1</Id><Name>街道</Name></Property></Area>',encoding='utf8')
    paint(folder/'Material/notice.png',color,1);paint(folder/'Material/notice.x2.png',color,2)
print('artifacts:',run,flush=True)
# Windows exclusive open prevents an uncached RE request from reading the source.
kernel=ctypes.WinDLL('kernel32',use_last_error=True)
open_file=kernel.CreateFileW;open_file.argtypes=[wintypes.LPCWSTR,wintypes.DWORD,wintypes.DWORD,ctypes.c_void_p,wintypes.DWORD,wintypes.DWORD,wintypes.HANDLE];open_file.restype=wintypes.HANDLE
close=kernel.CloseHandle;close.argtypes=[wintypes.HANDLE];close.restype=wintypes.BOOL
invalid=ctypes.c_void_p(-1).value
with subprocess.Popen(['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),'-Executable',str(app),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenarios)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding='utf8',cwd=root) as proc:
    ready=json.loads(proc.stdout.readline());assert ready['ready'],ready
    def req(command,**kw):
        proc.stdin.write(json.dumps(dict(command=command,**kw))+'\n');proc.stdin.flush();r=json.loads(proc.stdout.readline());assert r.get('ok'),(command,kw,r);return r['result']
    def act(name,typ='Button'):
        req('wait',name=name,type=typ);req('activate',name=name,type=typ)
    def shot(label,color):
        req('wait',id='ScenarioOverview');time.sleep(.3)
        path=run/(label+'.png');req('screenshot',path=str(path))
        img=Image.open(path).convert('RGB');w,h=img.size;right=img.crop((w//2,0,w,h))
        # Each artificial image has a distinctly colored rectangle.
        pixels=sum(all(abs(a-b)<15 for a,b in zip(pixel,color)) for pixel in right.getdata())
        assert pixels>1000,(label,pixels);print(label,pixels,flush=True)
    handles=[]
    try:
        req('resize',width=1600,height=900);act('スタート');act('挿絵確認の宿','ListItem');act('入る');act('貼紙を見る');act('Aの貼紙','ListItem');shot('01-first',red)
        act('Bの貼紙','ListItem');shot('02-second',green)
        for file in (scenarios/'Aの貼紙'/'Material').glob('*.png'):
            handle=open_file(str(file),0x80000000,0,None,3,0x80,None)
            assert handle!=invalid,(file,ctypes.get_last_error());handles.append(handle)
        act('Aの貼紙','ListItem');shot('03-cached-locked-source',red)
        for h in handles:assert close(h)
        handles.clear()
        act('宿へ戻る');req('wait',name='貼紙を見る',type='Button')
        paint(scenarios/'Aの貼紙'/'Material'/'notice.png',blue,1)
        paint(scenarios/'Aの貼紙'/'Material'/'notice.x2.png',blue,2)
        act('貼紙を見る');act('Aの貼紙','ListItem');shot('04-reopened-new-image',blue)
        print('PASS',flush=True)
    finally:
        for h in handles:close(h)
        assert req('force-quit')['exited'] is True

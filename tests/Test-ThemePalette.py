"""Check shared palette and selection/disabled-state changes through IWA."""
import json
from collections import Counter
from pathlib import Path
import subprocess
import sys
import time
import uuid
from zipfile import ZipFile
from PIL import Image

root = Path(__file__).resolve().parents[1]
app = Path(sys.argv[1]).resolve()
for mode, selected, surface, control, footer in (
    ('light', (230,213,184), (238,231,220), (247,240,228), (230,218,202)),
    ('dark', (81,74,63), (55,49,45), (68,58,51), (49,43,39)),
    ('blue', (215,227,239), (238,231,220), (247,240,228), (230,218,202)),
):
    scratch = root/'out'/('theme-palette-'+mode+'-'+uuid.uuid4().hex[:8])
    inns=scratch/'Inns'; inns.mkdir(parents=True)
    scenarios=scratch/'Scenario'; scenarios.mkdir()
    settings=scratch/'settings.json'
    settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
        OpenLastInn=False, ShareDiscordActivity=False, DarkMode=mode=='dark', ThemePaletteVersion=1,
        ThemeColor=0xFF355578 if mode=='blue' else 0xFF52614D)),encoding='utf8')
    (inns/'test.json').write_text(json.dumps(dict(format='reiwa-cardwirth-inn', version=7,
        name='配色検証の宿', party=dict(money=0,backpack=[],members=[dict(name='一人目',coupons={},level=2),
        dict(name='二人目',coupons={},level=2)]),adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=2)),encoding='utf8')
    with ZipFile(scenarios/'probe.wsn','w') as z:
        z.writestr('Summary.xml','<Summary dataVersion="4"><Property><Name>配色検証</Name><Author>検証</Author><StartAreaId>1</StartAreaId></Property></Summary>')
        z.writestr('Area/Area1.xml','<Area><Property><Id>1</Id></Property></Area>')
    with subprocess.Popen(['powershell.exe','-NoProfile','-File',str(root/'Inspect-IWA.ps1'),
        '-Executable',str(app),'-InnDirectory',str(inns),'-ScenarioDirectory',str(scenarios),
        '-FontSettings',str(settings)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding='utf8',cwd=root) as p:
        assert json.loads(p.stdout.readline())['ready']
        def req(command,**kw):
            p.stdin.write(json.dumps(dict(command=command,**kw))+'\n');p.stdin.flush()
            r=json.loads(p.stdout.readline());assert r['ok'],(command,kw,r);return r.get('result')
        def act(name=None,kind='Button',id=None):
            q=dict(id=id) if id else dict(name=name,type=kind)
            req('wait',**q);req('activate',**q);time.sleep(.4)
        def snap(label):
            time.sleep(.5);path=scratch/(label+'.png');req('screenshot',path=str(path))
            return Image.open(path).convert('RGB'),req('state',bounds=True)
        def count_color(counts, color):
            # Capture can differ by one channel value after compositor rounding.
            return sum(n for rgb,n in counts.items() if all(abs(a-b)<=1 for a,b in zip(rgb,color)))
        def count_in(im,view,color,**query):
            bounds=next(x['bounds'] for x in view['controls'] if all(x.get(k)==v for k,v in query.items()))
            w=view['window'];x=round(bounds['x']-w['x']);y=round(bounds['y']-w['y']);a=round(bounds['width']);b=round(bounds['height'])
            return count_color(Counter(im.crop((x,y,x+a,y+b)).getdata()),color)
        try:
            req('resize',width=1120,height=790);act('スタート');req('wait',name='入る',type='Button')
            im,v=snap('picker');assert count_in(im,v,selected,name='配色検証の宿',type='ListItem')>500
            act('入る')
            im,v=snap('inn-unavailable')
            # The unillustrated portrait exposes the shared physical card stock.
            # Keep it warm in both modes without applying the UI accent to the art.
            card_stock = (208,196,177) if mode=='dark' else (226,216,199)
            assert count_in(im,v,card_stock,name='一人目',type='Button')>500
            resume=next(c for c in v['controls'] if c['name']=='冒険の再開' and c['type']=='Button')
            assert not resume['enabled']
            assert count_in(im,v,(136,132,125),name='冒険の再開',type='Button')>=30
            # A player card opens the existing owned-card pane directly (Py-style),
            # including at narrow widths where only one pane can fit.
            for width,height,slot,member in ((1120,790,1,'二人目'),(750,650,0,'一人目')):
                req('resize',width=width,height=height)
                act(member);req('wait',id='InventoryPocketMember'+str(slot))
                im,v=snap('inn-member-'+str(slot))
                assert count_in(im,v,selected,id='InventoryPocketMember'+str(slot))>40
                assert count_in(im,v,selected,id='InventoryPocketMember'+str(1-slot))<40
                act('宿へ戻る')
            req('resize',width=1120,height=790)
            act(id='InnCamp');req('wait',name='パーティ編成',type='Button')
            assert not any(c['name']=='パーティ情報' for c in req('state')['controls'])
            act('パーティ編成');req('wait',name='戻る',type='Button');act('戻る');act(id='InnTable')
            act('パーティ編成');act('一人目')
            im,v=snap('formation-first')
            assert count_in(im,v,(230,213,184),name='一人目',type='Button')>60
            act('二人目');im,v=snap('formation-second')
            assert count_in(im,v,(230,213,184),name='二人目',type='Button')>60
            act('戻る');act('セーブ');req('wait',name='セーブする',type='Button')
            im,v=snap('save')
            assert count_in(im,v,selected,name='セーブ',type='Button')>100
            assert not next(c for c in v['controls'] if c['id']=='InnSnapshotAutosave')['enabled']
            act('ロード');im,v=snap('load')
            assert count_in(im,v,selected,name='ロード',type='Button')>100
            act('宿へ戻る');act('荷物袋');req('wait',id='InventoryPocketMember0')
            for slot in (0,1,0):
                act(id='InventoryPocketMember'+str(slot));im,v=snap('inventory-'+str(slot))
                assert count_in(im,v,selected,id='InventoryPocketMember'+str(slot))>80
                assert count_in(im,v,selected,id='InventoryPocketMember'+str(1-slot))<40
            req('resize',width=750,height=650);time.sleep(.4)
            if not any(c.get('id')=='InventoryPocketMember0' for c in req('state')['controls']): act('仲間の所有カード')
            req('wait',id='InventoryPocketMember0')
            act(id='InventoryPocketMember1');im,v=snap('inventory-narrow')
            assert count_in(im,v,selected,id='InventoryPocketMember1')>40
            act('宿へ戻る');req('resize',width=1120,height=790);act('貼紙を見る');req('wait',name='配色検証',type='ListItem');act('配色検証','ListItem')
            im,v=snap('board');counts=Counter(im.getdata())
            primary = (53,85,120) if mode=='blue' else (121,45,58)
            assert count_in(im,v,primary,name='依頼を受ける',type='Button')>500, mode
            assert all(count_color(counts,c)>1000 for c in (surface,control,footer,selected)),(mode,[(c,count_color(counts,c)) for c in (surface,control,footer,selected)])
            print(mode,'shared colors, unavailable menu, inn member shortcut, camp formation, save/load, inventory and board OK',scratch,flush=True)
        finally:
            assert req('force-quit')['exited'];p.wait(timeout=15)

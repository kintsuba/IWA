"""Check shared palette and selection/disabled-state changes through IWA."""
import json
from collections import Counter
from pathlib import Path
import sys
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
    if any(a.startswith('--mode=') for a in sys.argv) and '--mode='+mode not in sys.argv: continue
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
        stripe=(169,194,155) if mode=="dark" else (53,85,120) if mode=="blue" else (82,97,77)
        def marker_pixels(im,view,**query):
            bounds=next(x["bounds"] for x in view["controls"] if all(x.get(k)==v for k,v in query.items()))
            w=view["window"];x=round(bounds["x"]-w["x"]);y=round(bounds["y"]-w["y"]);h=round(bounds["height"])
            return count_color(Counter(im.crop((x,y,x+12,y+h)).getdata()),stripe)
        try:
            req('resize',width=1120,height=790);act('スタート');req('wait',name='入る',type='Button')
            im,v=snap('picker');assert count_in(im,v,selected,name='配色検証の宿',type='ListItem')>500
            if '--baseline-stock' not in sys.argv: assert marker_pixels(im,v,name='配色検証の宿',type='ListItem')>40
            if mode == 'dark' and '--baseline-stock' not in sys.argv:
                assert count_in(im,v,(121,45,58),name='入る',type='Button') > 500
                assert count_in(im,v,(191,149,144),name='入る',type='Button') > 40
            act('入る')
            if '--snapshot-only' in sys.argv:
                act('セーブ');act(id='InnSnapshotSlot2')
                im,v=snap('slot2');assert marker_pixels(im,v,id='InnSnapshotSlot2')>40
                act('セーブする');req('wait',name='#02 にセーブしました。',type='Text')
                im,v=snap('slot2-saved');assert marker_pixels(im,v,id='InnSnapshotSlot2')>40
                act('セーブする');req('wait',name='キャンセル',type='Button');snap('overwrite-confirm')
                act('キャンセル');req('wait',name='セーブする',type='Button')
                im,v=snap('overwrite-cancelled');assert marker_pixels(im,v,id='InnSnapshotSlot2')>40
                act('ロード');act(id='InnSnapshotAutosave')
                im,v=snap('automatic-selected');assert marker_pixels(im,v,id='InnSnapshotAutosave')>40
                assert not any(c['id']=='InnSnapshotSlot1' for c in v['controls'])
                assert marker_pixels(im,v,id='InnSnapshotSlot2')<20
                print(mode,'snapshot stripe save, overwrite cancel and automatic selection PASS',scratch,flush=True)
                continue
            im,v=snap('inn-unavailable')
            # The unillustrated portrait exposes the shared physical card stock.
            # Keep it warm in both modes without applying the UI accent to the art.
            card_stock = (208,196,177) if mode=='dark' else (226,216,199)
            stock_exact=count_in(im,v,card_stock,name='一人目',type='Button')
            if '--baseline-stock' in sys.argv:
                print("baseline stock exact pixels",stock_exact,scratch,flush=True)
                sys.exit(0)
            # The current skin retains the faint authored card watermark over its stock.
            # Verify the warm base rather than demanding thousands of identical pixels.
            bounds=next(c["bounds"] for c in v["controls"] if c["name"]=="一人目" and c["type"]=="Button")
            w=v["window"];x=round(bounds["x"]-w["x"]);y=round(bounds["y"]-w["y"]);a=round(bounds["width"]);b=round(bounds["height"])
            pix=Counter(im.crop((x,y,x+a,y+b)).getdata())
            assert sum(n for rgb,n in pix.items() if all(abs(i-j)<=8 for i,j in zip(rgb,card_stock)))>500,(mode,stock_exact,pix.most_common(4))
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
            act('パーティ編成');req('wait',id='PartyActions');act('一人目');req('wait',id='FormationMemberRemove')
            im,v=snap('formation-first')
            assert count_in(im,v,(230,213,184),name='一人目',type='Button')>60
            act('二人目');im,v=snap('formation-second')
            assert count_in(im,v,(230,213,184),name='二人目',type='Button')>60
            act('戻る');act('セーブ');req('wait',name='セーブする',type='Button')
            im,v=snap('save')
            assert count_in(im,v,selected,name='セーブ',type='Button')>100
            assert not next(c for c in v['controls'] if c['id']=='InnSnapshotAutosave')['enabled']
            assert marker_pixels(im,v,id='InnSnapshotSlot1')>40
            act(id='InnSnapshotSlot2');im,v=snap('save-slot2')
            assert marker_pixels(im,v,id='InnSnapshotSlot2')>40 and marker_pixels(im,v,id='InnSnapshotSlot1')<20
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
            act('宿へ戻る');act('貼紙を見る');req('wait',name='配色検証',type='ListItem')
            # Resize only after navigation has settled. The return from the narrow inventory
            # can otherwise race the window placement update and leave the board narrow.
            req('resize',width=1120,height=790)
            for _ in range(5):
                if req('state',bounds=True)['window']['width'] >= 1100: break
                time.sleep(.3);req('resize',width=1120,height=790)
            else: raise AssertionError('Board did not resize to the wide test layout')
            act('配色検証','ListItem');req('wait',name='依頼を受ける',type='Button')
            im,v=snap('board');counts=Counter(im.getdata())
            assert marker_pixels(im,v,name='配色検証',type='ListItem')>40
            primary = (53,85,120) if mode=='blue' else (121,45,58)
            assert count_in(im,v,primary,name='依頼を受ける',type='Button')>500, mode
            assert all(count_color(counts,c)>1000 for c in (surface,control,footer,selected)),(mode,[(c,count_color(counts,c)) for c in (surface,control,footer,selected)])
            print(mode,'shared colors, unavailable menu, inn member shortcut, camp formation, save/load, inventory and board OK',scratch,flush=True)
        finally:
            assert req('force-quit')['exited'];p.wait(timeout=15)

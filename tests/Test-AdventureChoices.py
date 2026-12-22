"""Exercise real IWA choice packing, authored columns, overflow and selection via UIA."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from xml.sax.saxutils import escape

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
scratch = root / "out" / ("choice-layout-" + uuid.uuid4().hex[:8])
scenario = scratch / "Scenarios" / "選択肢検証"
(scenario / "Area").mkdir(parents=True)
inns = scratch / "Inns"
inns.mkdir()
settings = scratch / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
                                    OpenLastInn=False, ShareDiscordActivity=False)), encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(
    format="reiwa-cardwirth-inn", version=7, name="選択肢試験の宿",
    party=dict(money=0, backpack=[], members=[dict(name="冒険者", coupons={}, level=1)]),
    adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=1,
)), encoding="utf8")
(scenario / "Summary.xml").write_text('''<Summary dataVersion="4"><Property><Name>選択肢検証</Name>
<Author>検証用</Author><Description>選択肢</Description><Level min="1" max="3"/><StartAreaId>1</StartAreaId>
</Property></Summary>''', encoding="utf8")
labels = ["一", "少し長い選択肢", "とても長い選択肢に対して折り返して全体を表示してください", "二", "普通の長さの選択肢",
          "三", "さらに長い文章の選択肢も幅に応じて複数行に折り返し可能です", "四", "短い選択肢", "五", "六", "最後の選択肢"]
branches = ''.join(f'<Talk type="Message" name="{escape(label)}"><Text>選択結果：{n}</Text></Talk>' for n,label in enumerate(labels))
(scenario / "Area" / "01.xml").write_text(f'''<Area dataVersion="4"><Property><Id>1</Id><Name>選択肢</Name></Property>
<Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><Talk type="Message" columns="3">
<Text>選んでください</Text><Contents>{branches}</Contents></Talk></Contents></Event></Events></Area>''', encoding="utf8")

with subprocess.Popen(["powershell.exe", "-NoProfile", "-File", str(root / "Inspect-IWA.ps1"),
                       "-Executable", str(app), "-InnDirectory", str(inns),
                       "-ScenarioDirectory", str(scenario.parent), "-FontSettings", str(settings)],
                      stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf8", cwd=root) as p:
    ready = json.loads(p.stdout.readline())
    assert ready["ready"], ready
    def req(command, **kwargs):
        p.stdin.write(json.dumps(dict(command=command, **kwargs)) + "\n")
        p.stdin.flush()
        r = json.loads(p.stdout.readline())
        assert r.get("ok"), (command, kwargs, r)
        return r.get("result")
    def activate(name, kind="Button"):
        req("wait", name=name, type=kind)
        req("activate", name=name, type=kind)
    def bounds():
        return {x['name']:x['bounds'] for x in req('state',text=True,bounds=True)['controls']
                if x['type']=='Button' and x['name'] in labels and x.get('bounds')}
    def snap(label):
        time.sleep(.6)
        b = bounds()
        req("screenshot", path=str(scratch / (label + ".png")))
        (scratch/(label+".json")).write_text(json.dumps(b,ensure_ascii=False),encoding="utf8")
        print(label, len(b), list(b), flush=True)
        return b
    def check_complete(b):
        assert set(b)==set(labels), b
        assert all(r['height']>=42 for r in b.values()), b
        for a in labels[:-1]:
            i=labels.index(a); x,y=b[a],b[labels[i+1]]
            assert y['y']>=x['y']-2, (a,x,y)
            if abs(x['y']-y['y'])<2: assert x['x']<y['x'], (a,x,y)
    req("resize", width=1600,height=900)
    activate("スタート"); activate("選択肢試験の宿", "ListItem"); activate("入る")
    activate("貼紙を見る"); activate("依頼を受ける"); req('wait',name=labels[0],type='Button')
    check_complete(snap("normal-wide"))
    req("resize",width=1200,height=700)
    b=snap("normal-medium")
    # A small width may require scrolling for long text, unlike the short real-world fixtures.
    if labels[-1] not in b or b[labels[-1]]['height']<42:
        req('scroll',id='AdventureChoices',percent=100)
        b=snap('normal-medium-bottom')
        assert labels[-1] in b and b[labels[-1]]['height']>=42,b
    req("resize",width=520,height=500)
    b=snap("normal-small")
    # Compact screens scale the whole scene, including the normal 44-DIP choice controls.
    # Overflow must expose the page buttons without relying on the OS overlay scrollbar.
    if labels[-1] not in b or b[labels[-1]]['height']<29:
        req('wait',name='下の選択肢を見る',type='Button')
        for _ in range(10):
            down=next((x for x in req('state')['controls'] if x.get('name')=='下の選択肢を見る' and x['type']=='Button'),None)
            if not (down and down['enabled']): break
            activate('下の選択肢を見る'); time.sleep(.4)
        b=snap("normal-small-bottom")
        assert labels[-1] in b and b[labels[-1]]['height']>=29,b
        req('wait',name='上の選択肢を見る',type='Button')
        req('scroll',id='AdventureChoices',percent=0)
        b=snap('normal-small-top')
        assert labels[0] in b and b[labels[0]]['height']>=29,b
    req("resize",width=1600,height=900)
    activate('冒険のメニュー'); activate('一時的に原作のレイアウトを使う','MenuItem')
    c=snap("classic-wide")
    assert set(c)==set(labels),c
    for i in range(0,12,3):
        row=[c[x] for x in labels[i:i+3]]
        assert max(x['y'] for x in row)-min(x['y'] for x in row)<3,row
        assert row[0]['x']<row[1]['x']<row[2]['x'],row
    req('resize',width=520,height=500)
    c=snap('classic-small'); assert set(c)==set(labels) and all(x['height']>0 for x in c.values()),c
    for i in range(0,12,3):
        row=[c[x] for x in labels[i:i+3]]
        assert max(x['y'] for x in row)-min(x['y'] for x in row)<3,row
    activate(labels[-1]); req('wait',name='OK',type='Button')
    display=req('state',text=True)['controls']; assert any(x['type']=='Text' and '選択結果：11' in x['name'] for x in display),display
    req('quit')
print(f"Choice layout verified: {scratch}")

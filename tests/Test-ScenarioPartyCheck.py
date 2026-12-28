"""Read-only board party check: six, empty, wide/narrow, long traits and attachments."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid

root = Path(__file__).resolve().parents[1]
app = Path(sys.argv[1]).resolve()
large = "--large-text" in sys.argv
dark = "--dark" in sys.argv
empty = "--empty" in sys.argv
single = "--single" in sys.argv
scratch = root / "out" / ("board-party-" + uuid.uuid4().hex[:8])
inns = scratch / "Inns"
scenarios = scratch / "Scenario"
inns.mkdir(parents=True)
scenarios.mkdir()
settings = scratch / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
    OpenLastInn=False, ShareDiscordActivity=False, DarkMode=dark, ThemePaletteVersion=1, ThemeColor=4283588941)), encoding="utf8")
fonts = scratch / "fonts.json"
fonts.write_text(json.dumps({role:{"scale":1.5} for role in ("heading","button","tab","status","input","body","cardCaption","listDetail")} if large else {}), encoding="utf8")
traits = ["秀麗","高貴の出","都会育ち","裕福","厚き信仰","誠実","冷静沈着","無欲","献身的","秩序派","進取派","神経質","好奇心旺盛","穏健","楽観的","勤勉","陽気","派手","謙虚","上品","繊細","硬派","お人好し","名誉こそ命"]
names = ["レオン","ミラ","エルナ","ローザ","セス","最後の冒険者カイル"]
levels = [2,3,3,4,4,2]
party=[]
if not empty:
    faces=root.parent/"CardWirthRE"/"references"/"CardWirthNext-1.60-15-run"/"CardWirthNext"/"Data"/"Face"
    paths=("Male-ADT/Male-ADT00.bmp","Female-ADT/Female-ADT01.bmp","Female-ADT/Female-ADT03.bmp","Female-ADT/Female-ADT05.bmp","Male-OLD/Male-OLD00.bmp","Male-ADT/Male-ADT04.bmp")
    for i,(name,level) in enumerate(zip(names,levels)):
        path=faces/paths[i]
        profile=dict(sex="女性" if i in (1,2,3) else "男性", age="老人" if i==4 else "若者", aptitude="標準型",
                     traits=traits if i==5 else ["誠実","好奇心旺盛","冷静沈着"], portrait=None)
        member=dict(name=name, coupons={}, level=level, registration=dict(id=i+1, profile=profile))
        if path.exists():
            from PIL import Image
            from io import BytesIO
            image=Image.open(path).convert("RGBA")
            image.putdata([(r,g,b,0 if (r,g,b)==(255,0,255) else a) for r,g,b,a in image.getdata()])
            data=BytesIO();image.save(data,format="PNG")
            member["source_profile"]=dict(portraits=[list(data.getvalue())])
        party.append(member)
    if single: party=party[:1]
inn_file=inns/"test.json"
inn_file.write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="参加条件確認の宿",
    party=dict(money=380,backpack=[],members=party) if party else dict(money=0,backpack=[]),adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=len(party))),encoding="utf8")
original=inn_file.read_bytes()
for name,doc in (("参加条件の確認",True),("別の依頼",False)):
    folder=scenarios/name
    (folder/"Area").mkdir(parents=True)
    (folder/"Summary.xml").write_text(f'<Summary dataVersion="4"><Property><Name>{name}</Name><Author>検証用</Author>'
        '<Description>対象レベル2〜4。冒険者6人向け。\n男性かつ誠実な冒険者が1人以上必要です。\n詳しい参加条件は添付文書を参照してください。</Description><Level min="2" max="4"/><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
    (folder/"Area/01.xml").write_text('<Area><Property><Id>1</Id><Name>街道</Name></Property></Area>',encoding="utf8")
    if doc:
        (folder/"readme.txt").write_text("参加条件\n"+"依頼の説明を確認します。\n"*40+"最後の条件：名誉こそ命の冒険者が1人必要です。",encoding="utf8")

with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(app),
    "-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)], stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root) as p:
    ready=json.loads(p.stdout.readline());assert ready["ready"],ready
    print("artifacts:",scratch,flush=True)
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline());assert r.get("ok"),(command,kw,r)
        return r.get("result")
    def act(**kw):
        req("wait",**kw);req("activate",**kw);time.sleep(.4)
    def state():return req("state",text=True,bounds=True)
    def ctl(id,view=None):
        found=[c for c in (view or state())["controls"] if c.get("id")==id]
        assert len(found)==1,(id,found)
        return found[0]
    def shot(name):
        path=scratch/(name+".png");req("screenshot",path=str(path));return path
    def check_toggle_icon(path):
        from PIL import Image
        view=state();win=view["window"];button=bounds("ScenarioPartyCheckToggle",view)
        label=next(c["bounds"] for c in view["controls"] if c.get("name")=="パーティー確認" and c["type"]=="Text" and
            button["x"]<=c["bounds"]["x"]<button["x"]+button["width"] and button["y"]<=c["bounds"]["y"]<button["y"]+button["height"])
        bx,by,bw,bh=map(round,(button["x"]-win["x"],button["y"]-win["y"],button["width"],button["height"]))
        lx,ly,lw,lh=map(round,(label["x"]-win["x"],label["y"]-win["y"],label["width"],label["height"]))
        with Image.open(path) as opened:
            im=opened.convert("RGB")
            def center(left,top,right,bottom):
                ys=[]
                for y in range(top,bottom):
                    for x in range(left,right):
                        rgb=im.getpixel((x,y))
                        if (sum(rgb)>540 if dark else sum(rgb)<450):ys.append(y)
                assert ys,(path,left,top,right,bottom)
                return (min(ys)+max(ys))/2
            label_center=center(lx,ly,lx+lw,ly+lh)
            glyph_center=center(lx+lw+2,by+5,bx+bw-5,by+bh-5)
            assert abs(label_center-glyph_center)<=3,(path,label_center,glyph_center)
            print("toggle ink centers",label_center,glyph_center,flush=True)
    def choose(name):
        act(name=name,type="ListItem")
        if any(c["name"]=="詳細" and c["type"]=="Button" for c in state()["controls"]):act(name="詳細",type="Button")
    def detail(name):
        assert name in ctl("ScenarioPartyIdentity")["name"],ctl("ScenarioPartyIdentity")
    def toggle():act(id="ScenarioPartyCheckToggle")
    def bounds(id,view=None):return ctl(id,view)["bounds"]
    def assert_footer():
        view=state(); b=bounds("ScenarioPartyCheckToggle",view)
        accept=next(c["bounds"] for c in view["controls"] if c.get("name")=="依頼を受ける" and c["type"]=="Button")
        assert b["x"]+b["width"]<accept["x"] and abs(b["y"]+b["height"]/2-accept["y"]-accept["height"]/2)<=3,(b,accept)
    try:
        req("resize",width=1100,height=790)
        act(name="スタート",type="Button");act(name="参加条件確認の宿",type="ListItem");act(name="入る",type="Button");act(name="貼紙を見る",type="Button")
        choose("参加条件の確認")
        req("wait",id="ScenarioOverview")
        if empty:
            req("wait",id="ScenarioPartyCheckToggle",until="disabled");shot("empty")
            assert ctl("ScenarioPartyCheckToggle")["enabled"] is False
            assert not any(c.get("id")=="ScenarioPartyCheckClose" for c in state()["controls"])
            sys.exit(0)
        before=bounds("ScenarioOverview");assert_footer();check_toggle_icon(shot("closed"))
        toggle();req("wait",id="ScenarioPartyMember0");detail("レオン");assert_footer()
        assert ctl("ScenarioPartyMember0")["hasFocus"],"focus did not enter the party drawer"
        assert abs(bounds("ScenarioOverview")["x"]-before["x"])<=2 and abs(bounds("ScenarioOverview")["y"]-before["y"])<=2
        assert "誠実" in ctl("ScenarioPartyTraits")["name"]
        check_toggle_icon(shot("wide"))
        # Regression: the short traits line must be visible in the same
        # 935x746 layout as the reported clipped text. Keep the portrait size.
        if not large:
            req("resize",width=935,height=746);time.sleep(.8)
            identity=bounds("ScenarioPartyIdentity"); short_traits=bounds("ScenarioPartyTraits")
            assert short_traits["height"] >= identity["height"] - 1, (identity, short_traits)
            shot("935-short-traits")
            req("resize",width=1100,height=790);time.sleep(.6)
        if not single:
            act(id="ScenarioPartyMember5");detail(names[5])
            req("scroll",id="ScenarioPartyDetails",percent=100);time.sleep(.6)
            assert "名誉こそ命" in ctl("ScenarioPartyTraits")["name"]
            req("scroll",id="ScenarioPartyDetails",percent=0);time.sleep(.4)
            assert ctl("ScenarioPartyMember5")["itemStatus"]=="選択中"
        act(id="ScenarioAttachmentTab");req("wait",id="ScenarioDocument");req("scroll",id="ScenarioDocumentReader",percent=100);time.sleep(.6);shot("wide-document")
        for width,height in ((650,540),(550,500)):
            req("resize",width=width,height=height);time.sleep(.7)
            # The board's current compact navigation/selected document stays intact.
            if any(c["name"]=="詳細" and c["type"]=="Button" for c in state()["controls"]):act(name="詳細",type="Button")
            req("wait",id="ScenarioDocumentReader");assert_footer()
            if not single:
                req("scroll",id="ScenarioPartyDetails",percent=0)
            detail("レオン" if single else names[5])
            assert ctl("ScenarioPartyMember0" if single else "ScenarioPartyMember5")["itemStatus"]=="選択中"
            req("scroll",id="ScenarioDocumentReader",percent=100)
            if not single:
                req("scroll",id="ScenarioPartyDetails",percent=100)
            time.sleep(.6)
            if not single: assert "名誉こそ命" in ctl("ScenarioPartyTraits")["name"]
            shot(f"{width}-document")
            if not single:
                req("scroll",id="ScenarioPartyDetails",percent=0)
            act(id="ScenarioOverviewTab");req("wait",id="ScenarioOverviewReader")
            try:req("scroll",id="ScenarioOverviewReader",percent=100)
            except AssertionError:pass  # short overview already fits
            time.sleep(.5);req("wait",id="ScenarioOverview");shot(f"{width}-overview")
            act(id="ScenarioAttachmentTab");req("wait",id="ScenarioDocumentReader")
        # Repeated toggles during the transition must not let a stale closing
        # completion hide a reopened drawer or change its selection.
        req("activate",id="ScenarioPartyCheckToggle")
        req("activate",id="ScenarioPartyCheckToggle")
        time.sleep(.4);req("wait",id="ScenarioPartyCheckClose");detail("レオン" if single else names[5])
        req("activate",id="ScenarioPartyCheckClose");time.sleep(.06);shot("closing-frame")
        req("wait",id="ScenarioPartyCheckClose",until="absent");req("wait",id="ScenarioDocument")
        toggle();detail("レオン" if single else names[5]);toggle();req("wait",id="ScenarioPartyCheckClose",until="absent")
        req("resize",width=1100,height=790);time.sleep(.6)
        assert_footer();choose("別の依頼");req("wait",id="ScenarioOverview");toggle();detail("レオン" if single else names[5]);shot("other-entry")
        print("party state, details, attachments, dimensions, open/close and selection verified",flush=True)
    except Exception:
        try:shot("failure");(scratch/"failure-state.json").write_text(json.dumps(state(),ensure_ascii=False),encoding="utf8")
        except Exception:pass
        raise
    finally:
        assert req("force-quit")["exited"] is True
        assert inn_file.read_bytes()==original,"party check changed the inn"

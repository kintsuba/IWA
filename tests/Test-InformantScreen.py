"""Independent informant: actual WinUI, isolated inn, no physical input."""
import os, json, sys, time, subprocess, uuid
from pathlib import Path

root=Path(__file__).resolve().parents[1]
if "--real" in sys.argv and "--targets" in sys.argv:raise SystemExit("--real and --targets are mutually exclusive")
if ("--relations" in sys.argv or "--restricted-art" in sys.argv) and "--targets" not in sys.argv:sys.argv.append("--targets")
app=Path(sys.argv[1]).resolve()
run=root/"out"/("informant-"+uuid.uuid4().hex[:8])
inns=run/"Inns"; scenarios=run/"Scenario"; inns.mkdir(parents=True); scenarios.mkdir()
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode="--dark" in sys.argv)),encoding="utf8")
fonts=run/"fonts.json"
fonts.write_text(json.dumps({role:{"scale":1.5} for role in ("heading","input","status","button","listDetail","listItem","tab","body")} if "--large-text" in sys.argv else {}),encoding="utf8")
inn=inns/"test.json"
inn.write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="情報屋検証の宿",party=dict(money=0,backpack=[],members=[dict(name="検証者",coupons={"旅の証":0},level=3,aptitudes=dict(physical=[7,6,5,4,3,2],mental=[1,0,-1,0,1]))]),adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding="utf8")
for name,card,desc in [("交易所","月の祈り","旅人を回復する"),("青の森","月の祈り","敵を攻撃する"),("青の森","森の祈り","味方を回復する")]:
    if "--third-review" in sys.argv and name=="交易所":
        desc += "。検証用の長い解説です。" * 40
    d=scenarios/name; (d/"SkillCard").mkdir(parents=True,exist_ok=True);(d/"Area").mkdir(exist_ok=True)
    (d/"Summary.xml").write_text(f'<Summary dataVersion="4"><Property><Name>{name}</Name><Author>検証作者</Author><Description>検証作品</Description><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
    (d/"Area/01.xml").write_text('<Area><Property><Id>1</Id><Name>街道</Name></Property></Area>',encoding="utf8")
    n=len(list((d/"SkillCard").glob("*.xml")))+1
    (d/"SkillCard"/f"{n}.xml").write_text(f'<SkillCard><Property><Id>{n}</Id><Name>{card}</Name><Description>{desc}</Description><Level>1</Level><KeyCodes>回復&#10;解錠</KeyCodes></Property></SkillCard>',encoding="utf8")
if "--targets" in sys.argv:
    for name,person,coupon in [("交易所","旅人","商人"),("青の森","旅人","冒険者")]:
        d=scenarios/name
        (d/"CastCard").mkdir()
        (d/"CastCard/01.xml").write_text(f'<CastCard><Property><Id>1</Id><Name>{person}</Name><Description>{name}の人物</Description><Level>3</Level><Coupons><Coupon>{coupon}</Coupon></Coupons></Property></CastCard>',encoding="utf8")
    def event(name,body,ignition=""):
        (scenarios/name/"Area/01.xml").write_text(f'<Area><Property><Id>1</Id><Name>街道</Name></Property><Events><Event><Ignitions><KeyCodes>{ignition}</KeyCodes></Ignitions><Contents>{body}</Contents></Event></Events></Area>',encoding="utf8")
    event("交易所",'<Talk type="Message"><Text>秘密の扉</Text><Contents><Get type="Coupon" coupon="救護者" name="はい"/><Branch type="Coupon" coupon="盗賊"/><Get type="Cast" id="1"/></Contents></Talk>',"解錠&#10;無関係なキー")
    event("青の森",'<Branch type="Coupon" coupon="盗賊"/><Lose type="Coupon" coupon="救護者"/>')
    port=scenarios/"港町";(port/"Area").mkdir(parents=True);(port/"ItemCard").mkdir()
    (port/"Summary.xml").write_text('<Summary dataVersion="4"><Property><Name>港町</Name><Author>別作者</Author><Description>港の仕事</Description><Level min="2" max="4"/><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
    (port/"ItemCard/01.xml").write_text('<ItemCard><Property><Id>1</Id><Name>小さな針</Name><Description>道具</Description><KeyCodes>解錠</KeyCodes></Property></ItemCard>',encoding="utf8")
    event("港町",'<Talk type="Message"><Text>潮風</Text></Talk>',"解錠")
    # Only one work meets the required-coupon condition; hidden work remains excluded.
    q=scenarios/"交易所"/"Summary.xml";q.write_text(q.read_text(encoding="utf8").replace("<StartAreaId>",'<Level min="1" max="3"/><RequiredCoupons number="1">旅の証</RequiredCoupons><StartAreaId>'),encoding="utf8")
    (run/"scenario-library.json").write_text(json.dumps([dict(Work=dict(Path=str(q),Title="交易所",Author="検証作者",Description="検証作品",Format="WSN",LevelMin=1,LevelMax=3,HasImage=False,Unreadable=False),Favorite=True,LastPlayed="2026-12-01T00:00:00Z",Tags=["酒場"])],ensure_ascii=False),encoding="utf8")
if "--real" in sys.argv:
    candidates=list((root.parent/"CardWirthRE/references/CardWirthNext-1.60-15-run/CardWirthNext/Scenario/Ask").rglob("Summary.wsm"))
    real=next(p for p in candidates if "交易都市リューン" in str(p))
    scenarios=real.parent
if "--targets" in sys.argv:
    hidden=scenarios/"非表示の依頼";(hidden/"SkillCard").mkdir(parents=True)
    (hidden/"Summary.xml").write_text('<Summary dataVersion="4"><Property><Name>非表示の依頼</Name><RequiredCoupons number="1">秘密の通行証</RequiredCoupons><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
    (hidden/"SkillCard/01.xml").write_text('<SkillCard><Property><Id>1</Id><Name>秘技</Name><Level>1</Level></Property></SkillCard>',encoding="utf8")
if "--restricted-art" in sys.argv:
    from PIL import Image, ImageDraw
    art = Image.new("RGB", (32, 32), "white")
    draw = ImageDraw.Draw(art)
    draw.rectangle((4, 4, 27, 27), fill=(20, 90, 225))
    draw.ellipse((10, 10, 21, 21), fill=(255, 210, 30))
    d = scenarios / "交易所"
    art.save(d / "art.png")
    card = next((d / "SkillCard").glob("*.xml"))
    card.write_text(card.read_text(encoding="utf8").replace("</Property>", "<ImagePath>art.png</ImagePath></Property>"), encoding="utf8")
if "--partial-join" in sys.argv:
    # Cast definitions are valid, only the area with the join event is unreadable.
    (scenarios/"交易所"/"Area/01.xml").write_text("<Area><broken>",encoding="utf8")
scale=next((int(a.split("=")[1]) for a in sys.argv if a.startswith("--scale=")),0)
if scale:
    from PIL import Image, ImageDraw, ImageChops
    from io import BytesIO
    img=Image.new("RGB",(32,32),"white")
    draw=ImageDraw.Draw(img);draw.rectangle((4,4,27,27),fill=(20,90,225));draw.ellipse((10,10,21,21),fill=(255,210,30))
    blob=BytesIO();img.save(blob,format="PNG");art=blob.getvalue()
    scenarios=run/"ScaleScenario";scenarios.mkdir()
    for i in range(scale):
        work=scenarios/f"Scale-{i:05d}";(work/"SkillCard").mkdir(parents=True)
        (work/"Summary.xml").write_text(f'<Summary dataVersion="4"><Property><Name>Scale {i:05d}</Name><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
        (work/"art.png").write_bytes(art)
        (work/"SkillCard/01.xml").write_text(f'<SkillCard><Property><Id>1</Id><Name>Scale {i:05d}</Name><Level>1</Level><Description>Recovery</Description><ImagePath>art.png</ImagePath></Property></SkillCard>',encoding="utf8")
# This regression covers unlocked works; the spoiler regression uses a separate fresh inn.
inn_data=json.loads(inn.read_text(encoding="utf8"))
from xml.etree import ElementTree as ET
inn_data["completion_stamps"]=[ET.parse(p).findtext("Property/Name") for p in scenarios.rglob("Summary.xml")]
if "--real" in sys.argv: inn_data["completion_stamps"].append("交易都市リューン")
inn.write_text(json.dumps(inn_data,ensure_ascii=False),encoding="utf8")
print("artifacts:",run,flush=True)
env=dict(os.environ,CARDWIRTHRE_CATALOG_CACHE=str(run/"catalog.sqlite3"))
if "--pad" in sys.argv: env["IWA_PAD_TEST_INPUT"]=str(run/"pad.txt")
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root,env=env) as p:
    ready=json.loads(p.stdout.readline());assert ready["ready"],ready
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline());assert r.get("ok"),(command,kw,r)
        return r["result"]
    def act(name,typ="Button"):
        req("wait",name=name,type=typ);req("activate",name=name,type=typ);time.sleep(.2)
    def shot(name):
        time.sleep(.3);req("screenshot",path=str(run/(name+".png")))
        (run/(name+".json")).write_text(json.dumps(req("state",text=True,bounds=True),ensure_ascii=False),encoding="utf8")
    try:
        req("resize",width=1600,height=900)
        act("スタート");act("情報屋検証の宿","ListItem");act("入る")
        started=time.perf_counter();act("情報屋")
        if "--restricted-art" in sys.argv:
            req("wait",name="4枚",type="Text")
            req("set",name="カード名・解説を検索",type="Edit",value="旅人を回復する")
            req("wait",name="1枚",type="Text")
            deadline = time.monotonic() + 15
            while time.monotonic() < deadline:
                shot("restricted-art")
                with Image.open(run / "restricted-art.png") as frame:
                    rgb = frame.convert("RGB")
                    halves = (rgb.crop((0,0,rgb.width//2,rgb.height)), rgb.crop((rgb.width//2,0,rgb.width,rgb.height)))
                    blue = [sum(b>160 and b>r+70 and b>g+50 for r,g,b in half.getdata()) for half in halves]
                if min(blue) > 50:
                    print("PASS eligible restricted work artwork", flush=True);sys.exit(0)
                time.sleep(.25)
            raise AssertionError(("restricted work artwork was not shown",blue))
        if scale:
            import re, statistics
            scale_works="--scale-works" in sys.argv
            unit="作品" if scale_works else "枚"
            search_name="全体検索" if scale_works else "カード名・解説を検索"
            if scale_works:act("シナリオ","ListItem")
            first=None; changed=False; stable_frames=0
            regions=None
            def crop_frame(name):
                path=run/(name+".png")
                state=req("state",text=True,bounds=True) if regions is None else None
                req("screenshot",path=str(path))
                with Image.open(path) as frame:
                    rgb=frame.convert("RGB")
                    if state is not None:
                        win=state["window"]
                        def rect(c):
                            q=c["bounds"];return (q["x"]-win["x"],q["y"]-win["y"],q["x"]-win["x"]+q["width"],q["y"]-win["y"]+q["height"])
                        rows=[c for c in state["controls"] if c["type"]=="ListItem" and c["name"].startswith("Scale ") and "bounds" in c and c["bounds"].get("x") is not None]
                        if not scale_works:
                            # Incoming pages preserve the selected definition, not
                            # necessarily the first partially clipped viewport row.
                            detail_button=next((c["name"] for c in state["controls"] if c["type"]=="Button" and c["name"].endswith(" の貼紙を開く")),None)
                            if detail_button is None:return None
                            selected=detail_button.removesuffix(" の貼紙を開く")
                            rows=[c for c in rows if c["name"].startswith(selected+" ")]
                        first=next(iter(rows),None)
                        if not first:return None
                        x,y,x2,y2=rect(first)
                        if scale_works:
                            proposed=((x+5,y+4,x2-5,y2-4),(x+5,y+4,x2-5,y2-4))
                        else:
                            # Find the real loaded artwork on the right rather than assuming a
                            # particular header height or card-size setting.
                            mask=Image.new("L",rgb.size);mask.putdata([255 if b>160 and b>r+70 and b>g+50 else 0 for r,g,b in rgb.getdata()])
                            right=mask.crop((rgb.width//2,0,rgb.width,rgb.height));box=right.getbbox()
                            if box is None:return None
                            bx,by,bx2,by2=box;bx+=rgb.width//2;bx2+=rgb.width//2
                            proposed=((x+6,y+6,x2-6,min(y2-6,y+int((x2-x-8)*1.38))),(max(0,bx-10),max(0,by-20),min(rgb.width,bx2+10),min(rgb.height,by2+10)))
                        row,detail=[rgb.crop(q) for q in proposed]
                        blue=lambda im:sum(b>160 and b>r+70 and b>g+50 for r,g,b in im.getdata())
                        if not scale_works and (blue(row)<80 or blue(detail)<80):return None
                        region_holder[0]=proposed
                    else:
                        row,detail=[rgb.crop(q) for q in regions]
                    crop=Image.new("RGB",(row.width+detail.width,max(row.height,detail.height)))
                    crop.paste(row,(0,0));crop.paste(detail,(row.width,0))
                return crop
            region_holder=[None]
            def visible_art(crop):
                if crop is None:return False
                if scale_works:return sum(max(r,g,b)<140 for r,g,b in crop.getdata())>30
                return sum(b>160 and b>r+70 and b>g+50 for r,g,b in crop.getdata())>160
            while time.perf_counter()-started<180:
                controls=req("state",text=True)["controls"]
                status=next((c["name"] for c in controls if c["type"]=="Text" and re.match(r"[0-9]+"+unit,c["name"])),None)
                if status:
                    working=any(label in status for label in ("調査中…","作成中…","確認中…"))
                    if first is None and working and re.match(r"[1-9][0-9]*"+unit,status):
                        match=re.search(r"([0-9,]+) / ([0-9,]+)作品",status)
                        # The new protocol deliberately has no total until
                        # discovery finishes, so an indeterminate bar is valid.
                        if match: assert 0 <= int(match[1].replace(",","")) <= int(match[2].replace(",","")) == scale,status
                        first=time.perf_counter()-started
                        req("set",name=search_name,type="Edit",value="Scale")
                        changed=True;shot("scale-first")
                    if changed and working and stable_frames==0 and re.match(r"[1-9][0-9]+"+unit,status):
                        ref=crop_frame("stable-reference")
                        if visible_art(ref):
                            regions=region_holder[0]
                            start_count=int(re.match(r"([0-9]+)"+unit,status).group(1));time.sleep(.35);ref=crop_frame("stable-reference")
                            for n in range(16):
                                time.sleep(.15);frame=crop_frame(f"stable-{n:02d}")
                                assert visible_art(frame),f"art disappeared during indexing at frame {n}"
                                assert ImageChops.difference(ref,frame).getbbox() is None,f"first card changed during indexing at frame {n}"
                                stable_frames+=1
                            current=req("state",text=True)["controls"]
                            continued=next((c["name"] for c in current if c["type"]=="Text" and re.match(r"([0-9]+)"+unit,c["name"])),None)
                            assert continued is not None and int(re.match(r"([0-9]+)"+unit,continued).group(1))>start_count,(start_count,continued)
                    if status==f"{scale}{unit}":break
                time.sleep(.15)
            else: raise AssertionError(f"scale timeout: {status}")
            assert first is not None and changed, "No partial results during indexing"
            assert stable_frames==16, f"Did not capture continuous stable card artwork: {stable_frames}"
            complete=time.perf_counter()-started
            req("set", name=search_name, type="Edit", value="")
            time.sleep(.3)
            req("wait", name=f"{scale}{unit}", type="Text")
            timings=[]
            for j in range(12):
                t=time.perf_counter()
                req("set",name=search_name,type="Edit",value=f"Scale {j:05d}")
                req("wait",name="1"+unit,type="Text");timings.append((time.perf_counter()-t)*1000)
                t=time.perf_counter();req("set",name=search_name,type="Edit",value="")
                req("wait",name=f"{scale}{unit}",type="Text");timings.append((time.perf_counter()-t)*1000)
            print(json.dumps(dict(works=scale,target="scenario" if scale_works else "card",first_seconds=round(first,2),complete_seconds=round(complete,2),search_ui_p95_ms=round(statistics.quantiles(timings,n=20)[18],2),stable_frames=stable_frames)),flush=True)
            shot("scale-complete")
            sys.exit(0)
        def ensure_visible(name,typ):
            def visible():
                return any(c["name"]==name and c["type"]==typ and c["enabled"] for c in req("state",text=True)["controls"])
            if not visible():
                for pane in ("InformantScenarioConditions","InformantCardPersonConditions","InformantDetail"):
                    for percent in (0,50,100):
                        try:req("scroll",id=pane,percent=percent);time.sleep(.25)
                        except AssertionError:break
                        if visible():break
                    if visible():break
        def field(name,value):
            ensure_visible(name,"Edit")
            req("wait",name=name,type="Edit");req("set",name=name,type="Edit",value=value)
        def choose(name,value):
            ensure_visible(name,"ComboBox");act(name,"ComboBox");act(value,"ListItem")
        def tab(name):act(name,"ListItem")
        def focus_is(name):
            for _ in range(20):
                if any(c["hasFocus"] and c["name"]==name for c in req("state",text=True)["controls"]):return
                time.sleep(.1)
            raise AssertionError((name,req("state",text=True)["controls"]))
        def absent(name,typ):req("wait",name=name,type=typ,until="absent")
        def detail_offset():
            return next((c["scrollPercent"] for c in req("state",text=True,scrolls=True)["controls"] if c["id"]=="InformantDetail" and "scrollPercent" in c),-1)
        def pad(action):
            with (run/"pad.txt").open("a",encoding="utf8") as q:q.write(action+"\n")
            time.sleep(.4)
        if "--real" in sys.argv:
            field("カード名・解説を検索","癒身の法")
            req("wait",name="1枚",type="Text");choose("効果（検索）","回復");req("wait",name="1枚",type="Text")
            time.sleep(1);shot("ryune")
            req("focus",name="交易都市リューン の貼紙を開く",type="Button")
            req("resize",width=820,height=540);shot("ryune-short");absent("効果（検索）","ComboBox")
            req("wait",name="効果：回復 を解除",type="Button")
            act("検索条件");shot("ryune-conditions")
            req("wait",name="効果（検索）",type="ComboBox")
            act("1枚を表示");req("resize",width=1600,height=900)
            req("wait",name="効果（検索）",type="ComboBox")
            act("交易都市リューン の貼紙を開く");req("wait",name="依頼を受ける",type="Button")
            act("情報屋へ戻る");req("wait",name="1枚",type="Text");focus_is("交易都市リューン の貼紙を開く");shot("ryune-restored")
            print("PASS real Ryune",flush=True);sys.exit(0)
        count=4 if "--targets" in sys.argv else 3
        req("wait",name=f"{count}枚",type="Text");shot("card-initial")
        initial=req("state",text=True,bounds=True)["controls"]
        combo=[next(c["bounds"] for c in initial if c["type"]=="ComboBox" and c["name"]==n) for n in ("カードの大きさ","カードの並び順")]
        assert abs(combo[0]["height"]-combo[1]["height"])<=1 and abs(combo[0]["y"]-combo[1]["y"])<=1,combo
        levels=[next(c["bounds"] for c in initial if c["type"]=="Edit" and c["name"]==n) for n in ("技能レベルの下限","技能レベルの上限")]
        assert min(c["width"] for c in levels)>=50 and abs(levels[0]["width"]-levels[1]["width"])<=2,levels
        if "--partial-join" in sys.argv:
            tab("シナリオ")
            # Lightweight catalogue does not inspect the scenario's unreadable
            # area until a search requests the terms. Old engines do eagerly.
            if any(c["type"]=="Text" and c["name"]=="3作品" for c in req("state",text=True)["controls"]):
                req("wait",name="3作品",type="Text")
            else:
                deadline=time.monotonic()+10
                while time.monotonic()<deadline:
                    labels=[c["name"] for c in req("state",text=True)["controls"] if c["type"]=="Text"]
                    if "3作品" in labels or "3作品（1作品に未解析部分あり）" in labels:break
                    time.sleep(.15)
                else:raise AssertionError(labels)
            tab("人物");req("wait",name="2人",type="Text")
            act("加入の記述あり","CheckBox")
            req("wait",name="一致する人物は見つかりませんでした。加入に関する記述を確認できなかった作品があります。",type="Text")
            shot("joined");print("PASS partial join",flush=True);sys.exit(0)
        if "--evidence" in sys.argv:
            tab("シナリオ");req("wait",name="3作品",type="Text")
            field("全体検索","秘密の扉 救護者");req("wait",name="1作品",type="Text")
            act("交易所","ListItem");shot("all")
            reveal="全体検索・会話・選択肢 の一致した記述を表示"
            ensure_visible(reveal,"Button");act(reveal)
            req("wait",name="秘密の扉",type="Text")
            req("wait",name="全体検索・称号 の一致した記述を表示",type="Button")
            absent("救護者","Text");shot("revealed")
            act("一覧に戻る");act("すべて解除");req("wait",name="3作品",type="Text")
            field("キーコード（完全一致）","解錠");req("wait",name="2作品",type="Text")
            field("称号（完全一致）","盗賊");req("wait",name="1作品",type="Text")
            req("resize",width=480,height=400);time.sleep(.5);shot("small-active")
            if any(c["name"]=="作品を表示" for c in req("state",text=True)["controls"]):act("作品を表示")
            req("wait",name="条件 2件",type="Text");shot("small-results");print("PASS evidence",flush=True);sys.exit(0)
        if "--pad-navigation" in sys.argv:
            assert "--pad" in sys.argv and "--targets" in sys.argv
            pad("ToggleCamp");req("wait",name="収録作品",type="Edit");shot("pad-card-expanded")
            pad("ToggleCamp");absent("収録作品","Edit")
            tab("シナリオ");req("wait",name="3作品",type="Text");pad("ToggleCamp");focus_is("全体検索");shot("pad-scenario")
            tab("人物");req("wait",name="2人",type="Text");pad("ToggleCamp");focus_is("登場作品");shot("pad-person")
            req("resize",width=650,height=540);time.sleep(.4)
            if any(c["name"]=="2人を表示" and c["type"]=="Button" for c in req("state",text=True)["controls"]):pad("Back")
            req("wait",name="2人",type="Text");pad("ToggleCamp");req("wait",name="登場作品",type="Edit");shot("pad-person-conditions")
            pad("Back");req("wait",name="2人",type="Text")
            print("PASS gamepad search conditions",flush=True);sys.exit(0)
        choose("カードの大きさ","カード 大");shot("card-large");choose("カードの大きさ","カード 中");shot("card-medium")
        if "--filters" in sys.argv:
            # Expander native button has the explicit accessible label.
            act("詳細条件　適性・対象・収録作品・所有状況");shot("card-expanded")
            req("wait",name="収録作品",type="Edit")
            field("収録作品","交易所");time.sleep(.3);shot("card-expanded-filtered")
            field("収録作品","")
            if any(c["name"].endswith("枚を表示") and c["type"]=="Button" for c in req("state",text=True)["controls"]):
                act(f"{count}枚を表示")
            else:act("詳細条件　適性・対象・収録作品・所有状況")
            req("wait",name=f"{count}枚",type="Text")
        field("カード名・解説を検索","月の祈り");req("wait",name="2枚",type="Text")
        choose("使用者","検証者");shot("card-user")
        choose("カードの並び順","適性順");field("技能レベルの下限","2");req("wait",name="0枚",type="Text")
        field("技能レベルの上限","1");req("wait",name="レベルの範囲を確認してください。直前の条件で表示中。",type="Text")
        req("wait",name="0枚",type="Text");field("技能レベルの下限","1");req("wait",name="2枚",type="Text")
        if "--form-widths" in sys.argv:
            field("技能レベルの上限","2147483647");field("技能レベルの下限","2147483647")
            req("wait",name="0枚",type="Text");shot("card-max-levels")
            field("技能レベルの上限","4294967295");req("wait",name="レベルの範囲を確認してください。直前の条件で表示中。",type="Text")
            field("技能レベルの下限","1");field("技能レベルの上限","1");req("wait",name="2枚",type="Text")
        if "--targets" in sys.argv:
            choose("カードの種類","アイテム");absent("技能レベルの下限","Edit")
            field("カード名・解説を検索","");field("キーコード（完全一致）","解錠");req("wait",name="1枚",type="Text");shot("card-keycode")
            req("wait",name="港町 の貼紙を開く",type="Button")
            act("すべて解除");req("wait",name="4枚",type="Text")
            # Related work route must search only reaction, not possession, and restore conditions.
            tab("シナリオ");req("wait",name="3作品",type="Text");shot("scenario-start")
            if "--relations" in sys.argv:
                for label,value,n in [("全体検索","秘密の扉",1),("作品名","港町",1),("作者","別作者",1),("タグ","酒場",1),("収録カード名","小さな針",1),("会話・選択肢","潮風",1)]:
                    field(label,value);req("wait",name=f"{n}作品",type="Text")
                    field(label,"");req("wait",name="3作品",type="Text")
                for choice,value,n in [("反応する","解錠",2),("カードが持つ","解錠",3),("記述あり","解錠",3)]:
                    choose("キーコードの関係",choice);field("キーコード（完全一致）",value);req("wait",name=f"{n}作品",type="Text")
                    field("キーコード（完全一致）","");req("wait",name="3作品",type="Text")
                choose("キーコードの関係","反応する")
                for choice,value,n in [("開始に必要","旅の証",1),("取得の記述","救護者",1),("判定に使用","盗賊",2),("人物が所持","商人",1),("記述あり","救護者",2)]:
                    choose("称号の関係",choice);field("称号（完全一致）",value);req("wait",name=f"{n}作品",type="Text")
                    field("称号（完全一致）","");req("wait",name="3作品",type="Text")
                choose("称号の関係","判定に使用")
                ensure_visible("作品の条件","Button");act("作品の条件")
                field("貼紙の解説","港の仕事");req("wait",name="1作品",type="Text");field("貼紙の解説","");req("wait",name="3作品",type="Text")
                choose("形式","Classic");req("wait",name="0作品",type="Text");choose("形式","WSN");req("wait",name="3作品",type="Text")
                choose("プレイ状況","履歴あり");req("wait",name="1作品",type="Text");choose("プレイ状況","履歴なし");req("wait",name="2作品",type="Text")
                choose("プレイ状況","指定なし");ensure_visible("お気に入りのみ","CheckBox");act("お気に入りのみ","CheckBox");req("wait",name="1作品",type="Text")
                act("お気に入りのみ","CheckBox");req("wait",name="3作品",type="Text")
                field("対象レベルの下限","3");field("対象レベルの上限","3");req("wait",name="2作品",type="Text")
                field("対象レベルの下限","4");ensure_visible("レベルの範囲を確認してください。直前の条件で表示中。","Text");req("wait",name="2作品",type="Text")
                field("対象レベルの上限","4");req("wait",name="1作品",type="Text")
                act("すべて解除");req("wait",name="3作品",type="Text")
                req("scroll",id="InformantScenarioConditions",percent=100);time.sleep(.4)
                ensure_visible("レベル未設定","CheckBox");act("レベル未設定","CheckBox");req("wait",name="1作品",type="Text")
                act("すべて解除");req("wait",name="3作品",type="Text");shot("scenario-relations-tested")
                print("PASS all 15 search targets and metadata filters",flush=True)
            field("キーコード（完全一致）","解錠");req("wait",name="2作品",type="Text")
            field("称号（完全一致）","盗賊");req("wait",name="1作品",type="Text");shot("scenario-and")
            act("交易所","ListItem");req("wait",name="交易所 の貼紙を開く",type="Button");shot("scenario-detail")
            # One evidence disclosure must not reveal unrelated trigger.
            controls=req("state",text=True)["controls"]
            key=next(c["name"] for c in controls if c["type"]=="Button" and "キーコード・反応する" in c["name"] and "一致した記述" in c["name"])
            act(key);shot("scenario-evidence")
            assert not any("無関係なキー" in c.get("name","") for c in req("state",text=True)["controls"])
            act("交易所 の貼紙を開く");req("wait",name="依頼を受ける",type="Button")
            act("情報屋へ戻る");req("wait",name="交易所 の貼紙を開く",type="Button");focus_is("交易所 の貼紙を開く");shot("scenario-return")
            assert any(c["type"]=="Button" and "称号・判定に使用" in c["name"] and "一致した記述" in c["name"] for c in req("state",text=True)["controls"]), "Unrequested evidence was revealed after return"
            act("一覧に戻る");req("wait",name="1作品",type="Text");field("作者","別作者");req("wait",name="0作品",type="Text")
            field("作者","");req("wait",name="1作品",type="Text")
            field("キーコード（完全一致）","");req("wait",name="2作品",type="Text")
            choose("称号の関係","取得の記述");field("称号（完全一致）","救護者");req("wait",name="1作品",type="Text")
            choose("称号の関係","判定に使用");field("称号（完全一致）","救護者");req("wait",name="0作品",type="Text")
            field("称号（完全一致）","");field("対象レベルの下限","99");req("wait",name="0作品",type="Text")
            tab("カード");req("wait",name="4枚",type="Text")
            field("カード名・解説を検索","月の祈り 回復");req("wait",name="1枚",type="Text");ensure_visible("解錠：反応する作品を探す","Button");act("解錠：反応する作品を探す")
            req("wait",name="2作品",type="Text");shot("related-results")
            act("交易所","ListItem");req("wait",name="交易所 の貼紙を開く",type="Button")
            act("交易所 の貼紙を開く");req("wait",name="依頼を受ける",type="Button")
            act("情報屋へ戻る");req("wait",name="交易所 の貼紙を開く",type="Button")
            act("一覧に戻る");act("戻る");req("wait",name="1枚",type="Text");focus_is("解錠：反応する作品を探す");shot("related-return")
            tab("シナリオ");req("wait",name="0作品",type="Text");act("すべて解除");req("wait",name="3作品",type="Text")
            req("resize",width=650,height=540);time.sleep(.4)
            if any(c["name"]=="検索条件を変更" and c["type"]=="Button" for c in req("state",text=True)["controls"]):act("検索条件を変更")
            ensure_visible("全体検索","Edit");shot("scenario-narrow-conditions");req("wait",name="全体検索",type="Edit")
            req("resize",width=480,height=400);shot("scenario-small-conditions");req("resize",width=650,height=540)
            act("作品を表示");req("wait",name="3作品",type="Text");shot("scenario-narrow-results")
            act("交易所","ListItem");req("wait",name="交易所 の貼紙を開く",type="Button");shot("scenario-narrow-detail")
            act("戻る");req("wait",name="3作品",type="Text");act("戻る");ensure_visible("全体検索","Edit");req("wait",name="全体検索",type="Edit")
            req("resize",width=1600,height=900);tab("人物");req("wait",name="2人",type="Text");shot("person-initial")
            field("登場作品","交易所");field("所持称号（完全一致）","商人");req("wait",name="1人",type="Text")
            act("加入の記述あり","CheckBox");req("wait",name="1人",type="Text");shot("person-combination")
            field("所持称号（完全一致）","冒険者");req("wait",name="0人",type="Text")
            act("すべて解除");req("wait",name="2人",type="Text")
            req("resize",width=650,height=540);shot("person-narrow")
            if any(c["name"]=="検索条件" and c["type"]=="Button" for c in req("state",text=True)["controls"]):act("検索条件")
            shot("person-narrow-conditions")
            req("resize",width=480,height=400);shot("person-small-conditions");req("resize",width=650,height=540)
            field("登場作品","交易所");act("1人を表示");req("wait",name="1人",type="Text")
            req("resize",width=1600,height=900);tab("カード");req("wait",name="1枚",type="Text")
            req("resize",width=650,height=540);item=next(c for c in req("state",text=True)["controls"] if c["type"]=="ListItem" and "月の祈り" in c["name"])
            act(item["name"],"ListItem");req("wait",name="交易所 の貼紙を開く",type="Button");shot("card-detail-narrow")
            act("交易所 の貼紙を開く");req("wait",name="依頼を受ける",type="Button")
            act("情報屋へ戻る");req("wait",name="交易所 の貼紙を開く",type="Button");focus_is("交易所 の貼紙を開く");shot("card-detail-returned")
            act("戻る");req("wait",name="1枚",type="Text");req("resize",width=1600,height=900)
            if "--pad" in sys.argv:
                pad("Next");req("wait",name="1人",type="Text");pad("Previous");req("wait",name="1枚",type="Text")
            if "--entrypoints" in sys.argv:
                act("戻る");act("貼紙を見る");req("wait",name="シナリオを検索",type="Edit")
                absent("情報屋","Button");shot("board-entry")
                act("宿へ戻る");act("荷物袋");req("wait",name="宿へ戻る",type="Button")
                absent("アイテムを探す","Button");absent("技能を探す","Button");shot("bag-entry")
                act("宿へ戻る");act("情報屋");req("wait",name="1枚",type="Text")
        print("PASS redesigned search",flush=True)
    except Exception:
        try:shot("failure")
        except Exception:pass
        raise
    finally:
        assert req("force-quit")["exited"] is True

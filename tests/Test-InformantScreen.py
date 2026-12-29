"""Independent informant: actual WinUI, isolated inn, no physical input."""
import os, json, sys, time, subprocess, uuid
from pathlib import Path

root=Path(__file__).resolve().parents[1]
app=Path(sys.argv[1]).resolve()
run=root/"out"/("informant-"+uuid.uuid4().hex[:8])
inns=run/"Inns"; scenarios=run/"Scenario"; inns.mkdir(parents=True); scenarios.mkdir()
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode="--dark" in sys.argv)),encoding="utf8")
fonts=run/"fonts.json"
fonts.write_text(json.dumps({role:{"scale":1.5} for role in ("heading","input","status","button","listDetail","listItem","tab","body")} if "--large-text" in sys.argv else {}),encoding="utf8")
inn=inns/"test.json"
inn.write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="情報屋検証の宿",party=dict(money=0,backpack=[],members=[dict(name="検証者",coupons={},level=3,aptitudes=dict(physical=[7,6,5,4,3,2],mental=[1,0,-1,0,1]))]),adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding="utf8")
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
    (scenarios/"交易所"/"Area/01.xml").write_text('<Area><Property><Id>1</Id><Name>街道</Name></Property><Events><Event><Ignitions><KeyCodes>解錠&#10;無関係なキー</KeyCodes></Ignitions><Contents><Talk type="Message"><Text>秘密の扉</Text><Contents><Get type="Coupon" coupon="救護者" name="はい"/></Contents></Talk></Contents></Event></Events></Area>',encoding="utf8")
if "--real" in sys.argv:
    candidates=list((root.parent/"CardWirthRE/references/CardWirthNext-1.60-15-run/CardWirthNext/Scenario/Ask").rglob("Summary.wsm"))
    real=next(p for p in candidates if "交易都市リューン" in str(p))
    scenarios=real.parent
if "--targets" in sys.argv:
    hidden=scenarios/"非表示の依頼";(hidden/"SkillCard").mkdir(parents=True)
    (hidden/"Summary.xml").write_text('<Summary dataVersion="4"><Property><Name>非表示の依頼</Name><RequiredCoupons number="1">秘密の通行証</RequiredCoupons><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
    (hidden/"SkillCard/01.xml").write_text('<SkillCard><Property><Id>1</Id><Name>秘技</Name><Level>1</Level></Property></SkillCard>',encoding="utf8")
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
print("artifacts:",run,flush=True)
env=dict(os.environ,IWA_EXPERIMENTAL_INFORMANT="1",CARDWIRTHRE_CATALOG_CACHE=str(run/"catalog.sqlite3"))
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
        if scale:
            import re, statistics
            scale_works="--scale-works" in sys.argv
            unit="作品" if scale_works else "枚"
            search_name="作品名・作者・タグ・作品内を検索" if scale_works else "カード名・解説を検索"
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
                        first=next((c for c in state["controls"] if c["type"]=="ListItem" and c["name"].startswith("Scale ") and "bounds" in c),None)
                        if not first:return None
                        x,y,x2,y2=rect(first)
                        if scale_works:
                            head=next((c for c in state["controls"] if c["type"]=="Text" and c["name"]==first["name"] and c.get("bounds",{}).get("x",0)>win["x"]+win["width"]/2),None)
                            if not head:return None
                            proposed=((x+5,y+4,x2-5,y2-4),rect(head))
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
                status=next((c["name"] for c in controls if c["type"]=="Text" and re.match(r"(調査中.*：)?[0-9]+"+unit,c["name"])),None)
                if status:
                    if first is None and status.startswith("調査中") and re.search(r"：[1-9][0-9]*"+unit,status):
                        first=time.perf_counter()-started
                        req("set",name=search_name,type="Edit",value="Scale")
                        changed=True;shot("scale-first")
                    if changed and status.startswith("調査中") and stable_frames==0 and re.search(r"：[1-9][0-9]+"+unit,status):
                        ref=crop_frame("stable-reference")
                        if visible_art(ref):
                            regions=region_holder[0]
                            start_count=int(re.search(r"：([0-9]+)"+unit,status).group(1));time.sleep(.35);ref=crop_frame("stable-reference")
                            for n in range(16):
                                time.sleep(.15);frame=crop_frame(f"stable-{n:02d}")
                                assert visible_art(frame),f"art disappeared during indexing at frame {n}"
                                assert ImageChops.difference(ref,frame).getbbox() is None,f"first card changed during indexing at frame {n}"
                                stable_frames+=1
                            current=req("state",text=True)["controls"]
                            continued=next((c["name"] for c in current if c["type"]=="Text" and re.search(r"：([0-9]+)"+unit,c["name"])),None)
                            assert continued is not None and int(re.search(r"：([0-9]+)"+unit,continued).group(1))>start_count,(start_count,continued)
                    if status==f"{scale}{unit}":break
                time.sleep(.15)
            else: raise AssertionError(f"scale timeout: {status}")
            assert first is not None and changed, "No partial results during indexing"
            assert stable_frames==16, f"Did not capture continuous stable card artwork: {stable_frames}"
            complete=time.perf_counter()-started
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
        if "--real" in sys.argv:
            req("wait",name="カード名・解説を検索",type="Edit")
            req("set",name="カード名・解説を検索",type="Edit",value="癒身の法")
            req("wait",name="1枚",type="Text")
            act("効果（検索）","ComboBox");act("回復","ListItem");req("wait",name="1枚",type="Text")
            time.sleep(1);shot("ryune")
            req("resize",width=820,height=540);time.sleep(.4);shot("ryune-short")
            req("wait",name="効果（検索）",type="ComboBox",until="absent")
            req("wait",name="効果：回復 を解除",type="Button")
            req("wait",name="交易都市リューン の貼紙を開く",type="Button")
            req("resize",width=1600,height=900);req("wait",name="効果（検索）",type="ComboBox")
            act("交易都市リューン の貼紙を開く");req("wait",name="依頼を受ける",type="Button");shot("ryune-poster")
            act("情報屋へ戻る");req("wait",name="1枚",type="Text");time.sleep(1);shot("ryune-restored")
            print("PASS real Ryune",flush=True)
            sys.exit(0)
        req("wait",name="3枚",type="Text");shot("wide")
        def check_sort_toolbar(name):
            from PIL import Image
            state=json.loads((run/(name+'.json')).read_text(encoding='utf8'))
            fields=[next(c['bounds'] for c in state['controls'] if c['type']=='ComboBox' and c['name']==label) for label in ('カードの大きさ','カードの並び順')]
            assert abs(fields[0]['height']-fields[1]['height'])<=1 and abs(fields[0]['y']-fields[1]['y'])<=1,fields
            # Inspect the rendered text, not the ComboBox focus bounds.
            win=state['window']
            centers=[]
            with Image.open(run/(name+'.png')) as frame:
                gray=frame.convert('L')
                for q in fields:
                    x,y=q['x']-win['x'],q['y']-win['y']
                    region=gray.crop((x+10,y+7,x+q['width']-37,y+q['height']-7))
                    mask=region.point(lambda p:255 if (p>150 if '--dark' in sys.argv else p<130) else 0)
                    box=mask.getbbox()
                    assert box is not None,(name,q)
                    centers.append(y+7+(box[1]+box[3]-1)/2)
            assert abs(centers[0]-centers[1])<=3,(name,centers)
        def shot_sort_popup(name,labels):
            # PrintWindow omits native ComboBox popups. Capture only their own
            # visible screen rectangle, and only if the test app owns it.
            import ctypes
            from ctypes import wintypes
            from PIL import ImageGrab
            state=req('state',text=True,bounds=True)
            items=[next(c['bounds'] for c in state['controls'] if c['type']=='ListItem' and c['name']==label) for label in labels]
            x=min(q['x'] for q in items); y=min(q['y'] for q in items)
            right=max(q['x']+q['width'] for q in items); bottom=max(q['y']+q['height'] for q in items)
            u=ctypes.windll.user32
            u.GetForegroundWindow.restype=wintypes.HWND
            u.WindowFromPoint.argtypes=[wintypes.POINT]
            u.WindowFromPoint.restype=wintypes.HWND
            u.GetWindowThreadProcessId.argtypes=[wintypes.HWND,ctypes.POINTER(wintypes.DWORD)]
            def owner(h):
                pid=wintypes.DWORD()
                u.GetWindowThreadProcessId(h,ctypes.byref(pid))
                return pid.value
            if owner(u.GetForegroundWindow())!=ready['pid'] or any(owner(u.WindowFromPoint(wintypes.POINT(px,py)))!=ready['pid'] for px,py in ((x+2,y+2),(right-2,y+2),(x+2,bottom-2),(right-2,bottom-2))):
                print('Popup visual capture skipped: test window is not foreground',flush=True)
                return
            ImageGrab.grab(bbox=(x,y,right,bottom),all_screens=True).save(run/(name+'.png'))
        if '--sort-toolbar-only' in sys.argv:
            check_sort_toolbar('wide')
            act('カードの大きさ','ComboBox');shot('size-dropdown');shot_sort_popup('size-options',['カード 小','カード 中','カード 大']);act('カード 大','ListItem');shot('size-selected');check_sort_toolbar('size-selected')
            act('カードの並び順','ComboBox');shot('sort-dropdown');shot_sort_popup('sort-options',['名前順','技能レベル順','収録作品順']);act('技能レベル順','ListItem');shot('sort-selected');check_sort_toolbar('sort-selected')
            req('resize',width=650,height=540);shot('sort-toolbar-narrow');check_sort_toolbar('sort-toolbar-narrow')
            act('カードの並び順','ComboBox');shot('sort-dropdown-narrow');shot_sort_popup('sort-options-narrow',['名前順','技能レベル順','収録作品順']);act('名前順','ListItem');shot('sort-narrow-selected');check_sort_toolbar('sort-narrow-selected')
            print('PASS uniform sort toolbar',flush=True)
            sys.exit(0)
        def check_header_alignment(name):
            from PIL import Image
            state=json.loads((run/(name+'.json')).read_text(encoding='utf8'))
            win=state['window']
            controls=state['controls']
            title=next(c['bounds'] for c in controls if c['type']=='Text' and c['name']=='情報屋')
            back=next(c['bounds'] for c in controls if c['type']=='Button' and c['name']=='戻る')
            assert not any(c['name']=='情報屋（試験的）' for c in controls)
            with Image.open(run/(name+'.png')) as frame:
                rgb=frame.convert('RGB')
                def ink_center(bounds, inset=0):
                    x,y=bounds['x']-win['x'],bounds['y']-win['y']
                    box=rgb.crop((x+inset,y+inset,x+bounds['width']-inset,y+bounds['height']-inset))
                    dark='--dark' in sys.argv
                    mask=box.convert('L').point(lambda p:255 if (p>150 if dark else p<130) else 0)
                    measured=mask.getbbox()
                    assert measured is not None,(name,bounds)
                    return y+inset+(measured[1]+measured[3]-1)/2
                title_center=ink_center(title)
                arrow_center=ink_center(back,6)
                assert abs(title_center-arrow_center)<=3,(name,title_center,arrow_center)
        def check_level_width():
            controls=req('state',text=True,bounds=True)['controls']
            fields=[c['bounds'] for c in controls if c['type']=='Edit' and c['name'] in ('技能レベルの下限','技能レベルの上限')]
            assert len(fields)==2 and min(f['width'] for f in fields)>=64,fields
            assert abs(fields[0]['width']-fields[1]['width'])<=2,fields
        if '--quick-level-only' in sys.argv:
            check_header_alignment('wide')
            act('技能レベルの指定');shot('quick-level-empty');check_level_width()
            req('set',name='技能レベルの下限',type='Edit',value='2');req('set',name='技能レベルの上限',type='Edit',value='10');shot('quick-level-filled');check_level_width()
            req('set',name='技能レベルの上限',type='Edit',value='1');act('適用');req('wait',name='レベルの範囲を確認してください。',type='Text');shot('quick-level-error')
            req('set',name='技能レベルの上限',type='Edit',value='10');act('適用');req('wait',name='0枚',type='Text')
            act('技能レベルの指定');act('解除');req('wait',name='3枚',type='Text')
            req('resize',width=650,height=540);act('絞り込み');shot('quick-level-narrow-filters');check_level_width();check_header_alignment('quick-level-narrow-filters')
            act('キャンセル');req('wait',name='カード名・解説を検索',type='Edit')
            print('PASS quick level width and apply/clear',flush=True)
            sys.exit(0)
        def tab(name):
            view=req("state",text=True,bounds=True)
            item=next(c for c in view["controls"] if c["name"]==name and c["type"] in ("ListItem","TabItem","Button"))
            act(name,item["type"])
        def check_focus(name):
            for _ in range(20):
                controls=req("state",text=True)["controls"]
                if any(c["hasFocus"] and c["name"]==name for c in controls):return
                time.sleep(.1)
            raise AssertionError((name,[c for c in controls if c["hasFocus"]]))
        def detail_percent():
            return next(c["scrollPercent"] for c in req("state",text=True,scrolls=True)["controls"] if c["id"]=="InformantDetail" and "scrollPercent" in c)
        if "--third-review" in sys.argv:
            act("カードの種類","ComboBox");act("技能","ListItem")
            act("使用者","ComboBox");act("検証者","ListItem")
            req("resize",width=820,height=540);time.sleep(.4);shot("short-with-filters")
            req("wait",name="カードの種類",type="ComboBox",until="absent")
            req("wait",name="使用者",type="ComboBox",until="absent")
            req("wait",name="種類：技能 を解除",type="Button")
            req("wait",name="使用者：検証者 を解除",type="Button")
            req("resize",width=1600,height=900);req("wait",name="カードの種類",type="ComboBox")
            act("絞り込みを全解除");req("wait",name="3枚",type="Text")
            req("resize",width=650,height=540);time.sleep(.4)
            item=next(c for c in req("state",text=True)["controls"] if c["type"]=="ListItem" and "月の祈り" in c["name"] and "交易所" in c["name"])
            act(item["name"],"ListItem");req("wait",name="交易所 の貼紙を開く",type="Button")
            req("scroll",id="InformantDetail",percent=100);time.sleep(.4);before=detail_percent();assert before>90,before
            shot("poster-before-narrow")
            act("交易所 の貼紙を開く");req("wait",name="依頼を受ける",type="Button")
            act("情報屋へ戻る");req("wait",name="交易所 の貼紙を開く",type="Button")
            check_focus("交易所 の貼紙を開く");time.sleep(.4)
            req("wait",name="収録カード一覧",type="List",until="absent");shot("poster-return-narrow")
            assert abs(detail_percent()-before)<=5,(detail_percent(),before)
            act("戻る");req("wait",name="収録カード一覧",type="List")
            req("resize",width=1600,height=900);req("wait",name="交易所 の貼紙を開く",type="Button")
            act("交易所 の貼紙を開く");req("wait",name="依頼を受ける",type="Button")
            act("情報屋へ戻る");req("wait",name="3枚",type="Text");check_focus("交易所 の貼紙を開く");shot("poster-return-wide")
            tab("人物");req("wait",name="2人",type="Text")
            req("set",name="人物名・解説を検索",type="Edit",value="旅人 交易所");req("wait",name="1人",type="Text")
            act("所持称号・加入の記述を表示");act("交易所 の貼紙を開く");req("wait",name="依頼を受ける",type="Button")
            act("情報屋へ戻る");req("wait",name="1人",type="Text");check_focus("交易所 の貼紙を開く")
            req("wait",name="所持称号・加入の記述を表示",type="Button",until="absent");shot("person-detail-returned")
            tab("シナリオ");req("wait",name="2作品",type="Text")
            act("検索対象","ComboBox");act("キーコードに反応","ListItem")
            req("set",name="作品名・作者・タグ・作品内を検索",type="Edit",value="解錠");req("wait",name="1作品",type="Text")
            act("一致した記述を表示")
            req("resize",width=650,height=540);time.sleep(.4)
            act("交易所","ListItem");req("wait",name="交易所 の貼紙を開く",type="Button")
            act("交易所 の貼紙を開く");req("wait",name="依頼を受ける",type="Button")
            act("情報屋へ戻る");req("wait",name="交易所 の貼紙を開く",type="Button");check_focus("交易所 の貼紙を開く")
            req("wait",name="シナリオ検索結果",type="List",until="absent")
            req("wait",name="一致した記述を表示",type="Button",until="absent");shot("work-detail-returned")
            print("PASS short height and direct poster returns",flush=True)
            sys.exit(0)
        def card_width():
            view=req("state",text=True,bounds=True)
            return next(c["bounds"]["width"] for c in view["controls"] if c["type"]=="ListItem" and "月の祈り" in c["name"])
        small=card_width()
        act("カードの大きさ","ComboBox");act("カード 大","ListItem");req("wait",name="3枚",type="Text");shot("card-large")
        assert card_width()>small+20,(small,card_width())
        act("カードの大きさ","ComboBox");act("カード 中","ListItem");shot("card-medium")
        assert small<card_width(),(small,card_width())
        if "--pad" in sys.argv:
            def pad(action):
                with (run/"pad.txt").open("a",encoding="utf8") as q:q.write(action+"\n")
                time.sleep(.5)
            pad("Next");req("wait",name="2人",type="Text");shot("pad-person")
            pad("Previous");req("wait",name="3枚",type="Text")
            pad("ToggleCamp");req("wait",name="適用",type="Button");shot("pad-filters")
            pad("Back");req("wait",name="適用",type="Button",until="absent")

        if "--filters" in sys.argv:
            act("技能レベルの指定");check_level_width();req("set",name="技能レベルの下限",type="Edit",value="2");act("適用");req("wait",name="0枚",type="Text");act("Lv.2以上 を解除");req("wait",name="3枚",type="Text")
            act("絞り込み");shot("filters")
            req("set",name="技能レベルの下限",type="Edit",value="2")
            act("適用");req("wait",name="0枚",type="Text");shot("zero")
            req("wait",name="条件に一致するカードがありません。",type="Text")
            act("Lv.2以上 を解除");req("wait",name="3枚",type="Text")
            act("絞り込み");req("set",name="技能レベルの下限",type="Edit",value="2")
            req("resize",width=650,height=540);shot("narrow-filters")
            req("wait",name="技能レベルの下限",type="Edit")
            req("wait",name="カード名・解説を検索",type="Edit",until="absent")
            controls=req("state",text=True,bounds=True)["controls"]
            assert any(c["name"]=="情報を再確認" and not c["enabled"] for c in controls),controls
            act("適用");req("wait",name="0枚",type="Text")
            req("resize",width=1600,height=900)
            act("絞り込み");act("すべて解除");act("適用");req("wait",name="3枚",type="Text")
            act("使用者","ComboBox");act("検証者","ListItem");shot("usage")
            assert any("適性 7" in c.get("name","") and "最大 8回" in c.get("name","") for c in req("state",text=True)["controls"])
            act("カードの並び順","ComboBox");act("適性順","ListItem")
            act("カードの種類","ComboBox");act("技能","ListItem")
            act("絞り込み");act("すべて解除");act("適用");req("wait",name="3枚",type="Text");shot("all-cleared")
            req("wait",name="絞り込みを全解除",type="Button",until="absent")
            act("カードの並び順","ComboBox")
            req("wait",name="適性順",type="ListItem",until="absent")
            act("名前順","ListItem")

        if "--targets" in sys.argv:
            tab("シナリオ");req("wait",name="2作品",type="Text")
            act("絞り込み");req("set",name="対象レベルの下限",type="Edit",value="99");act("適用");req("wait",name="0作品",type="Text")
            tab("カード");req("wait",name="3枚",type="Text")
        req("wait",name="カード名・解説を検索",type="Edit");req("set",name="カード名・解説を検索",type="Edit",value="月の祈り 回復")
        req("wait",name="1枚",type="Text");shot("match")
        if "--targets" in sys.argv:
            if "--large-text" in sys.argv:
                req("scroll",id="InformantDetail",percent=100);time.sleep(.4)
            act("解錠：反応する作品を探す");req("wait",name="1作品",type="Text");shot("card-reaction")
            # Explicit related-work route returns to the card, even after a poster visit.
            act("交易所 の貼紙を開く");req("wait",name="依頼を受ける",type="Button")
            act("情報屋へ戻る");req("wait",name="1作品",type="Text")
            act("戻る");req("wait",name="1枚",type="Text");req("wait",name="交易所 の貼紙を開く",type="Button");check_focus("解錠：反応する作品を探す");shot("reaction-return")
            if "--pad" in sys.argv:
                req("resize",width=650,height=540);time.sleep(.4)
                item=next(c for c in req("state",text=True)["controls"] if c["type"]=="ListItem" and "月の祈り" in c["name"])
                req("focus",name=item["name"],type="ListItem");pad("Accept")
                req("wait",name="交易所 の貼紙を開く",type="Button");req("scroll",id="InformantDetail",percent=100);time.sleep(.3)
                act("解錠：反応する作品を探す");req("wait",name="1作品",type="Text");shot("narrow-related")
                act("戻る");req("wait",name="交易所 の貼紙を開く",type="Button")
                req("wait",name="収録カード一覧",type="List",until="absent");check_focus("解錠：反応する作品を探す");shot("narrow-related-return")
                act("戻る");req("wait",name="1枚",type="Text");req("resize",width=1600,height=900)
        act("交易所 の貼紙を開く")
        req("wait",name="依頼を受ける",type="Button");shot("poster")
        act("情報屋へ戻る")
        req("wait",name="1枚",type="Text");shot("restored")
        if "--targets" in sys.argv:
            tab("人物");req("wait",name="2人",type="Text");shot("people")
            req("set",name="人物名・解説を検索",type="Edit",value="旅人 交易所")
            req("wait",name="1人",type="Text");shot("person-match")
            tab("シナリオ");req("wait",name="0作品",type="Text")
            act("Lv.99以上 を解除");req("wait",name="2作品",type="Text");shot("works")
            act("検索対象","ComboBox");act("キーコードに反応","ListItem")
            req("set",name="作品名・作者・タグ・作品内を検索",type="Edit",value="解錠")
            req("wait",name="1作品",type="Text");act("一致した記述を表示");shot("reaction")
            view=req("state",text=True,bounds=True)
            assert not any("無関係なキー" in c.get("name","") for c in view["controls"]),view
            req("resize",width=650,height=540);time.sleep(.3)
            req("focus",name="交易所",type="ListItem")
            if "--pad" in sys.argv: pad("Accept")
            else: req("key",key="Enter")
            req("wait",name="シナリオ検索結果",type="List",until="absent");shot("narrow-work-detail");act("戻る")
            req("wait",name="シナリオ検索結果",type="List")
            controls=req("state",text=True)["controls"]
            assert any(c["hasFocus"] and c["name"] in ("シナリオ検索結果","交易所") for c in controls),controls
            req("resize",width=1600,height=900)
            tab("カード");req("wait",name="1枚",type="Text")
            req("set",name="カード名・解説を検索",type="Edit",value="秘技");req("wait",name="0枚",type="Text")
            req("set",name="カード名・解説を検索",type="Edit",value="月の祈り 回復");req("wait",name="1枚",type="Text")


        req("resize",width=650,height=540);time.sleep(.4);shot("narrow")
        view=req("state",text=True,bounds=True)
        assert not any(c["name"]=="交易所 の貼紙を開く" and c["type"]=="Button" for c in view["controls"]),view

        req("set",name="カード名・解説を検索",type="Edit",value="未収録")
        req("wait",name="0枚",type="Text");shot("empty")
        req("wait",name="絞り込みを解除",type="Button",until="absent")
        req("wait",name="検索語を消す",type="Button")
        if "--entrypoints" in sys.argv:
            act("戻る");req("resize",width=1600,height=900);act("貼紙を見る")
            req("wait",name="シナリオを検索",type="Edit")
            req("set",name="シナリオを検索",type="Edit",value="交易所")
            req("wait",name="1件",type="Text")
            shot("board-before");req("resize",width=650,height=540);shot("board-narrow");act("情報屋","Button");req("resize",width=1600,height=900)
            req("wait",name="1作品",type="Text");shot("board-entry")
            act("戻る");req("wait",name="1件",type="Text");shot("board-return")
            act("宿へ戻る");act("荷物袋");act("アイテムを探す")
            req("wait",name="0枚",type="Text");shot("bag-entry")
            act("戻る");req("wait",name="アイテムを探す",type="Button");shot("bag-return")
            act("技能を探す");req("wait",name="3枚",type="Text");shot("member-entry")
            act("戻る");req("wait",name="技能を探す",type="Button");shot("member-return")
        print("PASS",flush=True)
    except Exception:
        try:shot("failure")
        except Exception:pass
        raise
    finally:
        assert req("force-quit")["exited"] is True

"""Exercise board searches, draft range filters and responsive scope controls in the real IWA."""
import json, sys, time, subprocess, uuid
from pathlib import Path
from datetime import datetime, timezone, timedelta

root = Path(__file__).resolve().parents[1]
app = Path(sys.argv[1]).resolve()
dark = "--dark" in sys.argv
large = "--large-text" in sys.argv
run = root / "out" / ("board-filter-" + uuid.uuid4().hex[:8])
inns = run / "Inns"
scenarios = run / "Scenario"
inns.mkdir(parents=True)
scenarios.mkdir()
settings = run / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
    OpenLastInn=False, ShareDiscordActivity=False, DarkMode=dark)), encoding="utf8")
fonts = run / "fonts.json"
fonts.write_text(json.dumps({role:{"scale":1.5} for role in
    ("heading","input","status","button","listDetail","listItem","tab","body")} if large else {}), encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="絞り込み検証の宿",
    party=dict(money=0,backpack=[],members=[dict(name="検証者",coupons={},level=3)]),
    adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding="utf8")
entries=[]
for i in range(32):
    name=("街道の依頼" if i==0 else f"森の探索 {i:02}" if i%3==0 else f"街道の旅 {i:02}" if i%3==1 else f"宿場の物語 {i:02}")
    author="確認用" if i%2==0 else "村の作者"
    level=None if i%4==3 else (1,3) if i%4==0 else (3,5) if i%4==1 else (5,8)
    folder=scenarios/("森のシナリオ" if i>=16 else "")/name
    (folder/"Area").mkdir(parents=True,exist_ok=True)
    desc="旅の商人から依頼を受けた冒険者たち。"
    levels="" if level is None else f'<Level min="{level[0]}" max="{level[1]}"/>'
    summary=folder/"Summary.xml"
    summary.write_text(f'<Summary dataVersion="4"><Property><Name>{name}</Name><Author>{author}</Author>{levels}<Description>{desc}</Description><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
    (folder/"Area/01.xml").write_text('<Area><Property><Id>1</Id><Name>街道</Name></Property></Area>',encoding="utf8")
    if i==18:
        for kind,label in [("SkillCard","月の祈り"),("ItemCard","風の鈴"),("BeastCard","銀の狼")]:
            (folder/kind).mkdir()
            (folder/kind/"01.xml").write_text(f"<{kind}><Property><Id>1</Id><Name>{label}</Name><KeyCodes>浄化</KeyCodes></Property></{kind}>",encoding="utf8")
        (folder/"Area/01.xml").write_text('<Area><Events><Event><Contents><Talk type="Message"><Text>今宵の月</Text><Contents><Get type="Coupon" coupon="祈り手" name="引き受ける"/></Contents></Talk></Contents></Event></Events></Area>',encoding="utf8")
    if i==0: (folder/"readme.txt").write_text("旅人の依頼の詳細です。\n"+"説明です。\n"*60+"末尾の条件",encoding="utf8")
    work=dict(Path=str(summary),Title=name,Author=author,Description=desc,Format="WSN",LevelMin=level[0] if level else None,LevelMax=level[1] if level else None,HasImage=False,Unreadable=False,Missing=False,RequiresCoupons=False,RequirementsMet=True)
    entries.append(dict(Work=work,Favorite=i%5==0,LastPlayed=(datetime.now(timezone.utc)-timedelta(days=i)).isoformat() if i%4==0 else None,
                        Tags=["短編","戦闘"] if i%3==0 else ["長編","探索"],Position=31-i))
# Exercise internal searches on works already completed by this isolated inn.
inn_file=inns/"test.json"
inn_data=json.loads(inn_file.read_text(encoding="utf8"))
inn_data["completion_stamps"]=[entry["Work"]["Title"] for entry in entries]
inn_file.write_text(json.dumps(inn_data,ensure_ascii=False),encoding="utf8")
(run/"scenario-library.json").write_text(json.dumps(entries,ensure_ascii=False),encoding="utf8")
print("artifacts:", run, flush=True)
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(app),
    "-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],
    stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root) as p:
    ready=json.loads(p.stdout.readline());assert ready["ready"],ready
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline());assert r.get("ok"),(command,kw,r)
        return r["result"]
    def act(name,typ="Button"):
        req("wait",name=name,type=typ);req("activate",name=name,type=typ);time.sleep(.2)
    def choose(name,choice):
        act(name,"ComboBox");act(choice,"ListItem")
    def st():return req("state",text=True,bounds=True)
    def find(name,typ=None):
        return [c for c in st()["controls"] if c["name"]==name and (typ is None or c["type"]==typ)]
    def click_control(name,typ):
        view=st();b=next(c["bounds"] for c in view["controls"] if c["name"]==name and c["type"]==typ)
        win=view["window"]
        req("left-click",x=round(b["x"]+b["width"]/2-win["x"]),y=round(b["y"]+b["height"]/2-win["y"]))
    def shot(name):
        time.sleep(.25);view=st()
        req("screenshot",path=str(run/(name+".png")))
        (run/(name+".json")).write_text(json.dumps(view,ensure_ascii=False),encoding="utf8")
        print(name,flush=True)
    def count(n):
        req("wait",name=f"{n}件",type="Text")
    def search(v):
        req("set",name="シナリオを検索",type="Edit",value=v);time.sleep(.2)
    def set_level(lo,hi):
        req("set",name="対象レベルの下限",type="Edit",value=str(lo))
        req("set",name="対象レベルの上限",type="Edit",value=str(hi))
    def open_level():
        act("絞り込み");req("wait",name="範囲指定",type="RadioButton")
    def range_draft(lo,hi):
        open_level();act("範囲指定","RadioButton");set_level(lo,hi)
    def apply():
        act("適用");req("wait",name="範囲指定",type="RadioButton",until="absent")
    def clear():
        open_level();act("指定なし","RadioButton");apply()
    def recheck():
        # The menu is a separate popup. Capturing the main window can dismiss it.
        req("activate",name="シナリオの管理",type="Button")
        act("シナリオを再確認","MenuItem")
    def scope(name):
        if find(name,"ListItem"): act(name,"ListItem")
        else: choose("表示する作品",name)
    try:
        req("resize",width=1600,height=900)
        act("スタート");act("絞り込み検証の宿","ListItem");act("入る")
        if "--informant" in sys.argv:
            if "--narrow" in sys.argv: req("resize",width=650,height=540)
            shot("inn")
            if "--right-click" in sys.argv:
                view=st();win=view["window"]
                b=next(c["bounds"] for c in view["controls"] if c["name"]=="情報屋" and c["type"]=="Button")
                req("right-click",x=round(b["x"]+b["width"]/2-win["x"]),y=round(b["y"]+b["height"]/2-win["y"]))
                req("wait",id="InspectorTitle",type="Text",name="情報屋")
                shot("informant-description")
                req("key",key="Escape")
                req("wait",id="InspectorTitle",type="Text",until="absent")
            act("情報屋");req("wait",name="3枚",type="Text")
            req("set",name="カード名・解説を検索",type="Edit",value="月の祈り")
            req("wait",name="1枚",type="Text")
            assert any("森の探索 18" in c["name"] and "月の祈り" in c["name"] for c in st()["controls"] if c["type"]=="ListItem")
            shot("informant")
            act("戻る")
            req("resize",width=1600,height=900)
            req("wait",name="貼紙を見る",type="Button")
            if "--advanced" not in sys.argv:
                print("PASS informant",flush=True)
                sys.exit(0)
        act("貼紙を見る")
        count(17);shot("01-wide")
        assert not find("シナリオフォルダーを選択")
        assert not find("情報屋","Button")
        if "--advanced" in sys.argv:
            act("森のシナリオ","ListItem");act("開く");count(16)
            search("確認用");count(8)
            act("宿へ戻る");act("情報屋");act("シナリオ","ListItem")
            def works(n):req("wait",name=f"{n}作品",type="Text")
            def query(text,n):
                req("set",name="全体検索",type="Edit",value=text)
                works(n)
            query("確認用",16);shot("02-advanced")
            query("月の祈り　確認用",1)
            assert find("森の探索 18","ListItem")
            for word in ("風の鈴","銀の狼","浄化","祈り手","今宵の月 引き受ける"):
                query("",32);query(word,1)
            query("商人　確認用",16);query("商人",32);shot("03-description")
            query("",32)
            req("scroll",id="InformantScenarioConditions",percent=100)
            req("set",name="タグ",type="Edit",value="短編");works(11)
            act("情報を再確認");works(11)
            for width in [650,550,480]:
                req("resize",width=width,height=600);time.sleep(.4)
                if find("作品を表示","Button"):act("作品を表示")
                works(11);shot("04-"+str(width))
            req("resize",width=1600,height=900);time.sleep(.4)
            act("戻る");req("wait",name="貼紙を見る",type="Button")
            print("PASS advanced",flush=True)
            sys.exit(0)
        if "--sort-header-only" in sys.argv:
            # The fixture contains old Position values in reverse order. Reading it
            # must not revive the discontinued sort or damage the other data.
            sort_positions={}
            def check_sort_menu(compact, label, capture=None):
                anchor=find("並び順","Button" if compact else "ComboBox")[0]["bounds"]
                act("並び順", "Button" if compact else "ComboBox")
                typ="MenuItem" if compact else "ListItem"
                for name in ("作品名順","対象レベル順","最近遊んだ順"):
                    req("wait",name=name,type=typ)
                assert not find("手動順"),st()
                # Reopening with a different selection must not move the menu by a row.
                first=find("作品名順",typ)[0]["bounds"]
                offset=(first["x"]-anchor["x"],first["y"]-anchor["y"])
                previous=sort_positions.setdefault(compact,offset)
                assert all(abs(a-b)<=1 for a,b in zip(offset,previous)),(previous,offset)
                if not compact:
                    assert first["y"]>=anchor["y"]+anchor["height"]-1,(anchor,first)
                if capture and not compact:shot(capture)
                act(label,typ)
                if capture and compact:shot(capture)
            def check_header():
                if find("シナリオの管理","Button"):
                    assert not find("シナリオを追加","Button")
                    return
                refresh=find("シナリオを再確認","Button")[0]["bounds"]
                add=find("シナリオを追加","Button")[0]["bounds"]
                assert refresh["x"]+refresh["width"] <= add["x"]+1
                assert abs(refresh["y"]-add["y"])<=1 and abs(refresh["height"]-add["height"])<=1
                win=st()["window"]
                assert refresh["x"]>win["x"] and add["x"]+add["width"]<=win["x"]+win["width"]
            check_header()
            check_sort_menu(False,"対象レベル順","02-sort-wide")
            check_sort_menu(False,"最近遊んだ順")
            check_sort_menu(False,"対象レベル順")
            req("wait",name="街道の依頼",type="ListItem")
            act("街道の依頼","ListItem")
            assert not find("手動順で前へ") and not find("手動順で後ろへ")
            scope("お気に入り");count(7)
            check_sort_menu(False,"作品名順")
            scope("履歴");count(8)
            check_sort_menu(False,"最近遊んだ順")
            shot("03-history")
            scope("一覧");count(17)
            req("resize",width=650,height=540);time.sleep(.4);check_header()
            check_sort_menu(True,"作品名順","04-sort-narrow")
            check_sort_menu(True,"作品名順")
            shot("05-header-narrow")
            req("resize",width=550,height=500);time.sleep(.4);check_header()
            shot("06-header-small")
            recheck();count(17)
            req("wait",name="街道の依頼",type="ListItem")
            shot("07-refresh-small")
            req("resize",width=1600,height=900);time.sleep(.4);check_header()
            shot("08-header-restored")
            assert json.loads((run/"scenario-library.json").read_text(encoding="utf8"))==entries
            print("PASS sort/header",flush=True)
            sys.exit(0)
        if "--interaction-only" in sys.argv:
            choose("並び順","対象レベル順")
            scope("履歴");count(8)
            req("resize",width=650,height=540);time.sleep(.4)
            assert find("並び順","Button")[0]["itemStatus"]=="最近遊んだ順"
            scope("一覧");count(17)
            assert find("並び順","Button")[0]["itemStatus"]=="対象レベル順"
            # Optional physical keyboard check: some remote desktop sessions disallow
            # foreground/mouse input. The regular UI Automation test still exercises apply/cancel.
            try:
                click_control("シナリオを検索","Edit")
                keyboard=True
            except AssertionError as error:
                print("Keyboard input unavailable:",error,flush=True)
                keyboard=False
            range_draft(2,4)
            if keyboard:
                req("focus",name="対象レベルの上限",type="Edit");req("key",key="Enter")
                req("wait",name="範囲指定",type="RadioButton",until="absent")
            else: apply()
            count(16)
            range_draft(7,8)
            if keyboard: req("key",key="Escape")
            else: act("キャンセル")
            req("wait",name="範囲指定",type="RadioButton",until="absent");count(16)
            req("resize",width=550,height=500);time.sleep(.4)
            range_draft(4,2);shot("12-small-invalid");count(16)
            act("キャンセル");count(16)
            print("PASS interaction",flush=True)
            sys.exit(0)
        act("森のシナリオ","ListItem");act("開く");count(16)
        req("wait",name="森のシナリオ",type="Text")
        scope("お気に入り");count(7);scope("履歴");count(8)
        scope("一覧");count(16);act("上のフォルダーへ");count(17)
        range_draft(2,4);count(17);shot("02-draft");apply();count(16);shot("03-range")
        range_draft(7,2);count(16);req("wait",name="下限は上限以下にしてください。",type="Text");shot("04-invalid")
        act("キャンセル");count(16)
        range_draft(0,4);req("wait",name="1以上の整数を入力してください。",type="Text")
        act("キャンセル");count(16)
        range_draft("",2);apply();count(8)
        range_draft(4,"");apply();count(16)
        range_draft(5,5);apply();count(16)
        open_level();act("レベル未設定の作品","RadioButton");apply();count(8)
        clear();count(17)
        search("街道");count(12);req("wait",name="街道の依頼",type="ListItem")
        act("街道の依頼","ListItem");act("添付文書")
        req("scroll",id="ScenarioDocumentReader",percent=100)
        range_draft(2,4);apply();count(7)
        req("wait",id="ScenarioDocumentReader")
        assert not find("作品名・作者で検索")
        shot("05-attachment-preserved")
        clear();count(12);req("wait",id="ScenarioDocumentReader")
        search("")
        range_draft(2,4);apply();count(16)
        scope("お気に入り");count(4);shot("06-favorites")
        scope("履歴");count(8);shot("07-history")
        scope("一覧")
        count(16)
        req("resize",width=650,height=540);time.sleep(.4);shot("08-narrow")
        assert find("表示する作品","ComboBox") or find("お気に入り","ListItem")
        scope("お気に入り");count(4);scope("履歴");count(8)
        scope("一覧");count(16)
        range_draft(2,5);count(16);shot("09-narrow-draft");apply();count(24)
        req("resize",width=550,height=500);time.sleep(.4);shot("10-small")
        assert find("表示する作品","ComboBox") or find("一覧","ListItem")
        open_level();act("範囲指定","RadioButton");set_level(2,4);count(24);shot("11-small-draft");act("キャンセル");count(24)
        clear();count(17)
        print("PASS",flush=True)
    except Exception:
        try:shot("failure")
        except Exception:pass
        raise
    finally:
        assert req("force-quit")["exited"] is True

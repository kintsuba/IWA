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
inn.write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="情報屋検証の宿",party=dict(money=0,backpack=[],members=[dict(name="検証者",coupons={},level=3)]),adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding="utf8")
for name,card,desc in [("交易所","月の祈り","旅人を回復する"),("青の森","月の祈り","敵を攻撃する"),("青の森","森の祈り","味方を回復する")]:
    d=scenarios/name; (d/"SkillCard").mkdir(parents=True,exist_ok=True);(d/"Area").mkdir(exist_ok=True)
    (d/"Summary.xml").write_text(f'<Summary dataVersion="4"><Property><Name>{name}</Name><Author>検証作者</Author><Description>検証作品</Description><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
    (d/"Area/01.xml").write_text('<Area><Property><Id>1</Id><Name>街道</Name></Property></Area>',encoding="utf8")
    n=len(list((d/"SkillCard").glob("*.xml")))+1
    (d/"SkillCard"/f"{n}.xml").write_text(f'<SkillCard><Property><Id>{n}</Id><Name>{card}</Name><Description>{desc}</Description><Level>1</Level><KeyCodes>回復</KeyCodes></Property></SkillCard>',encoding="utf8")
if "--targets" in sys.argv:
    for name,person,coupon in [("交易所","旅人","商人"),("青の森","旅人","冒険者")]:
        d=scenarios/name
        (d/"CastCard").mkdir()
        (d/"CastCard/01.xml").write_text(f'<CastCard><Property><Id>1</Id><Name>{person}</Name><Description>{name}の人物</Description><Level>3</Level><Coupons><Coupon>{coupon}</Coupon></Coupons></Property></CastCard>',encoding="utf8")
    (scenarios/"交易所"/"Area/01.xml").write_text('<Area><Property><Id>1</Id><Name>街道</Name></Property><Events><Event><Ignitions><KeyCodes>解錠</KeyCodes></Ignitions><Contents><Talk type="Message"><Text>秘密の扉</Text><Contents><Get type="Coupon" coupon="救護者" name="はい"/></Contents></Talk></Contents></Event></Events></Area>',encoding="utf8")
if "--real" in sys.argv:
    candidates=list((root.parent/"CardWirthRE/references/CardWirthNext-1.60-15-run/CardWirthNext/Scenario/Ask").rglob("Summary.wsm"))
    real=next(p for p in candidates if "交易都市リューン" in str(p))
    scenarios=real.parent
if "--targets" in sys.argv:
    hidden=scenarios/"非表示の依頼";(hidden/"SkillCard").mkdir(parents=True)
    (hidden/"Summary.xml").write_text('<Summary dataVersion="4"><Property><Name>非表示の依頼</Name><RequiredCoupons number="1">秘密の通行証</RequiredCoupons><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
    (hidden/"SkillCard/01.xml").write_text('<SkillCard><Property><Id>1</Id><Name>秘技</Name><Level>1</Level></Property></SkillCard>',encoding="utf8")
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
        act("スタート");act("情報屋検証の宿","ListItem");act("入る");act("情報屋")
        if "--real" in sys.argv:
            req("wait",name="カード名・解説を検索",type="Edit")
            req("set",name="カード名・解説を検索",type="Edit",value="癒身の法")
            req("wait",name="1枚",type="Text")
            time.sleep(1);shot("ryune")
            act("交易都市リューン の貼紙を開く");req("wait",name="依頼を受ける",type="Button");shot("ryune-poster")
            act("情報屋へ戻る");req("wait",name="1枚",type="Text");time.sleep(1);shot("ryune-restored")
            print("PASS real Ryune",flush=True)
            sys.exit(0)
        req("wait",name="3枚",type="Text");shot("wide")
        if "--pad" in sys.argv:
            def pad(action):
                with (run/"pad.txt").open("a",encoding="utf8") as q:q.write(action+"\n")
                time.sleep(.5)
            pad("Next");req("wait",name="2人",type="Text");shot("pad-person")
            pad("Previous");req("wait",name="3枚",type="Text")
            pad("ToggleCamp");req("wait",name="適用",type="Button");shot("pad-filters")
            pad("Back");req("wait",name="適用",type="Button",until="absent")

        if "--filters" in sys.argv:
            act("絞り込み");shot("filters")
            req("set",name="技能レベルの下限",type="Edit",value="2")
            act("適用");req("wait",name="0枚",type="Text")
            act("絞り込み");act("すべて解除");act("適用");req("wait",name="3枚",type="Text")
            act("使用者","ComboBox");act("検証者","ListItem");shot("usage")
            act("使用者","ComboBox");act("指定なし","ListItem")

        req("wait",name="カード名・解説を検索",type="Edit");req("set",name="カード名・解説を検索",type="Edit",value="月の祈り 回復")
        req("wait",name="1枚",type="Text");shot("match")
        act("交易所 の貼紙を開く")
        req("wait",name="依頼を受ける",type="Button");shot("poster")
        act("情報屋へ戻る")
        req("wait",name="1枚",type="Text");shot("restored")
        if "--targets" in sys.argv:
            def tab(name):
                view=req("state",text=True,bounds=True)
                item=next(c for c in view["controls"] if c["name"]==name and c["type"] in ("ListItem","TabItem","Button"))
                act(name,item["type"])
            tab("人物");req("wait",name="2人",type="Text");shot("people")
            req("set",name="人物名・解説を検索",type="Edit",value="旅人 交易所")
            req("wait",name="1人",type="Text");shot("person-match")
            tab("シナリオ");req("wait",name="2作品",type="Text");shot("works")
            act("検索対象","ComboBox");act("キーコードに反応","ListItem")
            req("set",name="作品名・作者・タグ・作品内を検索",type="Edit",value="解錠")
            req("wait",name="1作品",type="Text");shot("reaction")
            tab("カード");req("wait",name="1枚",type="Text")
            req("set",name="カード名・解説を検索",type="Edit",value="秘技");req("wait",name="0枚",type="Text")
            req("set",name="カード名・解説を検索",type="Edit",value="月の祈り 回復");req("wait",name="1枚",type="Text")


        req("resize",width=650,height=540);time.sleep(.4);shot("narrow")
        view=req("state",text=True,bounds=True)
        assert not any(c["name"]=="交易所 の貼紙を開く" and c["type"]=="Button" for c in view["controls"]),view

        req("set",name="カード名・解説を検索",type="Edit",value="未収録")
        req("wait",name="0枚",type="Text");shot("empty")
        if "--entrypoints" in sys.argv:
            act("戻る");req("resize",width=1600,height=900);act("貼紙を見る")
            req("wait",name="シナリオを検索",type="Edit")
            req("set",name="シナリオを検索",type="Edit",value="交易所")
            req("wait",name="1件",type="Text")
            act("情報屋","ListItem")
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

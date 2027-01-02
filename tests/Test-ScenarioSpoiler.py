"""Spoiler restrictions in the real informant and board, including mode transitions."""
import json, os, sys, time, subprocess, uuid
from pathlib import Path
root=Path(__file__).resolve().parents[1]; app=Path(sys.argv[1]).resolve()
run=root/"out"/("spoiler-"+uuid.uuid4().hex[:8]); inns=run/"Inns"; scenarios=run/"Scenario"; inns.mkdir(parents=True); scenarios.mkdir()
dark="--dark" in sys.argv; narrow="--narrow" in sys.argv
(run/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,OpenLastInn=False,ShareDiscordActivity=False,DarkMode=dark)),encoding="utf8")
fonts=run/"fonts.json";fonts.write_text(json.dumps({r:{"scale":1.5} for r in ("heading","input","status","button","listDetail","listItem","tab","body")} if narrow else {}),encoding="utf8")
for name,stamps in [("済印の宿",["公開の店"]),("新規の宿",[])]:
    (inns/(name+".json")).write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name=name,party=dict(money=0,backpack=[],members=[dict(name="検証者",coupons={},level=3)]),completion_stamps=stamps),ensure_ascii=False),encoding="utf8")
for title,card in [("公開の店","解禁の技能"),("未訪問の店","秘密の技能")]:
    d=scenarios/title;(d/"SkillCard").mkdir(parents=True);(d/"Area").mkdir()
    (d/"Summary.xml").write_text(f'<Summary dataVersion="4"><Property><Name>{title}</Name><Author>検証</Author><Description>公開情報</Description><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
    (d/"SkillCard/01.xml").write_text(f'<SkillCard><Property><Id>1</Id><Name>{card}</Name><Level>1</Level><Description>{card}の説明</Description><KeyCodes>{card}</KeyCodes></Property></SkillCard>',encoding="utf8")
    (d/"Area/01.xml").write_text(f'<Area><Property><Id>1</Id><Name>店</Name></Property><Events><Event><Contents><Talk type="Message"><Text>{card}</Text></Talk></Contents></Event></Events></Area>',encoding="utf8")
print("artifacts:",run,flush=True)
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root,env=dict(os.environ,CARDWIRTHRE_CATALOG_CACHE=str(run/"catalog.sqlite3"))) as proc:
    ready=json.loads(proc.stdout.readline());assert ready["ready"],ready
    def req(command,**kw):
        proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush()
        r=json.loads(proc.stdout.readline());assert r.get("ok"),(command,kw,r);return r["result"]
    def act(name,typ="Button"):
        req("wait",name=name,type=typ);req("activate",name=name,type=typ);time.sleep(.2)
    def wait(name,typ="Text"):req("wait",name=name,type=typ)
    def controls():return req("state",text=True,bounds=True)["controls"]
    def no_secret():assert all("秘密の技能" not in c["name"] for c in controls()),controls()
    def pic(name):
        time.sleep(.25);return req("screenshot",path=str(run/(name+".png")))
    def mode():
        for x,y in [(750,60),(800,350),(950,60)]:
            try:
                req("left-click",x=x,y=y);req("key",key="D",ctrl=True,shift=True);time.sleep(.3);return
            except AssertionError as e:
                if "Click inside IWA" not in str(e):raise
        raise AssertionError("IWA could not receive foreground keyboard focus")
    try:
        req("resize",width=1600,height=900)
        act("スタート");act("新規の宿" if "--fresh" in sys.argv else "済印の宿","ListItem");act("入る")
        wait("情報屋","Button");pic("inn");act("情報屋")
        if "--old" in sys.argv:
            wait("作品内の検索には新しいエンジンが必要です。");no_secret();pic("old-engine");act("シナリオ","ListItem");time.sleep(.6);pic("old-public");assert any("未訪問の店" in c["name"] for c in controls());assert any("公開の店" in c["name"] for c in controls());sys.exit(0)
        if "--fresh" in sys.argv:
            wait("まだ調べる作品がありません。冒険を終えて宿に戻ると、情報が増えていきます。");no_secret();pic("empty")
            act("シナリオ","ListItem");wait("2作品");pic("fresh-public");sys.exit(0)
        wait("1枚");no_secret();pic("normal")
        if narrow:
            for _ in range(6):
                req("resize",width=650,height=680);time.sleep(.5)
                size=pic("normal-narrow")
                if size["width"]<800:
                    rows=controls()
                    note=next(c["bounds"] for c in rows if c["name"].startswith("作品内の検索は済印"))
                    tab=next(c["bounds"] for c in rows if c["name"]=="シナリオ" and c["type"]=="ListItem")
                    assert tab["y"]+tab["height"]<=note["y"]+1,(tab,note)
                    break
            else:raise AssertionError(("narrow-size",size))
            req("resize",width=1600,height=900);time.sleep(.5)
        mode();wait("2枚");pic("debug")
        mode();wait("1枚");no_secret();pic("normal-again")
        act("シナリオ","ListItem");wait("2作品")
        req("set",name="全体検索",type="Edit",value="未訪問の店");wait("1作品");pic("public")
        req("set",name="全体検索",type="Edit",value="秘密の技能");wait("0作品")
        req("set",name="全体検索",type="Edit",value="公開の店 解禁の技能");wait("1作品");pic("mixed")
        act("戻る");act("貼紙を見る");wait("2件")
        # The current board has only list/favorites/history, no advanced-search UI.
        # Its retained content-search code is scoped at the engine boundary.
        req("set",name="シナリオを検索",type="Edit",value="秘密の技能");wait("0件");pic("board-normal")
        mode();wait("0件");pic("board-debug")
        mode();wait("0件");pic("board-normal-again")
        req("set",name="シナリオを検索",type="Edit",value="未訪問の店");wait("1件");pic("board-public")
        print("PASS spoiler mode and search",flush=True)
    finally:
        assert req("force-quit")["exited"]

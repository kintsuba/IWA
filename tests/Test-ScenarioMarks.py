"""Real UI: independent scenario marks, preset/custom colors, cancel/reset and old bookmarks."""
import json, sys, time, subprocess, uuid
from pathlib import Path
from datetime import datetime, timezone

root = Path(__file__).resolve().parents[1]
app = Path(sys.argv[1]).resolve()
large = "--large-text" in sys.argv
dark = "--dark" in sys.argv
run = root / "out" / ("board-marks-" + uuid.uuid4().hex[:8])
inns = run / "Inns"
scenarios = run / "Scenario"
inns.mkdir(parents=True)
scenarios.mkdir()
(run / "settings.json").write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
    OpenLastInn=False, ShareDiscordActivity=False, DarkMode=dark)),encoding="utf8")
fonts = run / "fonts.json"
fonts.write_text(json.dumps({role:{"scale":1.5} for role in
    ("heading","input","status","button","listDetail","listItem","tab","body","fieldLabel")} if large else {}),encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="マーク確認の宿",
    party=dict(money=0,backpack=[],members=[dict(name="検証者",coupons={},level=3)]),
    adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding="utf8")
entries = []
for name,level,sub,icon,color in [
    ("廃墟の調査",(3,5),"",None,None),
    ("宿場の物語",(2,4),"","chat","teal"),
    ("旅人の忘れ物",(1,2),"","gift","orange"),
    ("古書の謎",(3,4),"","book","#7859A9"),
    ("森の道標",(2,3),"森のシナリオ","unknown","#nonsense"),
]:
    folder=scenarios/sub/name
    (folder/"Area").mkdir(parents=True)
    summary=folder/"Summary.xml"
    summary.write_text(f'<Summary dataVersion="4"><Property><Name>{name}</Name><Author>確認用</Author>'
                       f'<Description>村外れの廃墟に、奇妙な物音が響くという。</Description><Level min="{level[0]}" max="{level[1]}"/>'
                       '<StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
    (folder/"Area/01.xml").write_text('<Area><Property><Id>1</Id><Name>街道</Name></Property></Area>',encoding="utf8")
    if name=="廃墟の調査":
        (folder/"readme.txt").write_text("旅人の依頼\n"+"説明です。\n"*60+"末尾の条件",encoding="utf8")
    work=dict(Path=str(summary),Title=name,Author="確認用",Description="村外れの廃墟に、奇妙な物音が響くという。",
              Format="WSN",LevelMin=level[0],LevelMax=level[1],HasImage=False,Unreadable=False,Missing=False,
              RequiresCoupons=False,RequirementsMet=True)
    entry=dict(Work=work,Favorite=name=="廃墟の調査",LastPlayed=datetime.now(timezone.utc).replace(microsecond=0).isoformat(),
               Tags=["短編","確認"],Position=len(entries))
    if icon is not None:entry.update(MarkIcon=icon,MarkColor=color)
    entries.append(entry)
library=run/"scenario-library.json"
library.write_text(json.dumps(entries,ensure_ascii=False),encoding="utf8")
def saved():
    return next(e for e in json.loads(library.read_text(encoding="utf8")) if e["Work"]["Title"]=="廃墟の調査")
base = saved()
def check(icon,color,tags=None,legacy=False):
    e=saved()
    assert (e.get("MarkIcon"),e.get("MarkColor"))==(icon,color),e
    for field in ("Favorite","LastPlayed"):
        # JSON may normalize the date zone formatting; it must denote the same instant.
        if field=="LastPlayed":assert datetime.fromisoformat(e[field])==datetime.fromisoformat(base[field])
        else:assert e[field]==base[field],e
    assert e["Tags"]==(tags or base["Tags"]),e
    if legacy:assert e["Position"]==base["Position"],e
    else:assert "Position" not in e, "旧手動順の位置情報は保存対象から除外"
print("artifacts:",run,flush=True)
def launch(restart=False):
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
        def st():return req("state",text=True,bounds=True)
        def find(name,typ=None):return [c for c in st()["controls"] if c["name"]==name and (typ is None or c["type"]==typ)]
        def shot(name):
            view=st()
            req("screenshot",path=str(run/(name+".png")))
            (run/(name+".json")).write_text(json.dumps(view,ensure_ascii=False),encoding="utf8")
            if name in ("02-preset-draft", "05-narrow", "07-small"):
                tiles = [c["bounds"] for c in view["controls"]
                         if c["type"] == "Button" and c["name"].startswith("アイコン：")]
                assert len(tiles) == 10, tiles
                top, bottom = tiles[:5], tiles[5:]
                for row in (top, bottom):
                    assert all(abs(b["y"] - row[0]["y"]) <= 1 for b in row), row
                    assert all(a["x"] + a["width"] <= b["x"] for a, b in zip(row, row[1:])), row
                for a, b in zip(top, bottom):
                    assert abs(a["x"] - b["x"]) <= 1 and a["y"] + a["height"] <= b["y"], (a, b)
                for dimension in ("width", "height"):
                    sizes = [b[dimension] for b in tiles]
                    assert min(sizes) > 0 and max(sizes) - min(sizes) <= 1, sizes
            print(name,flush=True)
        def mark():
            act("マーク・タグを編集")
            act("マークを編集","MenuItem")
            req("wait",name="アイコン：盾",type="Button")
        def status(name):
            return find(name,"Button")[0].get("itemStatus")
        def select():
            # Narrow layout retains the selected detail when resizing from a
            # document or mark operation; do not force a nonexistent list row.
            if not find("廃墟の調査","ListItem") and find("マーク・タグを編集","Button") and find("廃墟の調査","Text"):
                return
            act("廃墟の調査","ListItem")
            if find("詳細","Button"):act("詳細")
            req("wait",name="マーク・タグを編集",type="Button")
        def try_right_click():
            view=st();b=next(c["bounds"] for c in view["controls"] if c["name"]=="廃墟の調査" and c["type"]=="ListItem")
            win=view["window"]
            try:
                req("right-click",x=round(b["x"]+22-win["x"]),y=round(b["y"]+b["height"]/2-win["y"]))
            except AssertionError as error:
                print("Physical right-click unavailable:",error,flush=True);return
            req("wait",name="アイコン：盾",type="Button")
            shot("right-click");act("キャンセル")
        def save():
            act("保存");req("wait",name="アイコン：盾",type="Button",until="absent")
        try:
            req("resize",width=1600,height=900)
            act("スタート");act("マーク確認の宿","ListItem");act("入る");act("貼紙を見る")
            req("wait",name="廃墟の調査",type="ListItem");select()
            if restart:
                mark();assert status("アイコン：盾")=="選択中";assert status("任意色を指定")=="#34857F"
                shot("09-reopened");act("標準に戻す");save();check(None,None,["短編","変更"])
                mark();assert status("アイコン：封筒")=="選択中" and status("色：標準色")=="選択中"
                act("キャンセル");shot("10-reset");return
            act("添付文書");req("scroll",id="ScenarioDocumentReader",percent=100);shot("01-before")
            if "--right-click" in sys.argv:try_right_click()
            mark();assert status("アイコン：封筒")=="選択中" and status("色：標準色")=="選択中"
            assert len([c for c in st()["controls"] if c["type"]=="Button" and c["name"].startswith("アイコン：")])==10
            assert len([c for c in st()["controls"] if c["type"]=="Button" and c["name"].startswith("色：")])==10
            act("アイコン：盾");act("色：赤");shot("02-preset-draft");check(None,None,legacy=True);save();check("shield","red")
            req("wait",id="ScenarioDocumentReader");shot("03-saved")
            mark();act("アイコン：本");act("色：青");act("キャンセル");check("shield","red")
            mark();assert status("アイコン：盾")=="選択中" and status("色：赤")=="選択中"
            act("任意色を指定")
            req("wait",name="任意色のカラーコード",type="Edit")
            req("set",name="任意色のカラーコード",type="Edit",value="#34857F")
            shot("04-custom");act("決定");assert status("任意色を指定")=="#34857F";save();check("shield","#34857F")
            # Reopen via favorites, and edit tags without changing the mark.
            if find("お気に入り","ListItem"):act("お気に入り","ListItem")
            else:
                act("表示する作品","ComboBox");act("お気に入り","ListItem")
            select();mark();assert status("任意色を指定")=="#34857F";act("キャンセル")
            act("マーク・タグを編集");act("タグを編集","MenuItem")
            req("set",name="作品のタグ",type="Edit",value="短編、変更")
            act("タグを保存");check("shield","#34857F",["短編","変更"])
            req("resize",width=650,height=540);time.sleep(.4);select();mark();shot("05-narrow")
            act("任意色を指定");req("set",name="任意色のカラーコード",type="Edit",value="#zzzzzz")
            req("wait",name="決定",type="Button",until="disabled");shot("06-invalid-color")
            assert any("16進数" in c["name"] for c in st()["controls"] if c["type"]=="Text")
            if "--right-click" in sys.argv:
                req("key",key="Escape")
                req("wait",name="任意色を指定",type="Button")
            else:
                act("キャンセル")
            assert status("任意色を指定")=="#34857F" and status("アイコン：盾")=="選択中"
            act("キャンセル")
            req("resize",width=550,height=500);time.sleep(.4);select();mark();shot("07-small")
            act("任意色を指定");shot("08-small-custom");act("キャンセル");act("キャンセル")
            check("shield","#34857F",["短編","変更"])
        except Exception:
            try:shot("failure")
            except Exception:pass
            raise
        finally:
            assert req("force-quit")["exited"] is True
launch()
launch(True)
print("PASS",flush=True)

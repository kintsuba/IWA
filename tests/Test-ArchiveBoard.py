"""Real UI: two distinct works in one ZIP, contained documents, persistent organization and resume.
Run with the integrated RE archive/scan API. No user inn, settings or scenario folder is used.
"""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import uuid
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parents[1]
app = Path(sys.argv[1]).resolve()
run = root / "out" / ("board-archive-" + uuid.uuid4().hex[:8])
inns, scenarios = run / "Inns", run / "Scenario"
inns.mkdir(parents=True)
(scenarios / "街").mkdir(parents=True)
large = "--large-text" in sys.argv
dark = "--dark" in sys.argv
(run / "settings.json").write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
    OpenLastInn=False, ShareDiscordActivity=False, DarkMode=dark)), encoding="utf8")
fonts = run / "fonts.json"
fonts.write_text(json.dumps({role: {"scale": 1.5} for role in
    ("heading", "input", "status", "button", "listDetail", "listItem", "tab", "body", "fieldLabel")} if large else {}), encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn", version=7, name="書庫確認の宿",
    party=dict(money=0, backpack=[], members=[dict(name="検証者", coupons={}, level=3)]),
    adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=1)), encoding="utf8")
archive = scenarios / "街" / "短編集.zip"
works = [("一話", "街道の依頼"), ("二話", "森の依頼")]

def write_work(z, prefix, title, document=True):
    z.writestr(prefix + "Summary.xml", f'<Summary dataVersion="4"><Property><Name>{title}</Name>'
        f'<Author>確認用</Author><Description>{title}の概要</Description><Level min="1" max="5"/>'
        '<StartAreaId>1</StartAreaId></Property></Summary>')
    z.writestr(prefix + "Area/01.xml", f'<Area><Property><Id>1</Id><Name>{title}</Name></Property>'
        '<Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine>'
        f'<Talk type="Message"><Text>{title}の冒険開始</Text></Talk>'
        '<End complete="True"/></ContentsLine></Contents></Event></Events></Area>')
    if document:
        z.writestr(prefix + "readme.txt", f"{title}の添付文書")

with ZipFile(archive, "w", ZIP_DEFLATED) as z:
    for member, title in works:
        write_work(z, member + "/", title)
with ZipFile(scenarios / "街" / "単体.wsn", "w", ZIP_DEFLATED) as z:
    write_work(z, "", "単体の依頼", document=False)
(scenarios / "街" / "関係ない文書.txt").write_text("隣接文書は表示禁止", encoding="utf8")
original = hashlib.sha256(archive.read_bytes()).hexdigest()
print("artifacts:", run, flush=True)

library = run / "scenario-library.json"
def entries():
    return {item["Work"].get("ArchiveMember"): item for item in json.loads(library.read_text(encoding="utf8"))}

def launch(restart=False):
    with subprocess.Popen(["powershell.exe", "-NoProfile", "-File", str(root / "Inspect-IWA.ps1"),
        "-Executable", str(app), "-InnDirectory", str(inns), "-ScenarioDirectory", str(scenarios), "-FontSettings", str(fonts)],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf8", cwd=root) as p:
        ready = json.loads(p.stdout.readline()); assert ready["ready"], ready
        def req(command, **kw):
            p.stdin.write(json.dumps(dict(command=command, **kw)) + "\n"); p.stdin.flush()
            r = json.loads(p.stdout.readline()); assert r.get("ok"), (command, kw, r)
            return r.get("result")
        def act(name=None, typ="Button", **kw):
            query = dict(name=name, type=typ) if name is not None else kw
            req("wait", **query); req("activate", **query); time.sleep(.25)
        def state():
            return req("state", text=True, bounds=True)
        def contains(name, typ=None):
            return any(c.get("name") == name and (typ is None or c.get("type") == typ) for c in state()["controls"])
        def shot(name):
            req("screenshot", path=str(run / (name + ".png")))
            (run / (name + ".json")).write_text(json.dumps(state(), ensure_ascii=False), encoding="utf8")
        def select(title):
            act(title, "ListItem")
            if contains("詳細", "Button"): act("詳細")
            req("wait", id="ScenarioOverview")
        def document(title):
            req("wait", id="ScenarioAttachmentTab"); act(id="ScenarioAttachmentTab")
            req("wait", name=title + "の添付文書", type="Text")
        try:
            req("resize", width=1600, height=900)
            act("スタート"); act("書庫確認の宿", "ListItem"); act("入る")
            if restart:
                act("冒険の再開")
                req("wait", name="OK", type="Button")
                assert "森の依頼の冒険開始" in json.dumps(state(), ensure_ascii=False)
                shot("resumed"); act("OK"); req("wait", name="貼紙を見る", type="Button")
                assert all(not item.get("Work", {}).get("Path", "").endswith("Summary.xml") for item in entries().values())
                return
            act("貼紙を見る"); act("街", "ListItem"); act("開く")
            req("wait", name="街道の依頼", type="ListItem"); req("wait", name="森の依頼", type="ListItem")
            select("単体の依頼"); time.sleep(.5)
            assert not contains("添付文書", "Button"), state()
            select("街道の依頼"); document("街道の依頼"); shot("first-document")
            act("お気に入りに追加")
            act("マーク・タグを編集"); act("マークを編集", "MenuItem")
            act("アイコン：盾"); act("色：赤"); act("保存")
            select("森の依頼"); document("森の依頼"); shot("second-document-wide")
            act("マーク・タグを編集"); act("マークを編集", "MenuItem")
            act("アイコン：本"); act("色：青"); act("保存")
            act("マーク・タグを編集"); act("タグを編集", "MenuItem")
            req("set", name="作品のタグ", type="Edit", value="二話専用"); act("タグを保存")
            saved = entries(); first, second = saved["一話/Summary.xml"], saved["二話/Summary.xml"]
            assert first["Favorite"] is True and second["Favorite"] is False, saved
            assert first.get("Tags") != second.get("Tags") == ["二話専用"], saved
            assert (first.get("MarkIcon"), first.get("MarkColor")) == ("shield", "red"), saved
            assert (second.get("MarkIcon"), second.get("MarkColor")) == ("book", "blue"), saved
            assert first["Work"]["Path"] == second["Work"]["Path"] == str(archive), saved
            req("resize", width=650, height=540); time.sleep(.5)
            if contains("詳細", "Button"): act("詳細")
            document("森の依頼"); shot("second-document-narrow")
            act("依頼を受ける"); req("wait", name="OK", type="Button")
            assert "森の依頼の冒険開始" in json.dumps(state(), ensure_ascii=False)
            shot("started"); act("冒険を中断"); act("中断して宿へ戻る"); req("wait", name="冒険の再開", type="Button")
            assert entries()["二話/Summary.xml"].get("LastPlayed") is not None
            assert entries()["一話/Summary.xml"].get("LastPlayed") is None
        except Exception:
            try: shot("failure")
            except Exception: pass
            raise
        finally:
            assert req("force-quit")["exited"] is True

launch()
launch(True)
assert hashlib.sha256(archive.read_bytes()).hexdigest() == original
print("PASS", flush=True)

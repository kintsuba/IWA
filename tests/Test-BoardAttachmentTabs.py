"""Check that overview and attachment tabs share the favorite action row."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid

root = Path(__file__).resolve().parents[1]
app = Path(sys.argv[1]).resolve()
dark = "--dark" in sys.argv
large = "--large-text" in sys.argv
scratch = root / "out" / ("board-attachment-tabs-" + uuid.uuid4().hex[:8])
inns = scratch / "Inns"
scenarios = scratch / "Scenario"
inns.mkdir(parents=True)
scenarios.mkdir()
config = dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False, OpenLastInn=False,
              ShareDiscordActivity=False, DarkMode=dark)
if large:
    config.update({role: {"scale": 1.5} for role in ("button", "tab", "status", "input", "body", "listDetail")})
settings = scratch / "settings.json"
settings.write_text(json.dumps(config), encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn", version=7,
    name="文書確認の宿", party=dict(money=0, backpack=[], members=[dict(name="冒険者", coupons={}, level=1)]),
    adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=1)), encoding="utf8")

for name, documents in (("街道の依頼", True), ("文書のない依頼", False)):
    folder = scenarios / name
    (folder / "Area").mkdir(parents=True)
    (folder / "Summary.xml").write_text(f'<Summary dataVersion="4"><Property><Name>{name}</Name>'
        '<Author>確認用</Author><Description>概要を確認します。</Description><StartAreaId>1</StartAreaId></Property></Summary>',
        encoding="utf8")
    (folder / "Area/01.xml").write_text('<Area><Property><Id>1</Id><Name>街道</Name></Property></Area>', encoding="utf8")
    if documents:
        (folder / "readme.txt").write_text("説明文の確認\nこれは添付文書です。", encoding="utf8")
        (folder / "notes.md").write_text("別の文書の確認", encoding="utf8")

with subprocess.Popen(["powershell.exe", "-NoProfile", "-File", str(root/"Inspect-IWA.ps1"), "-Executable",
    str(app), "-InnDirectory", str(inns), "-ScenarioDirectory", str(scenarios),
    "-FontSettings", str(settings)], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
    text=True, encoding="utf8", cwd=root) as p:
    ready = json.loads(p.stdout.readline())
    assert ready["ready"], ready
    print("artifacts:", scratch, flush=True)
    def req(command, **kw):
        p.stdin.write(json.dumps(dict(command=command, **kw))+"\n")
        p.stdin.flush()
        r = json.loads(p.stdout.readline())
        assert r.get("ok"), (command, kw, r)
        return r["result"]
    def act(**query):
        req("wait", **query)
        req("activate", **query)
        time.sleep(.25)
    def state():
        return req("state", text=True, bounds=True)
    def find(view, *, id=None, name=None):
        matches = [c for c in view["controls"] if (id is None or c["id"] == id)
                   and (name is None or c["name"] == name)]
        assert len(matches) == 1, (id, name, matches)
        return matches[0]
    def bounds(view, **query):
        b = find(view, **query)["bounds"]
        return b["x"]-view["window"]["x"], b["y"]-view["window"]["y"], b["width"], b["height"]
    def wait_text(value):
        req("wait", name=value, type="Text")
    def choose(name):
        act(name=name, type="ListItem")
        view = state()
        if any(c["name"] == "詳細" and c["type"] == "Button" for c in view["controls"]):
            act(name="詳細", type="Button")
    def check_row(favorite="お気に入りに追加"):
        req("wait", id="ScenarioAttachmentTab")
        view = state()
        a = bounds(view, id="ScenarioOverviewTab")
        b = bounds(view, id="ScenarioAttachmentTab")
        star = bounds(view, name=favorite)
        tag = bounds(view, name="マーク・タグを編集")
        assert a[0]+a[2] <= b[0]+1 and b[0]+b[2] <= star[0]+1 and star[0]+star[2] <= tag[0]+1, (a,b,star,tag)
        # The space between the two groups should grow with the pane.
        assert star[0] - (b[0]+b[2]) >= 20, (a,b,star,tag)
        centers = [y+h/2 for x,y,w,h in (a,b,star,tag)]
        assert max(centers)-min(centers) <= 3, (a,b,star,tag)
        assert tag[0]+tag[2] <= view["window"]["width"], (tag,view["window"])
        print("toolbar", a, b, star, tag, flush=True)
        return view
    def shot(name):
        req("screenshot", path=str(scratch/(name+".png")))
    try:
        req("resize", width=1100, height=760)
        act(name="スタート", type="Button")
        act(name="文書確認の宿", type="ListItem")
        act(name="入る", type="Button")
        act(name="貼紙を見る", type="Button")
        choose("街道の依頼")
        for width,height in ((1100,760),(650,540),(550,500)):
            req("resize",width=width,height=height)
            time.sleep(.4)
            view=state()
            if any(c["name"]=="詳細" and c["type"]=="Button" for c in view["controls"]):
                act(name="詳細",type="Button")
            check_row()
            req("wait",id="ScenarioOverview")
            shot(f"{width}-overview")
            act(id="ScenarioAttachmentTab")
            req("wait",id="ScenarioDocument")
            req("wait",name="添付文書を選ぶ",type="ComboBox")
            view=check_row()
            star=bounds(view,name="お気に入りに追加")
            selector=bounds(view,name="添付文書を選ぶ")
            assert selector[1] >= star[1]+star[3]-2, (selector, star)
            overview_tab=bounds(view,id="ScenarioOverviewTab")
            assert 0 < selector[0]-overview_tab[0] <= 45, (selector, overview_tab)
            shot(f"{width}-document")
            act(name="添付文書を選ぶ",type="ComboBox")
            act(name="notes.md",type="ListItem")
            time.sleep(.4)
            assert "別の文書の確認" in json.dumps(state(),ensure_ascii=False)
            act(id="ScenarioOverviewTab")
            req("wait",id="ScenarioOverview")
            act(id="ScenarioAttachmentTab")
            req("wait",id="ScenarioDocument")
            assert "別の文書の確認" in json.dumps(state(),ensure_ascii=False)
            act(id="ScenarioOverviewTab")
        req("resize",width=1100,height=760)
        act(name="お気に入りに追加",type="Button")
        check_row("お気に入りを解除")
        act(name="お気に入りを解除",type="Button")
        check_row()
        choose("文書のない依頼")
        req("wait",id="ScenarioOverview")
        time.sleep(.5)
        view=state()
        assert not any(c["id"] in ("ScenarioOverviewTab","ScenarioAttachmentTab") for c in view["controls"])
        assert any(c["name"]=="お気に入りに追加" for c in view["controls"])
        shot("no-attachments")
        print("tabs, document switching, favorite and no-attachment state verified",flush=True)
    except Exception:
        try:
            shot("failure")
            (scratch/"failure-state.json").write_text(json.dumps(state(),ensure_ascii=False),encoding="utf8")
        except Exception: pass
        raise
    finally:
        assert req("force-quit")["exited"] is True

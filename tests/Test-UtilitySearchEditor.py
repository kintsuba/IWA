"""Utility search and editor integration. All files are synthetic and isolated."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import time
import uuid
from zipfile import ZipFile

p = argparse.ArgumentParser(description=__doc__)
p.add_argument("app", type=Path)
p.add_argument("--narrow", action="store_true")
p.add_argument("--baseline", action="store_true", help="Capture pre-change ordinary UI")
p.add_argument("--inventory-only", action="store_true")
p.add_argument("--editor-only", action="store_true")
p.add_argument("--unconfigured", action="store_true", help="Check explicit editor-not-configured reason")
p.add_argument("--old-engine", action="store_true", help="Engine has no keycodes; ordinary search remains")
p.add_argument("--in-place", action="store_true", help="Use simulated gamepad settings to test restoration in an open inventory")
args = p.parse_args()
root = Path(__file__).resolve().parents[1]
run = root / "out" / ("utility-search-editor-" + uuid.uuid4().hex[:8])
inns = run / "Inns"
inns.mkdir(parents=True)
scenarios = run / "Scenario"
loose = scenarios / "Japanese 作品 & spaces"
loose.mkdir(parents=True)
summary = '<Summary dataVersion="4"><Property><Name>{name}</Name><Author>Test</Author><Description>Utility editor test</Description><StartAreaId>1</StartAreaId></Property></Summary>'
area = '<Area><Property><Id>1</Id><Name>Probe</Name></Property></Area>'
(loose / "Summary.xml").write_text(summary.format(name="Editor loose"), encoding="utf8")
(loose / "Area").mkdir()
(loose / "Area" / "01.xml").write_text(area, encoding="utf8")
packed = scenarios / "Editor packed.wsn"
with ZipFile(packed, "w") as z:
    z.writestr("Summary.xml", summary.format(name="Editor packed"))
    z.writestr("Area/01.xml", area)
editor = run / "Editor & tool.exe"
received = run / "editor-args.txt"
if not args.inventory_only and not args.unconfigured and not args.baseline:
    # A synthetic recorder, not an external editor or shell executing a string.
    src = run / "EditorRecorder.cs"
    src.write_text('''using System; using System.IO; using System.Reflection; using System.Text;
class Recorder { static void Main(string[] args) {
  File.WriteAllLines(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "editor-args.txt"),
      args, new UTF8Encoding(false));
} }
''', encoding="utf8")
    csc = Path(os.environ["WINDIR"]) / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "csc.exe"
    subprocess.run([str(csc), "/nologo", "/target:winexe", "/out:" + str(editor), str(src)],
                   check=True, creationflags=subprocess.CREATE_NO_WINDOW)
cfg = dict(PlayMusic=False, PlayEffects=False, OpenLastInn=False, ShareDiscordActivity=False,
           InnAutoSave=False, DarkMode=args.narrow, HasFolderSettings=True)
if editor.exists():
    cfg["ScenarioEditorPath"] = str(editor)
(run / "settings.json").write_text(json.dumps(cfg), encoding="utf8")
fonts = run / "fonts.json"
fonts.write_text(json.dumps({role: dict(scale=1.5) for role in
    ("dialog","body","heading","button","choice","listItem","listDetail","tab","status","input","cardCaption","menuItem")}
    if args.narrow else {}), encoding="utf8")

def item(ident, name, key):
    return dict(kind="classic_item", id=ident, name=name, quantity=1, origin=str(run/"missing-source"),
                wsn=dict(image=[], xml=f'<ItemCard dataVersion="4"><Property><Id>{ident}</Id><Name>{name}</Name>'
                    f'<KeyCodes>{key}</KeyCodes><UseLimit max="3">2</UseLimit><Price>100</Price>'
                    '<Premium>Normal</Premium></Property></ItemCard>'))
member = dict(name="冒険者", level=4, coupons={}, items=[
    {k:v for k,v in item(3,"所有薬","施錠").items() if k!="kind"}])
save = inns / "test.json"
save.write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=8,name="キーコード検証の宿",
    party=dict(money=120,backpack=[item(1,"薬草","解錠"),item(2,"別の薬","別条件")],members=[member]),
    shared_money=200,adventurers=[],storage=[item(4,"保管薬","探索")],gossips=[],completion_stamps=[],last_adventurer_id=0),
    ensure_ascii=False), encoding="utf8")
padfile = run / "pad.txt"
padfile.touch()
before = save.read_bytes()
source_before = (loose/"Summary.xml").read_bytes()
print("artifacts:",run,flush=True)
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),
    "-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),
    "-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root,env=dict(os.environ,IWA_PAD_TEST_INPUT=str(padfile))) as proc:
    ready = json.loads(proc.stdout.readline()); assert ready["ready"],ready
    def req(command,**kw):
        proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush()
        result=json.loads(proc.stdout.readline());assert result.get("ok"),(command,kw,result);return result["result"]
    def find(name=None,kind="Button",id=None):
        return dict(id=id) if id else dict(name=name,type=kind)
    def wait(name=None,kind="Button",id=None,until="enabled"):
        req("wait",until=until,**find(name,kind,id))
    def act(name=None,kind="Button",id=None):
        q=find(name,kind,id);req("wait",**q);req("activate",**q)
    def shot(name):
        time.sleep(.4);req("screenshot",path=str(run/(name+".png")))
    def state():
        return req("state",text=True,bounds=True)["controls"]
    def appears(id):
        return any(c["id"]==id and c["bounds"]["height"]>0 for c in state())
    def search(name,query):
        req("set",name=name,type="Edit",value=query)
    def toggle():
        act(id="InnOperationMenu")
        act(id="ToggleUtilityMode")
        wait("貼紙を見る")
    def search_checks(active):
        act("荷物袋")
        wait(id="inventory-bag-item-0")
        search("荷物袋を検索","解錠")
        wait(id="inventory-bag-item-0",until="visible" if active else "absent")
        wait(id="inventory-bag-item-1",until="absent")
        shot("bag-keycode" if active else "bag-normal-keycode")
        search("荷物袋を検索","薬草")
        wait(id="inventory-bag-item-0")
        wait(id="inventory-bag-item-1",until="absent")
        shot("bag-name")
        search("荷物袋を検索","")
        wait(id="inventory-bag-item-1")
        if active:
            if not appears("inventory-member-0-item-0"):
                act("仲間の所有カード")
            wait(id="inventory-member-0-item-0")
            search("所有カードを検索","施錠")
            wait(id="inventory-member-0-item-0")
            shot("pocket-keycode")
            search("所有カードを検索","無関係")
            wait(id="inventory-member-0-item-0",until="absent")
            act("宿のカード置場")
            wait(id="inventory-storage-item-0")
            search("カード置場を検索","探索")
            wait(id="inventory-storage-item-0")
            shot("storage-keycode")
        act("宿へ戻る")
        wait("貼紙を見る")
    def opening(name):
        act(name,kind="ListItem")
        if args.narrow:
            act("詳細")
        time.sleep(1)
        act(id="ScenarioOrganizeMenu")
        time.sleep(.4)
        if not any(c["name"]=="マークを編集" for c in state()):
            req("focus",id="ScenarioOrganizeMenu");req("key",key="Space");time.sleep(.4)
    def close_flyout():
        req("key",key="Escape")
    try:
        req("resize",width=650 if args.narrow else 1300,height=600 if args.narrow else 900)
        act("スタート");act("キーコード検証の宿",kind="ListItem");act("入る");wait("貼紙を見る")
        if not args.editor_only:
            search_checks(False)
            if args.in_place and not args.baseline and not args.old_engine:
                act("荷物袋");wait(id="inventory-bag-item-0")
                search("荷物袋を検索","薬草")
                wait(id="inventory-bag-item-1",until="absent")
                def pad(action):
                    for _ in range(30):
                        try:
                            with padfile.open("a",encoding="utf8") as stream:stream.write(action+"\n")
                            break
                        except PermissionError:time.sleep(.05)
                    time.sleep(.4)
                def toggle_debug():
                    req("focus",id="inventory-bag-item-0")
                    time.sleep(.25)
                    pad("Menu")
                    wait(id="DebugModeToggle")
                    act(id="DebugModeToggle")
                    act("保存")
                    wait(id="DebugModeToggle",until="absent")
                    time.sleep(2) # settings continuation applies the operation mode
                toggle_debug()
                search("荷物袋を検索","解錠");wait(id="inventory-bag-item-0")
                shot("debug-keycode")
                # Read-only inventory refresh opens a separate engine process.
                # Give that response time to arrive before opening a new detail.
                time.sleep(2.0)
                act(id="inventory-bag-item-0")
                wait("カード性能",kind="Text",until="visible")
                shot("debug-refreshed-card")
                pad("Back");wait("カード性能",kind="Text",until="absent")
                toggle_debug()
                wait(id="inventory-bag-item-0")
                wait(id="inventory-bag-item-1",until="absent")
                # A keycode-only query would produce an empty list in normal
                # mode; this verifies the original name query was restored.
                shot("debug-query-restored")
                act(id="inventory-bag-item-0")
                wait("カード性能",kind="Text",until="absent")
                shot("normal-card-after-debug")
                pad("Back")
                act("宿へ戻る");wait("貼紙を見る")
            if not args.baseline:
                toggle()
                search_checks(not args.old_engine)
                toggle()
                search_checks(False)
        if not args.inventory_only:
            if not args.baseline: toggle()
            act("貼紙を見る")
            opening("Editor loose")
            if args.baseline:
                wait(id="ScenarioOpenEditor",until="absent")
                shot("editor-normal")
            elif args.unconfigured:
                wait(id="ScenarioOpenEditor",until="disabled")
                assert any(c["id"]=="ScenarioOpenEditor" and "未設定" in c["name"] for c in state())
                shot("editor-unconfigured")
            else:
                wait(id="ScenarioOpenEditor")
                shot("editor-ready")
                act(id="ScenarioOpenEditor")
                deadline=time.monotonic()+10
                while not received.exists() and time.monotonic()<deadline: time.sleep(.1)
                assert received.read_text(encoding="utf8").splitlines()==[str(loose)]
                assert (loose/"Summary.xml").read_bytes()==source_before
                if args.narrow:
                    act("一覧に戻る")
                opening("Editor packed")
                wait(id="ScenarioOpenEditor",until="disabled")
                assert any(c["id"]=="ScenarioOpenEditor" and "圧縮形式" in c["name"] for c in state())
                shot("editor-packed-disabled")
        assert save.read_bytes()==before
        print("PASS utility keycode search and editor",flush=True)
    finally:
        assert req("force-quit")["exited"];proc.wait(timeout=15)

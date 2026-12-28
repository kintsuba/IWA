"""Confirm an imported local scenario appears on the real IWA board and starts."""
import json
import os
from pathlib import Path
import subprocess
import sys
import uuid
from zipfile import ZipFile

root = Path(__file__).resolve().parents[1]
app, engine = (Path(arg).resolve() for arg in sys.argv[1:3])
run = root / "out" / ("scenario-import-board-" + uuid.uuid4().hex[:8])
inns = run / "Inns"
library = run / "Scenarios"
inns.mkdir(parents=True)
library.mkdir()
(run / "settings.json").write_text(json.dumps(dict(
    PlayMusic=False, PlayEffects=False, InnAutoSave=False, OpenLastInn=False,
    ShareDiscordActivity=False)), encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(
    format="reiwa-cardwirth-inn", version=7, name="取り込み検証宿",
    party=dict(money=0, backpack=[], members=[dict(name="冒険者", coupons={}, level=1)]),
    adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=1,
)), encoding="utf8")
source = run / "test.wsn"
with ZipFile(source, "w") as z:
    z.writestr("Summary.xml", '<Summary dataVersion="4"><Property><Name>取り込み検証作品</Name><StartAreaId>1</StartAreaId></Property></Summary>')
    z.writestr("Area/Area1.xml", '<Area><Property><Id>1</Id></Property><Events><Event><Ignitions><Number>1</Number></Ignitions><Contents><Talk type="Message"><Text>取り込み成功</Text><Contents><Talk type="Message" name="確認"><Text>確認完了</Text></Talk></Contents></Talk></Contents></Event></Events></Area>')
def call(command, **fields):
    response = subprocess.run([str(engine)], input=json.dumps(dict(version=1, command=command, **fields))+"\n",
                              encoding="utf8", capture_output=True, check=True, timeout=15)
    reply = json.loads(response.stdout)
    assert "result" in reply, reply
    return reply["result"]
preview = call("inspect_scenario_import", path=str(source))
call("import_scenario", path=str(source), destination_directory=str(library), source_revision=preview["source_revision"])
env = os.environ.copy()
env["CARDWIRTHRE_ENGINE"] = str(engine)
p = subprocess.Popen(["powershell.exe", "-NoProfile", "-File", str(root/"Inspect-IWA.ps1"),
                      "-Executable", str(app), "-InnDirectory", str(inns), "-ScenarioDirectory", str(library)],
                     stdin=subprocess.PIPE, stdout=subprocess.PIPE, encoding="utf8", env=env)
def ask(command, **fields):
    p.stdin.write(json.dumps(dict(command=command, **fields), ensure_ascii=False)+"\n")
    p.stdin.flush()
    reply = json.loads(p.stdout.readline())
    assert reply.get("ok"), reply
    return reply.get("result")
def click(name, typ="Button"):
    ask("wait", name=name, type=typ)
    ask("activate", name=name, type=typ)
try:
    ready = json.loads(p.stdout.readline())
    assert ready.get("ready"), ready
    ask("resize", width=1100, height=770)
    click("スタート")
    click("取り込み検証宿", "ListItem")
    click("入る")
    click("貼紙を見る")
    ask("wait", name="シナリオを追加", type="Button")
    click("取り込み検証作品", "ListItem")
    if any(c["name"] == "開く" and c["type"] == "Button" for c in ask("state")["controls"]):
        click("開く")
        click("取り込み検証作品", "ListItem")
    ask("wait", name="依頼を受ける", type="Button")
    board = ask("state", text=True)
    assert "取り込み検証作品" in json.dumps(board,ensure_ascii=False), board
    ask("screenshot", path=str(run/"board.png"))
    click("依頼を受ける")
    ask("wait", name="確認", type="Button")
    ask("screenshot", path=str(run/"scenario.png"))
    print("Imported scenario listed and playable in IWA", run, flush=True)
finally:
    try:
        result = ask("force-quit")
        print("force-quit", result, flush=True)
        assert result["exited"]
    finally:
        p.stdin.close()
        p.wait(timeout=15)

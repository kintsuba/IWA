"""Live guild regression: selection-only changes in compact view and explicit refresh.

The cache invalidation and late-response cases have deterministic offline coverage
in Test-AdventureGuild.ps1; this script checks the integrated WinUI layout/selection.
"""
import argparse
import json
import os
from pathlib import Path
import subprocess
import time
import uuid

p = argparse.ArgumentParser(description=__doc__)
p.add_argument("app", type=Path)
p.add_argument("--dark", action="store_true")
p.add_argument("--large-text", action="store_true")
args = p.parse_args()
app = args.app.resolve()
root = Path(__file__).resolve().parents[1]
scratch = root / "out" / ("guild-selection-" + uuid.uuid4().hex[:8])
inns = scratch / "Inns"
inns.mkdir(parents=True)
scenario = scratch / "Scenario"
scenario.mkdir()
(inns / "test.json").write_text(json.dumps(dict(
    format="reiwa-cardwirth-inn", version=7, name="ギルド確認の宿",
    party=dict(money=0, backpack=[], members=[dict(name="検証者", coupons={}, level=3)]),
    adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=1)), encoding="utf8")
(scratch / "settings.json").write_text(json.dumps(dict(
    PlayMusic=False, PlayEffects=False, InnAutoSave=False, OpenLastInn=False,
    ShareDiscordActivity=False, DarkMode=args.dark)), encoding="utf8")
fonts = scratch / "fonts.json"
fonts.write_text(json.dumps({
    role: {"scale": 1.5} for role in ("status", "input", "cardCaption", "body", "listDetail")
} if args.large_text else {}), encoding="utf8")
print("artifacts:", scratch, flush=True)

with subprocess.Popen(["powershell.exe", "-NoProfile", "-File", str(root / "Inspect-IWA.ps1"),
    "-Executable", str(app), "-InnDirectory", str(inns), "-ScenarioDirectory", str(scenario),
    "-FontSettings", str(fonts)], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True,
    encoding="utf8", cwd=root) as process:
    ready = json.loads(process.stdout.readline())
    assert ready["ready"], ready

    def req(command, **kw):
        process.stdin.write(json.dumps(dict(command=command, **kw)) + "\n")
        process.stdin.flush()
        response = json.loads(process.stdout.readline())
        assert response.get("ok"), (command, kw, response)
        return response["result"]

    def act(**query):
        req("wait", **query)
        req("activate", **query)

    def controls():
        return req("state", text=True, bounds=True)["controls"]

    def titles():
        return list(dict.fromkeys(c["name"] for c in controls()
                                  if c["type"] == "ListItem" and c["name"]))

    def shot(name):
        req("screenshot", path=str(scratch / (name + ".png")))

    def select_only(title):
        # ListViewItem may expose both Invoke and SelectionItem. Use the latter
        # explicitly, so this tests a selection change without opening the detail.
        command = r"""
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$window = [System.Windows.Automation.AutomationElement]::FromHandle(
    (Get-Process -Id ([int]$env:IWA_GUILD_TEST_PID)).MainWindowHandle)
$condition = [System.Windows.Automation.AndCondition]::new(
    [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $env:IWA_GUILD_TEST_TITLE),
    [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::ListItem))
$target = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
if (!$target) { throw 'Guild entry not found' }
$target.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
"""
        subprocess.run(["powershell.exe", "-NoProfile", "-Command", command], check=True,
                       env=dict(os.environ, IWA_GUILD_TEST_PID=str(ready["pid"]),
                                IWA_GUILD_TEST_TITLE=title))
        req("wait", name=title, type="ListItem")

    def detail(title, label):
        req("wait", id="GuildDetailTitle", name=title, until="visible")
        req("wait", name="紹介を読み込んでいます…", until="absent")
        assert not any(c["name"] == "紹介を読み込めませんでした。" for c in controls()), controls()
        shot(label)

    def wait_list():
        req("wait", name="一覧を更新", type="Button")
        deadline = time.monotonic() + 5
        while len(titles()) < 2 and time.monotonic() < deadline:
            time.sleep(.1)
        return titles()

    try:
        req("resize", width=650, height=540)
        act(name="スタート", type="Button")
        act(name="ギルド確認の宿", type="ListItem")
        act(name="入る", type="Button")
        act(name="冒険者のギルド", type="Button")
        items = wait_list()
        assert len(items) >= 2, ("Expected at least two visible Guild results", controls())
        first, second = items[:2]
        select_only(first)
        req("wait", id="GuildDetailTitle", until="absent")
        shot("compact-first-selected")

        # No detail has been opened in compact mode. The wide pane must still
        # show the currently selected work, rather than the empty placeholder.
        req("resize", width=1600, height=900)
        detail(first, "expanded-first-selected")
        req("focus", name=first, type="ListItem")
        req("resize", width=650, height=540)
        req("wait", name=second, type="ListItem")
        select_only(second)
        req("wait", id="GuildDetailTitle", until="absent")
        shot("compact-other-selected")

        # The previous wide detail must not reappear after selecting a different
        # work without opening that work in compact mode.
        req("resize", width=1600, height=900)
        detail(second, "expanded-other-selected")

        act(name="一覧を更新", type="Button")
        refreshed = wait_list()
        assert refreshed, controls()
        title = second if second in refreshed else refreshed[0]
        select_only(title)
        detail(title, "refreshed-detail")
        print("PASS guild compact/wide selection and successful refresh", flush=True)
    finally:
        assert req("force-quit")["exited"] is True

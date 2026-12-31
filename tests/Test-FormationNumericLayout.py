"""Check live numerical display updates and scaled formation pane minimums in IWA."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import time
import uuid

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("app", type=Path)
parser.add_argument("--large-text", action="store_true")
parser.add_argument("--narrow", action="store_true")
parser.add_argument("--layout-only", action="store_true", help="Check the 150% split on a baseline or fixed build")
args = parser.parse_args()
root = Path(__file__).resolve().parents[1]
run = root / "out" / ("formation-numeric-" + uuid.uuid4().hex[:8])
inns, scenarios = run / "Inns", run / "Scenario"
inns.mkdir(parents=True)
scenarios.mkdir()
padfile = run / "pad.txt"
padfile.touch()
(run / "settings.json").write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False,
    InnAutoSave=True, OpenLastInn=False, ShareDiscordActivity=False, HasFolderSettings=True,
    DarkMode=args.narrow, NumericDisplay=0)), encoding="utf8")
fonts = run / "fonts.json"
fonts.write_text(json.dumps({r: dict(scale=1.5) for r in
    ("heading", "input", "status", "button", "listDetail", "listItem", "tab", "body",
     "fieldLabel", "profileName", "profileDetail", "rosterName")}
    if args.large_text or args.layout_only else {}), encoding="utf8")
profile = dict(sex="男性", age="若者", aptitude="標準型", traits=[], portrait=None)
def adventurer(name, identifier, base):
    return dict(name=name, level=3, registration=dict(id=identifier, profile=profile),
        coupons={"公開称号": 1, "＿待機秘密" + str(identifier): -1},
        aptitudes=dict(physical=list(range(base, base+6)), mental=[-1,2,3,-4,5]))
(inns / "test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn", version=8,
    name="編成確認の宿", party=dict(money=0, backpack=[], members=[adventurer("仲間", 1, 1)]),
    adventurers=[adventurer("待機者甲", 2, 6), adventurer("待機者乙", 3, 12)],
    last_adventurer_id=3, shared_money=200), ensure_ascii=False), encoding="utf8")

with subprocess.Popen(["powershell.exe", "-NoProfile", "-File", str(root / "Inspect-IWA.ps1"),
    "-Executable", str(args.app.resolve()), "-InnDirectory", str(inns),
    "-ScenarioDirectory", str(scenarios), "-FontSettings", str(fonts)], stdin=subprocess.PIPE,
    stdout=subprocess.PIPE, encoding="utf8", cwd=root, env=dict(os.environ, IWA_PAD_TEST_INPUT=str(padfile))) as proc:
    ready = json.loads(proc.stdout.readline())
    assert ready["ready"], ready
    print("artifacts:", run, flush=True)

    def req(command, **kw):
        proc.stdin.write(json.dumps(dict(command=command, **kw)) + "\n")
        proc.stdin.flush()
        row = json.loads(proc.stdout.readline())
        assert row.get("ok"), (command, kw, row)
        return row.get("result")

    def wait(name=None, id=None, kind=None, until="visible"):
        req("wait", until=until, **{k:v for k,v in dict(name=name, id=id, type=kind).items() if v is not None})

    def act(name=None, id=None, kind=None):
        q = {k:v for k,v in dict(name=name, id=id, type=kind).items() if v is not None}
        req("wait", **q)
        req("activate", **q)
        time.sleep(.3)

    def controls():
        return req("state", text=True, bounds=True, scrolls=True)["controls"]

    def shot(label):
        time.sleep(.5)
        req("screenshot", path=str(run / (label + ".png")))

    def pad(action):
        for _ in range(30):
            try:
                with padfile.open("a", encoding="utf8") as stream:
                    stream.write(action + "\n")
                break
            except PermissionError:
                time.sleep(.05)
        else:
            raise AssertionError("pad input not available")
        time.sleep(.4)

    def select_waiting(identifier, open_profile=False):
        id = "roster-adventurer-" + str(identifier)
        act(id=id)
        if open_profile:
            req("focus", id=id)
            pad("Inspect")
            wait(id="FormationDetailBack")

    def select_mode(label):
        act("設定", kind="Button")
        act("一般", kind="ListItem")
        wanted = label == "デバッグ表示"
        if wanted != getattr(select_mode, "debug", False):
            act(id="DebugModeToggle")
            select_mode.debug = wanted
        if not wanted:
            act("画面", kind="ListItem")
            act("ゲーム内の数値表示", kind="ComboBox")
            act(label, kind="ListItem")
        act("保存", kind="Button")
        wait(id="DebugModeToggle", until="absent")
        time.sleep(.5)

    def reveal_inline(id=None, name=None):
        # Expanded values may extend below the independently scrolling profile,
        # especially at 150% text. Reveal via the same native scroll range.
        for percent in (None, 25, 50, 75, 100, 0):
            if percent is not None:
                try:
                    req("scroll", id="FormationProfileScroll", percent=percent)
                except AssertionError:
                    pass
                time.sleep(.3)
            if any(c["id"] == id if id is not None else c["name"] == name for c in controls()):
                return

    def numbers(expected, inline=True):
        if inline:
            reveal_inline(id="FormationNumericDetails")
            act(id="FormationNumericDetails")
            reveal_inline(name="器用度")
        # The underlying formation profile can still be in the accessibility
        # tree while its inspector overlays it. Select the inspector's own row,
        # not any numeric label/value anywhere in the window.
        deadline = time.monotonic() + 12
        while time.monotonic() < deadline:
            view = controls()
            if not inline:
                edge = next(c["bounds"]["x"] for c in view if c["id"] == "InspectorPrevious")
                view = [c for c in view if c.get("bounds",{}).get("x",-1)>=edge-2]
            labels = [c for c in view if c["name"]=="器用度" and c["type"]=="Text"]
            for label in labels:
                b=label["bounds"]
                if any(c["name"]==str(expected) and c["type"]=="Text" and c.get("bounds",{}).get("x",-1)>=b["x"]+b["width"]-2 and abs(c["bounds"]["y"]-b["y"])<=2 for c in view):
                    return
            time.sleep(.2)
        raise AssertionError((expected,view))

    def check_split():
        # At 150% text, the outer panes need 528/480 effective pixels.
        # The left list row is inset from its pane edges. Find the first
        # width at which both panes are visible (including around the boundary
        # where allocating 47% alone is too narrow).
        for width in range(1040, 1241, 10):
            req("resize", width=width, height=1000)
            time.sleep(.3)
            view = controls()
            left = next((c for c in view if c["id"]=="roster-adventurer-2" and c["type"]=="ListItem"), None)
            right_start = next((c for c in view if c["id"]=="FormationAdjustLevel"), None)
            right_end = next((c for c in view if c["id"]=="EditDescription"), None)
            if left and right_start and right_end and right_start["bounds"]["x"] > left["bounds"]["x"] + left["bounds"]["width"]:
                right_width = right_end["bounds"]["x"]+right_end["bounds"]["width"]-right_start["bounds"]["x"]
                shot("scaled-split-" + str(width))
                (run / "scaled-split.json").write_text(json.dumps(view, ensure_ascii=False), encoding="utf8")
                assert left["bounds"]["width"] >= 528-54-2, left
                assert right_width >= 480-54-2, (right_start,right_end)
                print("PASS scaled split:", width, left["bounds"]["width"], right_width, flush=True)
                return
        raise AssertionError("no valid two-pane layout near scaled minimum")

    try:
        req("resize", width=650 if args.narrow else 1450, height=1000)
        act("スタート", kind="Button")
        act("編成確認の宿", kind="ListItem")
        act("入る", kind="Button")
        act("パーティ編成", kind="Button")
        wait(id="roster-adventurer-2")
        if args.layout_only or args.large_text and not args.narrow:
            check_split()
        if not args.layout_only:
            req("resize", width=650 if args.narrow else 1450, height=1000)
            time.sleep(.5)
            select_waiting(2, args.narrow)
            wait(id="FormationNumericDetails", until="absent")
            shot("standard")
            # Do not re-enter the formation screen: the original inn record
            # was requested in standard mode and contains no numeric details.
            select_mode("数値表示")
            numbers(6)
            shot("numeric-first")
            if args.narrow:
                act(id="FormationDetailBack")
            select_waiting(3, args.narrow)
            numbers(12)
            shot("numeric-other")
            select_mode("デバッグ表示")
            numbers(12)
            shot("debug-other")
            if args.narrow:
                act(id="FormationDetailBack")
                req("resize", width=1450, height=1000)
                time.sleep(.5)
            # Right-click equivalent via the simulated gamepad; verify the
            # separate detail sheet also loads numbers on demand.
            req("focus", id="roster-adventurer-2")
            pad("Inspect")
            wait(id="InspectorClose")
            act(id="InspectorPersonTab3")
            numbers(6, inline=False)
            shot("inspector-numeric")
            act(id="InspectorClose")
            wait(id="InspectorClose", until="absent")
            select_mode("標準（数値を隠す）")
            wait(id="FormationNumericDetails", until="absent")
            assert not any(c["name"]=="器用度" or c["name"].startswith("＿待機秘密") for c in controls())
            shot("standard-restored")
            print("PASS live standard/numeric/debug transitions and waiting-adventurer inspector", flush=True)
    except Exception:
        try:
            shot("failure")
            (run / "failure.json").write_text(json.dumps(controls(), ensure_ascii=False), encoding="utf8")
        except Exception:
            pass
        raise
    finally:
        assert req("force-quit")["exited"]
        proc.wait(timeout=15)

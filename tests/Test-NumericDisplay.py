"""Run the numeric display mode transitions in an isolated real WinUI client."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
repo_args = [a for a in sys.argv[2:] if not a.startswith("--")]
re = Path(repo_args[0]).resolve() if repo_args else root.parent / "CardWirthRE"
skip_details = "--skip-details" in sys.argv
skip_physical = "--skip-physical" in sys.argv
sys.path.insert(0, str(re / "tests"))
from enemy_owned_cards import next_fixture

scratch = root / "out" / ("numeric-display-test-" + uuid.uuid4().hex[:8])
inns = scratch / "Inns"
inns.mkdir(parents=True)
scenario = scratch / "Scenario" / "数値表示確認"
next_fixture(scenario)
settings = scratch / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
                                    OpenLastInn=False, ShareDiscordActivity=False)), encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(
    format="reiwa-cardwirth-inn", version=7, name="数値確認の宿",
    party=dict(money=0, backpack=[], members=[
        dict(name="検証者", coupons={}, level=6,
             aptitudes=dict(physical=[6,7,8,9,10,11], mental=[-1,2,3,-4,5])),
        dict(name="仲間", coupons={}, level=6)]),
    adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=1,
)), encoding="utf8")

with subprocess.Popen(["powershell.exe", "-NoProfile", "-File", str(root / "Inspect-IWA.ps1"),
                       "-Executable", str(app), "-InnDirectory", str(inns), "-ScenarioDirectory", str(scenario.parent),
                       "-FontSettings", str(settings)], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                      text=True, encoding="utf8", cwd=root) as p:
    ready = json.loads(p.stdout.readline())
    assert ready["ready"], ready
    print("artifacts:", scratch, flush=True)

    def req(command, **kw):
        p.stdin.write(json.dumps(dict(command=command, **kw)) + "\n")
        p.stdin.flush()
        r = json.loads(p.stdout.readline())
        assert r.get("ok"), (command, kw, r)
        return r.get("result")

    def act(name=None, kind=None, id=None):
        query = {k: v for k, v in dict(name=name, type=kind, id=id).items() if v is not None}
        req("wait", **query)
        req("activate", **query)
        time.sleep(.3)

    def state():
        return req("state", text=True, bounds=True)

    def names():
        return [c["name"] for c in state()["controls"]]

    def shot(label):
        req("screenshot", path=str(scratch / (label + ".png")))

    def right(id):
        view = state()
        if id.startswith("BattleEnemy"):
            inspect_id = id.replace("BattleEnemy", "BattleEnemyInspect")
            if any(c.get("id") == inspect_id for c in view["controls"]):
                act(id=inspect_id)
                return
        card, = [c for c in view["controls"] if c["id"] == id]
        b = card["bounds"]
        try:
            req("right-click", x=round(b["x"] + b["width"]/2 - view["window"]["x"]),
                y=round(b["y"] + b["height"]/2 - view["window"]["y"]))
        except AssertionError:
            # A locked desktop may refuse pointer movement. Use the actual
            # WinUI keyboard context-menu shortcut on the test control.
            req("focus", id=id)
            req("key", key="F10", shift=True)
        time.sleep(.3)

    def set_mode(label):
        act("設定", "Button")
        if "--baseline-mode" in sys.argv:
            act("画面","ListItem")
            act("ゲーム内の数値表示","ComboBox");act(label,"ListItem")
        else:
            # Debug is an unsaved operating mode. The normal preference is
            # selected only after turning off debug in the settings draft.
            if "一般" not in [c["name"] for c in state()["controls"]]: raise AssertionError("settings absent")
            act("一般","ListItem")
            control=next(c for c in state()["controls"] if c.get("id")=="DebugModeToggle")
            wanted = label=="デバッグ表示"
            # The checked state is exposed as TogglePattern by CheckBox;
            # track the last requested mode in this running test.
            if wanted != getattr(set_mode,"debug",False):
                req("activate",id="DebugModeToggle")
                set_mode.debug=wanted
            if not wanted:
                act("画面","ListItem")
                act("ゲーム内の数値表示","ComboBox");act(label,"ListItem")
        act("保存","Button")
        req("wait", id="BattleStartRound")
        time.sleep(.6)

    try:
        req("resize", width=1100, height=760)
        act("スタート", "Button")
        act("数値確認の宿", "ListItem")
        act("入る", "Button")
        act("貼紙を見る", "Button")
        act("依頼を受ける", "Button")
        act("番兵と戦う", "Button")
        req("wait", id="BattleStartRound")
        assert "100/100" not in names(), names()
        shot("standard")
        set_mode("数値表示")
        assert names().count("100/100") == 2, names()
        shot("numeric")
        set_mode("デバッグ表示")
        assert names().count("100/100") == 4, names()
        shot("debug")
        req("resize", width=550, height=500)
        time.sleep(.7)  # Wait for the viewport/layout pass, not only the native window resize.
        shot("debug-narrow")
        req("resize", width=1100, height=760)
        time.sleep(.7)
        if not skip_details:
            if not skip_physical:
                right("BattleMember0")
                act(id="InspectorPersonTab3")
                assert "身体能力" in names() and "器用度" in names(), names()
                shot("person-details")
                act(id="InspectorClose")
            right("BattleEnemy1")
            req("wait", id="EnemyOwnedClose")
            shot("debug-owned")
            if not skip_physical:
                act(id="EnemyOwnedCard0")
                assert "カード性能" in names() or "効果の定義" in names(), names()
                shot("card-details")
                req("key", key="Escape")
                time.sleep(.3)
            act(id="EnemyOwnedClose")
        set_mode("数値表示")
        assert names().count("100/100") == 2, names()
        if not skip_details:
            assert not any(c["id"] == "BattleEnemyInspect1" for c in state()["controls"])
            if not skip_physical:
                right("BattleEnemy1")
                assert not any(c["id"] == "EnemyOwnedShelf" for c in state()["controls"])
                act(id="InspectorClose")
            right("BattleEnemy0")
            req("wait", id="EnemyOwnedClose")
            act(id="EnemyNumericDetails")
            assert "身体能力" in names()
            shot("exposed-enemy-details")
            act(id="InspectorClose")
        set_mode("標準（数値を隠す）")
        assert "100/100" not in names(), names()
        shot("standard-again")
        if not skip_details:
            assert not any(c["id"] == "BattleEnemyInspect1" for c in state()["controls"])
            if not skip_physical:
                right("BattleEnemy1")
                assert not any(c["id"] == "EnemyOwnedShelf" for c in state()["controls"])
        assert json.loads(settings.read_text(encoding="utf8"))["NumericDisplay"] == 0
        print("mode transitions, enemy disclosure, numerical HP" + (" (context menu skipped)" if skip_details else " and details") + " OK", flush=True)
    except Exception:
        try:
            (scratch / "failure-state.json").write_text(json.dumps(state(), ensure_ascii=False), encoding="utf8")
            shot("failure")
        except Exception:
            pass
        raise
    finally:
        reply = req("force-quit")
        assert reply["exited"] is True, reply

"""Exercise actual damage/heal overlays from NEXT event effects in an isolated UI."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import Image

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
re = Path(sys.argv[2]).resolve() if len(sys.argv) > 2 else root.parent / "CardWirthRE"
sys.path.insert(0, str(re / "tests"))
from coupon_roundtrip import write_summary, write_next_area, next_node, next_message
from next_combat_cards import effect, life_motion
from skill_roundtrip import next_menu

scratch = root / "out" / ("numeric-effects-test-" + uuid.uuid4().hex[:8])
inns = scratch / "Inns"
inns.mkdir(parents=True)
scenario = scratch / "Scenario" / "数値演出確認"
write_summary(scenario, 70000, "生命力の数値演出を確認します。")
write_next_area(scenario, next_node(0), [
    next_menu("ダメージテスト", effect(2, life_motion(1, 5), next_message("ダメージを受けました。"), visual=2), 150),
    next_menu("回復テスト", effect(2, life_motion(0, 5), next_message("回復しました。"), visual=1), 350),
])
settings = scratch / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
                                    OpenLastInn=False, ShareDiscordActivity=False, NumericDisplay=1)), encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(
    format="reiwa-cardwirth-inn", version=7, name="数値演出の宿",
    party=dict(money=0, backpack=[], members=[
        dict(name="検証者", coupons={}, level=6),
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

    def act(name, kind="Button"):
        req("wait", name=name, type=kind)
        req("activate", name=name, type=kind)
        time.sleep(.3)

    def capture(path, color):
        req("screenshot", path=str(path))
        with Image.open(path) as im:
            return sum(n for n, rgb in im.convert("RGB").getcolors(im.width*im.height) if rgb == color)

    def verify(label, name, color, expect):
        req("wait", name=name, type="Button")
        base = capture(scratch / f"{label}-before.png", color)
        req("activate", name=name, type="Button")
        seen = []
        # Capture immediately while the asynchronous UI action is handling the real engine event.
        for i in range(12):
            path = scratch / f"{label}-{i:02}.png"
            seen.append((capture(path, color), path))
        req("wait", name="OK", type="Button")
        settled = capture(scratch / f"{label}-settled.png", color)
        peak, path = max(seen)
        print(label, "before", base, "peak", peak, path, "settled", settled, flush=True)
        if expect:
            assert peak > base + 5 and settled < peak, (label, seen, settled)
        else:
            assert peak <= base + 5, (label, seen, settled)
        act("OK")

    try:
        req("resize", width=1100, height=760)
        act("スタート")
        req("wait", name="数値演出の宿", type="ListItem")
        req("activate", name="数値演出の宿", type="ListItem")
        act("入る")
        act("貼紙を見る")
        act("依頼を受ける")
        verify("damage", "ダメージテスト", (255,194,157), True)
        verify("heal", "回復テスト", (185,255,179), True)
        act("設定")
        act("画面", "ListItem")
        act("ゲーム内の数値表示", "ComboBox")
        act("標準（数値を隠す）", "ListItem")
        act("保存")
        verify("standard-damage", "ダメージテスト", (255,194,157), False)
        verify("standard-heal", "回復テスト", (185,255,179), False)
        print("damage and recovery transient overlay verified, standard suppresses both", flush=True)
    finally:
        reply = req("force-quit")
        assert reply["exited"] is True, reply

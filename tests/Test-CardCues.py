"""Verify actual ordered card-use/result cues with the isolated IWA inspector."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import Image

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
re_args = [a for a in sys.argv[2:] if not a.startswith("--")]
re = Path(re_args[0]).resolve() if re_args else root.parent / "CardWirthRE"
narrow = "--narrow" in sys.argv
sys.path.insert(0, str(re / "tests"))
from card_visual_cues import make_fixture

scratch = root / "out" / ("card-cues-" + ("narrow-" if narrow else "") + uuid.uuid4().hex[:8])
inns = scratch / "Inns"
inns.mkdir(parents=True)
scenario = make_fixture(scratch / "Scenario" / "probe.wsn", battle=True, name="戦闘演出確認", dialogue=True)
settings = scratch / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
                                    OpenLastInn=False, ShareDiscordActivity=False, NumericDisplay=0)), encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn", version=7,
    name="演出確認の宿", party=dict(money=0, backpack=[], members=[dict(name="検証者", coupons={}, level=10)]),
    adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=1)), encoding="utf8")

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
        query = {k: v for k,v in dict(name=name, type=kind, id=id).items() if v is not None}
        req("wait", **query)
        req("activate", **query)
        time.sleep(.25)

    def shot(name):
        path = scratch / (name+".png")
        req("screenshot", path=str(path))
        return path

    def markers(path, rgb, box=None, tolerance=0):
        with Image.open(path) as image:
            cropped = image.crop(box) if box else image
            return sum(count for count, color in cropped.convert("RGB").getcolors(cropped.width*cropped.height) if all(abs(a-b) <= tolerance for a,b in zip(color,rgb)))

    def card_box(view, id):
        b, = [c["bounds"] for c in view["controls"] if c.get("id") == id]
        win = view["window"]
        x, y = b["x"]-win["x"], b["y"]-win["y"]
        return tuple(round(v) for v in (x,y,x+b["width"],y+b["height"]))

    def state():
        return req("state", text=True, bounds=True)

    def choose_card(label):
        cards = [c for c in state()["controls"] if c.get("id", "").startswith("BattleCard") and label in c.get("name", "")]
        assert len(cards) == 1, cards
        act(id=cards[0]["id"])

    def capture_while(action_id, tag, n=12):
        req("wait", id=action_id)
        req("activate", id=action_id)
        return [shot(f"{tag}-{i:02}") for i in range(n)]

    try:
        req("resize", width=650 if narrow else 1100, height=540 if narrow else 760)
        act("スタート", "Button")
        act("演出確認の宿", "ListItem")
        act("入る", "Button")
        act("貼紙を見る", "Button")
        act("依頼を受ける", "Button")
        req("wait", id="BattleStartRound")
        baseline = shot("battle-ready")
        actor_box = card_box(state(), "BattleMember0")
        choose_card("Damage all")
        # All-range card needs no single target.
        starts = capture_while("BattleStartRound", "use", 16)
        magenta = (217,31,187)
        used = max((markers(p,magenta,actor_box), p) for p in starts)
        print("exact used-art cue pixels", used, flush=True)
        assert used[0] > markers(baseline,magenta,actor_box) + 3, used
        req("wait", name="OK", type="Button")
        shot("message")
        preceding = state()
        boxes = [card_box(preceding, f"BattleEnemy{i}") for i in (0,1)]
        def center_box(b):
            x,y,w,h = b[0],b[1],b[2]-b[0],b[3]-b[1]
            return tuple(round(v) for v in (x+w*.20, y+h*.29, x+w*.80, y+h*.76))
        boxes = [center_box(b) for b in boxes]
        req("activate", name="OK", type="Button")
        hits = []
        until = time.monotonic() + 1.35
        while time.monotonic() < until and len(hits) < 70:
            hits.append(shot(f"hit-{len(hits):02}"))
            time.sleep(.015)
        req("wait", id="BattleStartRound")
        time.sleep(.3)
        settled = shot("settled")
        color = (255,194,157)
        def score(path, box):
            # Impact particles use the warm damage color with no result chip.
            return markers(path,color,box,tolerance=12) if markers(path,(210,209,203),box,tolerance=20) > 100 else 0
        for box in boxes:
            peak = max((score(p,box), p) for p in hits)
            print("target damage cue pixels", peak, "settled", score(settled,box), flush=True)
            assert peak[0] > score(settled,box) + 3, peak
            # The underlying card must be visible; the label must not float on
            # top of the dismissed dialogue panel.
            assert markers(peak[1],(210,209,203),box,tolerance=20) > 100, peak
        final_state = state()
        for i in (0, 1):
            x, y, right, bottom = card_box(final_state, f"BattleEnemy{i}")
            w, h = right - x, bottom - y
            name_band = (x + 2, y + 2, right - 2, y + round(h * .24))
            center = center_box((x, y, right, bottom))
            # An unexposed injured enemy gets a full lime bar, never a name stripe.
            bar = (x + 3, bottom - 20, right - 3, bottom - 3)
            assert markers(settled, (140,167,73), bar, tolerance=28) > 25, bar
            assert markers(settled, (140,167,73), name_band, tolerance=28) < 10, name_band
            assert markers(settled, (140,167,73), center, tolerance=28) < 10, center
            assert markers(settled, (210,209,203), center, tolerance=20) > 100, center
        assert not any(c.get("id") in ("CardUseCue", "CardResultCue") for c in final_state["controls"])
        req("wait", id="CompactBattleLog")
        act(id="CompactBattleLog")
        req("wait", id="AdventureLogDialog")
        log = state()
        assert "ダメージ" in json.dumps(log, ensure_ascii=False), log
        shot("history")
        # Pointer injection needs an interactive Windows desktop. The normal
        # isolated inspector regression does not depend on foreground access.
        if "--interactive-skip" in sys.argv:
            # Skip a second round after acknowledging its card event. The engine
            # has already resolved the ordered effects, so none may be lost from history.
            act(name="閉じる", kind="Button")
            req("wait", id="BattleStartRound")
            choose_card("Damage all")
            req("activate", id="BattleStartRound")
            req("wait", name="OK", type="Button")
            req("activate", name="OK", type="Button")
            time.sleep(.05)
            req("left-click", x=30, y=220)
            req("wait", id="BattleStartRound")
            assert not any(c.get("id") in ("CardUseCue", "CardResultCue") for c in state()["controls"])
            act(id="CompactBattleLog")
            req("wait", id="AdventureLogDialog")
            history = json.dumps(state(),ensure_ascii=False)
            assert "2R" in history and "ダメージ" in history, history
            shot("skipped-history")
            print("actual battle playback, particles, compact log, full history, skip and cleanup verified", flush=True)
        else:
            print("actual battle playback, particles, compact log, full history and cleanup verified", flush=True)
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

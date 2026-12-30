"""Keep authored stage geometry stable while making more room for fighters."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
auto = "--auto" in sys.argv
dark = "--dark" in sys.argv
full_party = "--full-party" in sys.argv
large_text = "--large-text" in sys.argv
enemy_theme = "--enemy-theme" in sys.argv
portrait_dir = Path(sys.argv[sys.argv.index("--portraits") + 1]) if "--portraits" in sys.argv else None
sys.path.insert(0, str(root.parent / "CardWirthRE" / "tests"))
from coupon_roundtrip import next_text
from enemy_owned_cards import next_fixture

scratch = root / "out" / ("battle-layout-" + ("auto-" if auto else "authored-") + uuid.uuid4().hex[:8])
inns = scratch / "Inns"
inns.mkdir(parents=True)
scenario = scratch / "Scenario" / "戦闘配置確認"
next_fixture(scenario)
if auto:
    battle_file = scenario / "Battle1.wid"
    data = bytearray(battle_file.read_bytes())
    prefix = b"\xff\7" + next_text("暴露状態の確認") + b"\1\0"
    assert data.startswith(prefix) and data[len(prefix)] == 1
    data[len(prefix)] = 0
    battle_file.write_bytes(data)
settings = scratch / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
                                    OpenLastInn=False, ShareDiscordActivity=False, DarkMode=dark, NumericDisplay=1,
                                    **({role: {"scale": 1.5} for role in ("status", "input", "cardCaption", "body", "listDetail")} if large_text else {}))), encoding="utf8")
party = [dict(name="検証者", coupons={}, level=6, aptitudes=dict(physical=[6,7,8,9,10,11], mental=[-1,2,3,-4,5])),
         dict(name="仲間", coupons={}, level=6)]
if full_party:
    party.extend(dict(name=f"仲間{i}", coupons={}, level=6) for i in range(2, 6))
if portrait_dir:
    # Local optional comparison art; never extract or modify a real inn.
    from PIL import Image
    from io import BytesIO
    for i, member in enumerate(party, 1):
        p = Image.open(portrait_dir / f"alpha-{i}.png").convert("RGBA")
        p.putdata([(r,g,b,0 if r>=235 and b>=235 and g<=20 else a) for r,g,b,a in p.getdata()])
        b = BytesIO()
        p.save(b, format="PNG")
        member["source_profile"] = dict(portraits=[list(b.getvalue())])
(inns / "test.json").write_text(json.dumps(dict(
    format="reiwa-cardwirth-inn", version=7, name="戦闘配置の宿",
    party=dict(money=0, backpack=[], members=party), adventurers=[], gossips=[], completion_stamps=[],
    last_adventurer_id=1,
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
        time.sleep(.4)

    def bounds(view, id):
        matches = [c["bounds"] for c in view["controls"] if c["id"] == id and "bounds" in c]
        assert len(matches) == 1, (id, matches)
        b = matches[0]
        return [round(b["x"]-view["window"]["x"]), round(b["y"]-view["window"]["y"]),
                round(b["width"]), round(b["height"])]

    def shot(label):
        # UI Automation state and the capture both follow a settled layout.
        time.sleep(.8)
        view = req("state", text=True, bounds=True)
        req("screenshot", path=str(scratch / (label + ".png")))
        result = {i: bounds(view, i) for i in ("BattleEnemy0", "BattleMember0", "BattleRoundToggle", "BattleCard0")}
        # Both automatic and authored layouts attach the action to the card,
        # while keeping reserved arrow lanes below it.
        for slot in range(len(party)):
            card = bounds(view, f"BattleMember{slot}")
            intent = bounds(view, f"BattleIntent{slot}")
            gap = intent[1] - (card[1] + card[3])
            assert -1 <= gap <= 15, (label,slot,gap,card,intent)
            assert abs(intent[0]+intent[2]/2-card[0]-card[2]/2)<=3, (card,intent)
        if any(c["id"] == "BattleRoundLabel" for c in view["controls"]):
            result["BattleRoundLabel"] = bounds(view, "BattleRoundLabel")
        result["window"] = [view["window"]["width"], view["window"]["height"]]
        result["hand_count"] = sum(c["id"].startswith("BattleCard") and c["id"][10:].isdigit()
                                   for c in view["controls"] if c.get("id"))
        (scratch / (label+".json")).write_text(json.dumps(result, ensure_ascii=False), encoding="utf8")
        print(label, result, flush=True)
        return result

    def check_enemy_theme(label):
        before = req("state", text=True, bounds=True)
        act(id="BattleEnemyInspect0")
        req("wait", id="EnemyOwnedShelf")
        view = req("state", text=True, bounds=True)
        heading = next(c for c in view["controls"] if c["id"] == "EnemyOwnedShelf")
        assert "閲覧のみ" in heading["name"], heading
        owned = bounds(view, "EnemyOwnedCard0")
        hand = bounds(before, "BattleCard0")
        assert abs(owned[2] - hand[2]) <= 2 and abs(owned[3] - hand[3]) <= 2, (owned, hand)
        path = scratch / (label + "-enemy-owned.png")
        req("screenshot", path=str(path))
        from PIL import Image
        x, y, w, h = bounds(view, "EnemyOwnedShelf")
        with Image.open(path) as image:
            rgb = image.convert("RGB").getpixel((x-3, y+2))
            assert (sum(rgb)/3 < 100 if dark else sum(rgb)/3 > 155), (rgb, dark)
            # At least some glyph pixels contrast against the themed shelf.
            levels = [sum(pixel)/3 for pixel in image.convert("RGB").crop((x, y, x+w, y+h)).getdata()]
            assert (max(levels) > 180 if dark else min(levels) < 100), (min(levels), max(levels), dark)
        act(id="EnemyNumericDetails")
        req("wait", id="InspectorClose")
        req("screenshot", path=str(scratch / (label + "-person.png")))
        act(id="InspectorClose")
        req("wait", id="InspectorClose", until="absent")
        act(id="BattleEnemyInspect3")
        req("wait", id="EnemyOwnedShelf")
        view = req("state", text=True, bounds=True)
        assert any(c["name"] == "所有カードはありません。" for c in view["controls"]), view
        req("screenshot", path=str(scratch / (label + "-enemy-empty.png")))
        act(id="EnemyOwnedClose")
        after = req("state", text=True, bounds=True)
        assert bounds(before, "BattleRoundToggle") == bounds(after, "BattleRoundToggle")
        assert bounds(before, "BattleCard0") == bounds(after, "BattleCard0")
        assert not any(c["id"] == "EnemyOwnedShelf" for c in after["controls"])
        print(label, "enemy owned shelf theme and restored hand verified", rgb, flush=True)

    def same_fighters(a, b):
        for i in ("BattleEnemy0", "BattleMember0"):
            assert all(abs(v-w) <= 2 for v,w in zip(a[i], b[i])), (a, b)

    def stage(a):
        s = a["BattleMember0"][2] / 95
        return [a["BattleMember0"][0]-9*s, a["BattleMember0"][1]-285*s, 632*s, 420*s]

    try:
        req("resize", width=1100, height=760)
        act("スタート", "Button")
        act("戦闘配置の宿", "ListItem")
        act("入る", "Button")
        act("貼紙を見る", "Button")
        act("依頼を受ける", "Button")
        act("番兵と戦う", "Button")
        req("wait", id="BattleStartRound")
        normal = shot("normal")
        if enemy_theme: check_enemy_theme("normal")
        from PIL import Image
        with Image.open(scratch / "normal.png") as image:
            label = normal["BattleRoundLabel"]; toggle = normal["BattleRoundToggle"]
            rgb = image.convert("RGB").getpixel((label[0]-6, toggle[1]+4))
            assert (sum(rgb)/3 < 100 if dark else sum(rgb)/3 > 155), (rgb, dark)
        # Keep the card independent of window-edge chrome and give the two text
        # lines balanced top/bottom space. The collapse button spans the badge.
        assert normal["BattleRoundLabel"][0] >= 24 and normal["BattleRoundToggle"][1] >= 35, normal
        if not auto and not large_text:
            assert normal["BattleMember0"][2] >= 90, normal
        # A disabled escape card can be absent from UI Automation even though drawn.
        assert normal["hand_count"] >= 6, normal
        act(id="BattleRoundToggle")
        collapsed = shot("collapsed")
        same_fighters(normal, collapsed)
        act(id="BattleRoundToggle")
        same_fighters(normal, shot("expanded"))
        req("resize", width=650, height=540)
        narrow = shot("narrow")
        if enemy_theme:
            check_enemy_theme("narrow")
            # The theme-only check exercises the changed overlay at both sizes.
            sys.exit(0)
        assert narrow["BattleCard0"][2] <= 72, narrow
        assert abs(narrow["BattleCard0"][3] / narrow["BattleCard0"][2] - 110/80) < .04, narrow
        assert abs(narrow["BattleMember0"][3] / narrow["BattleMember0"][2] - 130/95) < .04, narrow
        if not auto:
            # The badge is in front of the stage, not in its own reserved row.
            assert narrow["BattleRoundToggle"][1] + narrow["BattleRoundToggle"][3] > stage(narrow)[1] + 20, narrow
            if not large_text:
                assert narrow["BattleMember0"][2] >= 60, narrow
        act(id="BattleRoundToggle")
        same_fighters(narrow, shot("narrow-collapsed"))
        act(id="BattleRoundToggle")
        same_fighters(narrow, shot("narrow-expanded"))
        req("resize", width=550, height=500)
        extreme = shot("extreme")
        assert extreme["BattleCard0"][2] <= 72, extreme
        if not auto:
            assert extreme["BattleRoundToggle"][1] + extreme["BattleRoundToggle"][3] > stage(extreme)[1] + 20, extreme
        req("resize", width=1600, height=900)
        wide = shot("wide")
        # The caption keeps its small viewport inset even beyond TableWidth.
        assert wide["BattleRoundLabel"][0] <= normal["BattleRoundLabel"][0] + 2, (normal, wide)
        act(id="BattleRoundToggle")
        wide_collapsed = shot("wide-collapsed")
        assert abs(wide_collapsed["BattleRoundToggle"][0] - collapsed["BattleRoundToggle"][0]) <= 2, (collapsed, wide_collapsed)
        same_fighters(wide, wide_collapsed)
        act(id="BattleRoundToggle")
        same_fighters(wide, shot("wide-expanded"))
        if "--responsive" in sys.argv:
            for w,h in [(960,540),(1280,720),(720,1200),(1920,1080),(2560,1080),(3840,2160)]:
                req("resize", width=w, height=h)
                measured=shot(f"responsive-{w}x{h}")
                card=measured["BattleCard0"]
                assert abs(card[3]/card[2]-110/80)<.04, measured
                assert measured["hand_count"]>=6, measured
        req("resize", width=1100, height=760)
        same_fighters(normal, shot("normal-again"))
        # In authored placement the combat report lives outside the stage,
        # so its appearance after round one cannot displace the stage.
        if not auto:
            act(id="BattleStartRound")
            req("wait", id="BattleStartRound")
            report = shot("after-round")
            same_fighters(normal, report)
        print("battle layout verified", flush=True)
    except Exception:
        try:
            req("screenshot", path=str(scratch / "failure.png"))
            (scratch / "failure-state.json").write_text(json.dumps(req("state", text=True, bounds=True), ensure_ascii=False), encoding="utf8")
        except Exception:
            pass
        raise
    finally:
        assert req("force-quit")["exited"] is True

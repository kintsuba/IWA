"""Real IWA field card health display, with isolated NEXT scenario and inn."""
import json, subprocess, sys, time, uuid
from pathlib import Path
from PIL import Image
app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
re = root.parent / "CardWirthRE"
sys.path.insert(0, str(re / "tests"))
from coupon_roundtrip import write_summary, write_next_area, next_node, next_message, next_text, compact
from next_combat_cards import effect, life_motion
from dialogue import number
from skill_roundtrip import next_menu
scratch = root / "out" / ("field-health-ui-" + uuid.uuid4().hex[:8])
inns = scratch / "Inns"
inns.mkdir(parents=True)
scenario = scratch / "Scenario" / "冒険中の状態確認"
write_summary(scenario, 70000, "探索中でも状態が反映されることを確認。")
ko = next_node(12, children=[
    next_node(0, "○", [effect(0, life_motion(1,500), next_message("選んだ仲間が意識不明です。"), visual=2)]),
    next_message("キャンセルしました。", name="×")], payload=b"\0\0")
def change_reverse(op, scope, message):
    return next_node(op, children=[next_message(message)],
                     payload=next_text("：Ｒ") + compact(0) + bytes([scope, 0]))
reverse = next_node(12, children=[
    next_node(0, "○", [change_reverse(32, 0, "選んだ仲間を裏返しました。")]),
    next_message("キャンセルしました。", name="×")], payload=b"\0\0")
vanish = next_node(12, children=[
    next_node(0, "○", [effect(0, bytes([6,8,7,0,0,0,0,0]), next_message("選んだ仲間を消去しました。"), visual=1)]),
    next_message("キャンセルしました。", name="×")], payload=b"\0\0")
write_next_area(scenario, next_node(0), [
    next_menu("ダメージ", effect(2,life_motion(1,5),next_message("全員が負傷しました。"),visual=2), 70),
    next_menu("意識不明", ko, 190),
    next_menu("全回復", effect(2,life_motion(0,0,2),next_message("全回復しました。"),visual=1), 310),
    next_menu("裏返す", reverse, 430),
    next_menu("表に戻す", change_reverse(39, 2, "裏返しを解除しました。"), 550),
    next_menu("消去", vanish, 70, y=250),
    next_menu("呪縛", effect(2, bytes([4,8,4,0,0,0,0,0]) + number(30),
                            next_message("呪縛状態になりました。")), 190, y=250),
    next_menu("呪縛解除", effect(2, bytes([4,8,4,0,0,0,0,1]) + number(0),
                              next_message("呪縛状態を解除しました。")), 310, y=250),
])
settings = scratch / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
    OpenLastInn=False, ShareDiscordActivity=False, NumericDisplay=0)), encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(
    format="reiwa-cardwirth-inn", version=7, name="状態確認の宿",
    party=dict(money=0, backpack=[], members=[dict(name="検証者",coupons={},level=2),
        dict(name="仲間",coupons={},level=2)]),
    adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding="utf8")
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),
    "-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario.parent),
    "-FontSettings",str(settings)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root) as p:
    ready=json.loads(p.stdout.readline()); assert ready["ready"],ready
    print("artifacts:",scratch,flush=True)
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline());assert r.get("ok"),(command,kw,r);return r.get("result")
    def act(name,kind="Button"):
        req("wait",name=name,type=kind);req("activate",name=name,type=kind);time.sleep(.5)
    def state(): return req("state",text=True,bounds=True)
    def shot(label):
        path=scratch/(label+".png");req("screenshot",path=str(path))
        (scratch/(label+".json")).write_text(json.dumps(state(),ensure_ascii=False),encoding="utf8")
        return path
    def numbers():
        import re
        return [c["name"] for c in state()["controls"] if re.fullmatch(r"(?:HP )?\d+/\d+",c["name"])]
    def pixels(path, color):
        with Image.open(path) as im:
            return sum(n for n,rgb in im.convert("RGB").getcolors(im.width*im.height) if all(abs(a-b)<=12 for a,b in zip(rgb,color)))
    def gauge_full(path): return pixels(path, (73,211,72))
    def gauge_injured(path): return sum(pixels(path, c) for c in [(106,201,68), (166,207,58), (245,215,55)])
    def status_ink(path):
        # Scaled strokes are antialiased on the adventure stage.
        return pixels(path, (255,228,184))
    def mode(label):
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
            if wanted != getattr(mode,"debug",False):
                req("activate",id="DebugModeToggle")
                mode.debug=wanted
            if not wanted:
                act("画面","ListItem")
                act("ゲーム内の数値表示","ComboBox");act(label,"ListItem")
        act("保存","Button")
        time.sleep(.8)

    def choose_first():
        req("wait", id="AdventureChoice-0")
        req("activate", id="AdventureChoice-0")
    def message():
        req("wait",name="OK",type="Button");time.sleep(.5)
    try:
        req("resize",width=1100,height=760)
        act("スタート");act("状態確認の宿","ListItem");act("入る");act("貼紙を見る");act("依頼を受ける")
        req("wait",name="ダメージ",type="Button")
        base=shot("standard-healthy");assert not numbers(),numbers()
        assert gauge_full(base)>0,base
        def card_bounds():
            # Party cards are focusable buttons. Match their stable slot IDs.
            cards = {}
            for c in state()["controls"]:
                if c.get("name") in ("検証者", "仲間") and c["id"].startswith("AdventurePartyMember") and c.get("bounds"):
                    b = c["bounds"]
                    cards[c["name"]] = (b["x"], b["y"], b["width"], b["height"])
            return cards
        initial = card_bounds()
        assert len(initial) == 2, initial
        def same_cards(*hidden):
            current = card_bounds()
            assert set(current) == set(initial) - set(hidden), (initial,current)
            for key, b in current.items():
                assert all(abs(x-y) <= 1 for x,y in zip(b,initial[key])), (initial,current)
        act("呪縛");message();act("OK");bound=shot("standard-bound");same_cards()
        assert status_ink(bound) > status_ink(base), (status_ink(bound),status_ink(base))
        act("呪縛解除");message();act("OK");unbound=shot("standard-unbound");same_cards()
        assert status_ink(unbound) == status_ink(base), (status_ink(unbound),status_ink(base))
        if "--status-only" in sys.argv:
            print("field condition icon appeared and cleared",flush=True)
            sys.exit(0)
        act("ダメージ");message();damaged=shot("standard-injured-dialogue");assert not numbers(),numbers()
        assert gauge_full(damaged)<gauge_full(base) and gauge_injured(damaged)>0,(gauge_full(damaged),gauge_full(base),gauge_injured(damaged))
        act("OK");same_cards();mode("数値表示");shot("numeric-injured");same_cards()
        assert any(x.split("/")[0].replace("HP ","").isdigit() and 0<int(x.split("/")[0].replace("HP ",""))<24 for x in numbers()),numbers()
        act("意識不明")
        # Member selection cards have the party member names; invoke via actual button.
        choose_first();message();shot("numeric-ko-dialogue")
        assert any("0/24" in x for x in numbers()) and any(x.split("/")[0].replace("HP ","").isdigit() and 0<int(x.split("/")[0].replace("HP ",""))<=24 for x in numbers()),numbers()
        act("OK");shot("numeric-ko-area");same_cards()
        mode("標準（数値を隠す）");shot("standard-ko");assert not numbers(),numbers()
        mode("デバッグ表示");shot("debug-ko");same_cards();assert any("0/24" in x for x in numbers()),numbers()
        act("全回復");message();shot("debug-healed-dialogue")
        assert any("24/24" in x for x in numbers()) and not any("0/24" in x for x in numbers()),numbers()
        act("OK");mode("標準（数値を隠す）");healed=shot("standard-healed")
        assert not numbers() and abs(gauge_full(healed)-gauge_full(base)) < max(20,gauge_full(base)*0.03),(numbers(),gauge_full(base),gauge_full(healed))
        same_cards()
        # Repeated updates must restore exactly one bar and the original
        # geometry, and turning over one card must hide it even in debug.
        mode("デバッグ表示");same_cards()
        before_reverse = sum("24/24" in x for x in numbers())
        assert before_reverse >= 2, numbers()
        act("裏返す");choose_first();message();shot("debug-reversed-dialogue")
        assert 0 < sum("24/24" in x for x in numbers()) < before_reverse, numbers()
        act("OK");same_cards("検証者")
        mode("標準（数値を隠す）");same_cards("検証者");assert not numbers(),numbers()
        act("表に戻す");message();act("OK");same_cards()
        restored=shot("standard-restored")
        assert abs(gauge_full(restored)-gauge_full(base)) < max(20,gauge_full(base)*0.03)
        req("resize",width=550,height=500);time.sleep(.7);shot("standard-healed-narrow")
        narrow=card_bounds()
        assert len(narrow) == 2 and narrow["検証者"][0] < narrow["仲間"][0], narrow
        req("resize",width=1100,height=760);time.sleep(.7);same_cards()
        mode("デバッグ表示");act("消去");choose_first();message();shot("debug-vanished-dialogue")
        assert 0 < sum("24/24" in x for x in numbers()) < before_reverse, numbers()
        act("OK");same_cards("検証者");shot("debug-vanished-area")
        print("field persistent health, KO, healing, mode refresh, reversal, vanished slot, stable geometry, narrow display passed",flush=True)
    except Exception:
        try:shot("failure")
        except Exception:pass
        raise
    finally:
        reply=req("force-quit");assert reply["exited"] is True,reply

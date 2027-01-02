"""Drive the gamepad router with abstract button presses in isolated test inns.

The development-only fixture uses the same screen dispatch as WGI. UIA is
used only for setup, assertions and captures, never to emulate a pad action.
"""
import argparse
import base64
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import uuid
from InnBalanceAlignment import check_balance_alignment
from GamepadBoardAlignment import check_board_prompts
from GamepadBattleAlignment import check_battle_prompts

parser = argparse.ArgumentParser()
parser.add_argument("app", type=Path)
parser.add_argument("--case", choices=("balance", "flow", "battle", "inventory", "formation", "inn", "level", "board", "defeat", "start-error"), default="flow")
parser.add_argument("--narrow", action="store_true")
parser.add_argument("--member-count", type=int, choices=(1,2,6), default=2)
parser.add_argument("--prebattle-only", action="store_true")
parser.add_argument("--description-check", action="store_true", help="Check the read-only description in the inn and adventure inspector.")
parser.add_argument("--portrait-click-message", action="store_true")
parser.add_argument("--formation-review", action="store_true", help="Check edit dialog pad actions and formation inspector focus restoration.")
args = parser.parse_args()
if args.formation_review and not args.description_check: parser.error("--formation-review requires --description-check")
if args.description_check and (args.case != "battle" or args.member_count < 2): parser.error("--description-check requires --case battle and at least two members")
root = Path(__file__).resolve().parents[1]
run = root / "out" / ("gamepad-screen-" + args.case + "-" + uuid.uuid4().hex[:8])
inns = run / "Inns"
inns.mkdir(parents=True)
scenarios = run / "Scenario"
scenarios.mkdir()
script = run / "pad.txt"
script.touch()
members = [dict(name=f"冒険者{i}", level=6, coupons={}) for i in range(1,(args.member_count if args.case in ("inn","battle") else 2)+1)]
if args.case == "inn":
    for member, level in zip(members, (3, 10, 4, 8, 7, 2)):
        member["level"] = level
if args.case == "level":
    members[0].update(level=3, coupons={"＠レベル原点":5, "＠ＥＰ":30})
if args.description_check:
    traits = ["秀麗", "誠実", "勤勉", "冷静沈着"]
    generated = "　"*8 + "知将型\n\n" + ("秀麗" + "　"*5 + "誠実" + "　"*5 + "勤勉\n冷静沈着")
    for index in range(2):
        members[index]["registration"] = dict(id=index+2, profile=dict(sex="男性", age="若者", aptitude="知将型", traits=traits, portrait=None))
        members[index]["source_profile"] = dict(description=generated if index == 0 else generated + "\n自由記述を残す。")
waiting = [dict(name="待機者", level=2, coupons={}, registration=dict(
    id=1, profile=dict(sex="女性", age="老人", aptitude="豪傑型", traits=["誠実"], portrait=None)))]
if args.case == "level":
    waiting[0]["coupons"] = {"＠レベル原点":4}
inn = dict(format="reiwa-cardwirth-inn", version=8, name="検証の宿",
    party=dict(money=123 if args.case in ("inn","balance") else 0, backpack=[], members=members), adventurers=waiting,
    shared_money=4321 if args.case in ("inn","balance") else 0,
    gossips=[], completion_stamps=[], last_adventurer_id=len(members)+(1 if args.description_check else 0))
if args.case == "inventory":
    data = base64.b64decode("AwAAAAAHAAAAlduKx5byAEKcAAABAAAAAAAAAAABAAAAAAACBAIAAAAAAAEAAAAACAQAAAAAAAIAAAAAAAAAAAAAAAAAAAAACQAAAIFpgsiCtYFqAAkAAACBaYLIgrWBagABAAAAAAEAAAAAAQAAAAABAAAAAAEAAAAAAAEAAAAAAQAAAAAAAAAAAAEAAAABAAAAAAAAAAAAAAAAAAAAAAAAAA==")
    # Same generated Classic item used by the storage regression test.
    inn["storage"] = [dict(kind="classic_item", id=2, name="保管薬", quantity=1, origin=str(run), classic_wid=list(data))]
(inns / "test.json").write_text(json.dumps(inn, ensure_ascii=False), encoding="utf8")
(run / "settings.json").write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False,
    OpenLastInn=False, ShareDiscordActivity=False, InnAutoSave=True, HasFolderSettings=True,
    DarkMode=args.narrow)), encoding="utf8")
fonts = run / "fonts.json"
fonts.write_text(json.dumps({role: dict(scale=1.5) for role in
    ("dialog", "choice", "body", "button", "heading", "cardCaption", "status", "input", "listItem", "listDetail")} if args.narrow else {}), encoding="utf8")
if args.case == "battle":
    sys.path.insert(0, str(root.parent / "CardWirthRE" / "tests"))
    from enemy_owned_cards import next_fixture
    next_fixture(scenarios / "戦闘")
elif args.case == "defeat":
    sys.path.insert(0, str(root.parent / "CardWirthRE" / "tests"))
    from defeat_acceptance import fixture
    fixture(scenarios / "全滅検証.wsn")
else:
    scenario = scenarios / "選択肢"
    (scenario / "Area").mkdir(parents=True)
    (scenario / "Summary.xml").write_text(
        '<Summary dataVersion="4"><Property><Name>選択肢試験</Name><Author>検証</Author>'
        '<Description>模擬ゲームパッドの動作確認</Description><Level min="1" max="8"/><StartAreaId>1</StartAreaId></Property></Summary>',
        encoding="utf8")
    (scenario / "Area" / "01.xml").write_text(
        '<Area dataVersion="4"><Property><Id>1</Id><Name>テスト</Name></Property><Events><Event>'
        '<Ignitions><Number>1</Number></Ignitions><Contents><Talk type="Message"><Text>選択してください</Text><Contents>'
        '<Talk type="Message" name="一"><Text>一を選択</Text><Contents><End complete="True"/></Contents></Talk>'
        '<Talk type="Message" name="二"><Text>二を選択</Text><Contents><End complete="True"/></Contents></Talk>'
        '</Contents></Talk></Contents></Event></Events></Area>', encoding="utf8")

if args.case == "start-error":
    # Keep the summary readable but make the starting area unavailable.
    (scenario / "Area" / "01.xml").unlink()
if args.case == "board":
    summary = scenario / "Summary.xml"
    long_description = "\n".join(f"概要のテスト行 {i:02d}：十分に長いシナリオ説明を表示します。" for i in range(1, 61))
    summary.write_text(summary.read_text(encoding="utf8").replace("模擬ゲームパッドの動作確認", long_description), encoding="utf8")
    # The second work sorts after the first by title, but before it by level.
    other = scenarios / "選択肢Z"
    (other / "Area").mkdir(parents=True)
    (other/"Summary.xml").write_text(summary.read_text(encoding="utf8").replace("選択肢試験","選択肢試験Z").replace('max="8"','max="1"'),encoding="utf8")
    (other/"Area"/"01.xml").write_bytes((scenario/"Area"/"01.xml").read_bytes())

p = subprocess.Popen(["powershell.exe", "-NoProfile", "-File", str(root / "Inspect-IWA.ps1"),
    "-Executable", str(args.app.resolve()), "-InnDirectory", str(inns), "-ScenarioDirectory", str(scenarios),
    "-FontSettings", str(fonts)], stdin=subprocess.PIPE, stdout=subprocess.PIPE, encoding="utf8",
    env=dict(os.environ, IWA_PAD_TEST_INPUT=str(script)), cwd=root)

def req(command, **kw):
    p.stdin.write(json.dumps(dict(command=command, **kw)) + "\n")
    p.stdin.flush()
    reply = json.loads(p.stdout.readline())
    assert reply.get("ok"), (command, kw, reply)
    return reply.get("result")

def state():
    return req("state", text=True)

def focus():
    return [(c["name"], c["id"]) for c in state()["controls"] if c.get("hasFocus")]

def pad(action, delay=.45):
    for attempt in range(30):
        try:
            with script.open("a", encoding="utf8") as f:
                f.write(action + "\n")
            break
        except PermissionError:
            if attempt == 29: raise
            time.sleep(.03)
    time.sleep(delay)
    current = focus()
    print(action, current, flush=True)
    return current

def wait(name=None, id=None, kind="Button", until="enabled"):
    req("wait", **{k: v for k, v in dict(name=name, id=id, type=kind, until=until).items() if v is not None})

def act(name=None, id=None, kind="Button"):
    wait(name, id, kind)
    req("activate", **{k:v for k,v in dict(name=name, id=id, type=kind).items() if v is not None})
    time.sleep(.5)

def shot(name):
    req("screenshot", path=str(run / (name + ".png")))

def capture_balance(name, prefix):
    shot(name)
    view = req("state", bounds=True, text=True)
    (run / (prefix.lower() + "-status.json")).write_text(json.dumps(view, ensure_ascii=False), encoding="utf8")
    if args.case == "balance":
        texts = {c["id"]: c["name"] for c in view["controls"] if c["type"] == "Text"}
        assert texts.get(prefix+"SharedMoney") == "4,321 SP", texts
        assert texts.get(prefix+"PartyMoney") == "123 SP", texts
        assert {"共有資金", "パーティ所持金"} <= {c["name"] for c in view["controls"] if c["type"] == "Text"}
    check_balance_alignment(view, run / (name + ".png"), prefix=prefix)
    return view

def focused(name=None, id=None):
    return any((name is None or n == name) and (id is None or i == id) for n, i in focus())

def move_to(name, direction, attempts=8):
    for _ in range(attempts):
        if focused(name=name): return
        pad(direction)
    assert focused(name=name), (name, direction, focus())

def verify_description(label, adventure=False):
    view = req("state", bounds=True, text=True)
    control = next(c for c in view["controls"] if c["type"]=="Button" and
                   (c.get("id")=="AdventurePartyMember0" if adventure else c["name"]=="冒険者1"))
    req("focus", id=control["id"]) if control.get("id") else req("focus", name=control["name"], type="Button")
    pad("Inspect")
    wait(id="InspectorClose"); time.sleep(.45)
    def description_names():
        controls = state()["controls"]
        assert any(c.get("id")=="InspectorEdit" for c in controls) == (not adventure), controls
        return [c["name"] for c in controls if c["type"]=="Text"]
    names = description_names()
    shot(label+"-generated")
    assert sum(n.count("知将型") for n in names)==1, names
    assert sum(n.count("秀麗") for n in names)==1, names
    assert "特性" in names and "解説" in names[names.index("特性")+1:], names
    assert any("個別の解説はありません。" in n for n in names), names
    act(id="InspectorNext")
    names = description_names()
    shot(label+"-authored")
    assert any("自由記述を残す。" in n and "知将型" in n for n in names), names
    assert "特性" in names and "解説" in names[names.index("特性")+1:], names
    assert any("秀麗、誠実、勤勉、冷静沈着" in n for n in names), names
    if args.narrow:
        pad("ScrollDown")
        pad("ScrollDown")
        shot(label+"-authored-bottom")
    if not adventure:
        state_with_bounds = req("state", bounds=True, text=True)["controls"]
        edit_box = next(c["bounds"] for c in state_with_bounds if c.get("id")=="InspectorEdit")
        close_box = next(c["bounds"] for c in state_with_bounds if c.get("id")=="InspectorClose")
        if args.narrow: assert edit_box["y"] < close_box["y"], (edit_box,close_box)
        else: assert edit_box["x"] + edit_box["width"] <= close_box["x"]+1 and abs(edit_box["y"]-close_box["y"]) <= 2, (edit_box,close_box)
        savefile=inns/"test.json"
        before=savefile.read_bytes()
        value=generated + "\n自由記述を残す。\n宿から編集した。"
        for action in ("キャンセル","保存"):
            act(id="InspectorEdit"); wait(id="DescriptionText",kind="Edit")
            if action=="キャンセル": shot(label+"-editor")
            req("set",id="DescriptionText",value=value)
            act(action);wait(id="DescriptionText",kind="Edit",until="absent")
            wait(id="InspectorEdit")
            if action=="キャンセル": assert savefile.read_bytes()==before
        saved=json.loads(savefile.read_text(encoding="utf-8-sig"))
        assert saved["party"]["members"][0]["source_profile"]["description"]==generated
        assert saved["party"]["members"][1]["source_profile"]["description"]==value
        assert any("宿から編集した。" in n for n in description_names()), description_names()
        shot(label+"-edited")
    else:
        assert any("宿から編集した。" in n for n in names), names
    act(id="InspectorClose");wait(id="InspectorClose",until="absent")

def verify_formation_review():
    savefile = inns / "test.json"
    act("パーティ編成")
    req("focus", name="冒険者1", type="Button")
    pad("Inspect"); wait(id="InspectorClose")
    act(id="InspectorPersonTab1")
    assert any(c.get("id")=="InspectorEdit" and c["name"]=="解説を編集" for c in state()["controls"])
    before = savefile.read_bytes()
    req("focus", id="InspectorEdit"); pad("Accept")
    wait(id="DescriptionText", kind="Edit"); shot("formation-editor")
    assert focused(id="DescriptionText"), focus()
    pad("Back"); wait(id="DescriptionText", kind="Edit", until="absent")
    assert savefile.read_bytes() == before
    assert focused(id="InspectorEdit"), focus()
    pad("Accept"); wait(id="DescriptionText", kind="Edit")
    req("set", id="DescriptionText", value="パーティ編成から編集。")
    pad("Down"); assert focused(name="保存"), focus()
    pad("Accept", 1.0); wait(id="DescriptionText", kind="Edit", until="absent")
    wait(id="InspectorClose"); time.sleep(.6)
    assert focus() and focus()[0][1].startswith("Inspector"), focus()
    data = json.loads(savefile.read_text(encoding="utf-8-sig"))
    assert data["party"]["members"][0]["source_profile"]["description"] == "パーティ編成から編集。"
    assert data["party"]["members"][1]["source_profile"]["description"] == generated + "\n自由記述を残す。"
    shot("formation-editor-saved")
    pad("Back"); wait(id="InspectorClose", until="absent")
    assert focused(name="冒険者1"), focus()
    # A waiting row can open details even when the party is full.
    for _ in range(5):
        if any(c.get("id")=="roster-adventurer-1" for c in state()["controls"]): break
        pad("ScrollDown")
    req("focus", id="roster-adventurer-1")
    if args.narrow:
        pad("Inspect"); wait(id="FormationDetailBack")
    assert any(n["name"]=="個別の解説はありません。" for n in state()["controls"]), state()
    if args.member_count==6:
        blocked = [c for c in state()["controls"] if c.get("id") in {"roster-enlist-1", "FormationDetailEnlist"}]
        assert blocked and not any(c.get("enabled", c.get("isEnabled", True)) for c in blocked), blocked
    shot("formation-waiting")
    if not args.narrow:
        pad("Inspect"); wait(id="InspectorClose")
        req("focus", id="InspectorEdit"); pad("Accept")
        wait(id="DescriptionText", kind="Edit")
        req("set", id="DescriptionText", value="待機中に編集。")
        pad("Down"); pad("Accept", 1.0)
        wait(id="DescriptionText", kind="Edit", until="absent")
        wait(id="InspectorClose"); time.sleep(.6)
        assert focus() and focus()[0][1].startswith("Inspector"), focus()
        data = json.loads(savefile.read_text(encoding="utf-8-sig"))
        assert data["adventurers"][0]["source_profile"]["description"] == "待機中に編集。"
        assert data["party"]["members"][0]["source_profile"]["description"] == "パーティ編成から編集。"
        shot("waiting-inspector-saved")
        pad("Back"); wait(id="InspectorClose", until="absent")
        assert focused(id="roster-adventurer-1"), focus()

try:
    assert json.loads(p.stdout.readline())["ready"]
    print("artifacts:", run, flush=True)
    req("resize", width=550 if args.narrow else 1600, height=600 if args.narrow else 900)
    if args.case != "balance":
        time.sleep(.5)
    if args.case == "balance":
        req("open-screen", screen="inn", inn="検証の宿")
        wait("貼紙を見る")
        capture_balance("inn-status", "Inn")
        req("activate", name="貼紙を見る", type="Button")
        if args.narrow:
            req("activate", wait=True, name="詳細", type="Button")
        req("activate", wait=True, name="依頼を受ける", type="Button")
        wait("一")
        capture_balance("choice", "Adventure")
    elif args.case == "level":
        savefile = inns / "test.json"
        act("スタート"); act("検証の宿", kind="ListItem"); act("入る"); wait("貼紙を見る")
        def inspect_first():
            req("focus", name="冒険者1", type="Button")
            pad("Inspect"); wait(id="InspectorAdjustLevel"); time.sleep(.5)
        inspect_first()
        shot("person")
        before = savefile.read_bytes()
        act(id="InspectorAdjustLevel"); wait("キャンセル"); shot("dialog")
        act(id="DecreaseLevel"); act("キャンセル"); wait(id="InspectorAdjustLevel")
        assert savefile.read_bytes() == before
        act(id="InspectorAdjustLevel"); act(id="RestoreLevel"); shot("max")
        act("保存"); wait("貼紙を見る")
        restored = json.loads(savefile.read_bytes())["party"]["members"][0]
        assert restored["level"] == 5 and restored["coupons"] == members[0]["coupons"]
        inspect_first()
        shot("saved")
        act(id="InspectorAdjustLevel"); wait(id="RestoreLevel", until="disabled"); shot("disabled")
        act(id="DecreaseLevel"); act(id="DecreaseLevel"); act(id="IncreaseLevel")
        wait("Lv. 5  →  Lv. 4", kind="Text"); shot("lower")
        act("保存"); wait("貼紙を見る")
        assert json.loads(savefile.read_bytes())["party"]["members"][0]["level"] == 4
        act("パーティ編成")
        for _ in range(6):
            if any(c.get("id") == "roster-adventurer-1" for c in state()["controls"]): break
            pad("ScrollDown")
        req("focus", id="roster-adventurer-1")
        if args.narrow:
            pad("Inspect"); wait(id="FormationDetailBack")
        act(id="FormationAdjustLevel"); act(id="RestoreLevel"); shot("waiting")
        act("保存"); wait(id="FormationAdjustLevel"); time.sleep(.5); shot("updated")
        assert json.loads(savefile.read_bytes())["adventurers"][0]["level"] == 4
    elif args.case == "flow":
        # Title, picker, then inn navigation without invoking mouse actions.
        pad("Accept")
        if focused(name="スタート"): pad("Accept")
        wait("入る"); time.sleep(.5)
        if not focused(name="検証の宿"): pad("Down")
        assert focused(name="検証の宿"), focus()
        pad("Accept"); wait("貼紙を見る"); time.sleep(.6)
        if not focused(name="パーティ編成"): pad("Accept")
        assert focused(name="パーティ編成")
        # Row wrapping can keep Right inside the first row. Navigate the actual
        # inn cards in the flow case without assuming one global rightward chain.
        move_to("貼紙を見る", "Right"); shot("inn")
        check_balance_alignment(req("state", bounds=True, text=True), run / "inn.png")
        pad("Accept"); wait("選択肢試験", kind="ListItem"); time.sleep(.6)
        if not focused(name="選択肢試験"): pad("Down")
        assert focused(name="選択肢試験"), focus()
        shot("board-ready"); pad("Accept")
        if args.narrow:
            wait("依頼を受ける"); shot("compact-detail")
            pad("Back"); wait("選択肢試験", kind="ListItem"); time.sleep(.5)
            assert focused(name="選択肢試験"), focus()
            pad("Accept"); wait("依頼を受ける"); pad("Accept")
        wait("一"); time.sleep(.5)
        assert not focused(name="一") and not focused(name="二"), focus()
        pad("Accept"); assert focused(name="一")
        pad("Down"); assert focused(name="二")
        capture_balance("choice", "Adventure")
        pad("Accept"); wait("OK")
        assert "二を選択" in json.dumps(state(), ensure_ascii=False)
        pad("Log"); wait(id="AdventureLogDialog", kind=None); shot("log")
        pad("Back"); wait(id="AdventureLogDialog", kind=None, until="absent")
        if args.portrait_click_message:
            # A portrait used to be part of the scene background. Its new
            # focus-only button must still permit the existing single-message click.
            act(id="AdventurePartyMember0",kind="Button")
        else:
            pad("Accept")
        time.sleep(.5); shot("after-message")
        # The explicit return button is never replaced by B or a held accept.
        if not state()["title"].endswith("検証の宿"):
            wait("宿へ戻る")
            if not focused(name="宿へ戻る"): pad("Accept")
            if focused(name="宿へ戻る"): pad("Accept",1.0)
        wait("貼紙を見る")
    elif args.case == "board":
        act("スタート"); act("検証の宿",kind="ListItem"); act("入る"); act("貼紙を見る")
        wait("選択肢試験",kind="ListItem")
        pad("Down")
        assert focused(name="選択肢試験"), focus()
        pad("Up");assert focused(name="選択肢試験"),focus()
        pad("Down");assert focused(name="選択肢試験Z"),focus()
        pad("Down");assert focused(name="選択肢試験Z"),focus()
        pad("Up");assert focused(name="選択肢試験"),focus()
        for direction in ("Right","Left"):
            pad(direction);assert focused(name="選択肢試験"),focus()
        shot("board-list")
        views = {}
        for profile in ("xbox", "sony", "nintendo", "mouse"):
            pad("profile:"+profile); shot("prompts-"+profile)
            views[profile] = req("state", bounds=True, text=True)
            (run/("prompts-"+profile+".json")).write_text(json.dumps(views[profile],ensure_ascii=False),encoding="utf8")
        def width(view, name):
            return next(c["bounds"]["width"] for c in view["controls"] if c["type"]=="Button" and c["name"]==name)
        for name in ("宿へ戻る","パーティー確認", "詳細" if args.narrow else "依頼を受ける","設定"):
            assert width(views["xbox"],name)>width(views["mouse"],name),(name,views["xbox"],views["mouse"])
        assert width(views["xbox"],"絞り込み")==width(views["mouse"],"絞り込み")
        for profile in ("xbox","sony","nintendo"):
            check_board_prompts(run,profile,args.narrow)
        pad("profile:xbox")
        pad("Inspect")
        if any(c["name"]=="表示する作品" for c in views["xbox"]["controls"]):
            assert focused(name="表示する作品"),focus()
            pad("Right"); pad("Accept")
        else:
            assert focused(id="ScenarioFolderTab"),focus()
            pad("Right"); assert focused(id="ScenarioFavoritesTab"),focus()
            pad("Accept")
        wait("選択肢試験",kind="ListItem",until="absent")
        pad("Inspect"); pad("Left"); pad("Accept")
        wait("選択肢試験",kind="ListItem")
        assert focused(name="選択肢試験"),focus()
        pad("Inspect");pad("Left");pad("Accept")
        wait("検索対象",kind="ComboBox")
        pad("Inspect");pad("Right");pad("Accept")
        wait("検索対象",kind="ComboBox",until="absent")
        def order():
            rows=[c for c in req("state",bounds=True)["controls"] if c["type"]=="ListItem" and c["name"].startswith("選択肢試験")]
            return [c["name"] for c in sorted(rows,key=lambda c:c["bounds"]["y"])]
        assert order()==["選択肢試験","選択肢試験Z"],order()
        pad("ToggleCamp");wait("作品名順",kind="MenuItem")
        assert focused(name="作品名順"),focus()
        shot("sort-menu")
        pad("Down");assert focused(name="対象レベル順"),focus()
        pad("Accept");wait("対象レベル順",kind="MenuItem",until="absent")
        assert order()==["選択肢試験Z","選択肢試験"],order()
        assert focused(name="選択肢試験"),focus()
        pad("ToggleCamp");wait("対象レベル順",kind="MenuItem")
        assert focused(name="対象レベル順"),focus()
        pad("Down");assert focused(name="最近遊んだ順"),focus()
        pad("Back");wait("対象レベル順",kind="MenuItem",until="absent")
        assert order()==["選択肢試験Z","選択肢試験"],order()
        pad("ToggleCamp");wait("対象レベル順",kind="MenuItem")
        pad("Up");pad("Accept");wait("対象レベル順",kind="MenuItem",until="absent")
        assert order()==["選択肢試験","選択肢試験Z"],order()
        # The filter is still available through its existing click path.
        act("絞り込み");wait("範囲指定",kind="RadioButton")
        shot("filter");pad("Back");wait("範囲指定",kind="RadioButton",until="absent")
        assert focused(name="選択肢試験"),focus()
        pad("Search"); assert focused(name="シナリオを検索"),focus()
        pad("Search"); assert focused(name="選択肢試験"),focus()
        pad("Log");wait(id="ScenarioPartyMember0");assert focused(id="ScenarioPartyMember0"),focus()
        pad("Right");assert focused(id="ScenarioPartyMember1"),focus();shot("party-check")
        assert width(req("state",bounds=True),"宿へ戻る")==width(views["xbox"],"宿へ戻る")
        pad("Log");wait(id="ScenarioPartyMember0",until="absent")
        assert focused(name="選択肢試験"),focus()
        if args.narrow:
            pad("Accept");wait("依頼を受ける");assert focused(name="依頼を受ける"),focus()
        def offset():
            matches=[c for c in req("state",scrolls=True)["controls"] if c["id"]=="ScenarioOverviewReader"]
            assert matches and "scrollPercent" in matches[0], matches
            return matches[0]["scrollPercent"]
        shot("overview-before"); before=offset()
        pad("StickScrollDown"); after=offset()
        assert after > before, (before,after)
        shot("overview-after")
        pad("StickScrollUp"); assert offset()<after
        if args.narrow:
            pad("Back");wait("選択肢試験",kind="ListItem")
        pad("Search");assert focused(name="シナリオを検索"),focus()
        pad("Back");wait("貼紙を見る")
    elif args.case == "inn":
        act("スタート"); act("検証の宿",kind="ListItem"); act("入る")
        wait("貼紙を見る");time.sleep(.4)
        view = capture_balance("inn-status", "Inn")
        for member in members:
            card = next(c for c in view["controls"] if c["type"] == "Button" and c["name"] == member["name"])
            assert card.get("itemStatus") == f"レベル {member['level']}", card
        menus={"パーティ編成","アルバム","冒険の再開","冒険者のギルド","貼紙を見る","カード置場","荷物袋","情報屋","セーブ","宿を出る"}
        cards=[c for c in view["controls"] if c["type"]=="Button" and c["enabled"] and c["name"] in menus]
        rows={}
        for card in cards: rows.setdefault(round(card["bounds"]["y"]),[]).append(card)
        rows=[sorted(row,key=lambda c:c["bounds"]["x"]) for _,row in sorted(rows.items())]
        order=[card["name"] for row in rows for card in row]
        bag=order.index("荷物袋")
        assert order[bag:bag+3]==["荷物袋","情報屋","セーブ"], order
        def set_focus(name):
            req("focus",name=name,type="Button");time.sleep(.2)
            assert focused(name=name),focus()
        def check_move(direction, expected):
            # UIA can briefly report no focus during a card transition.
            current = pad(direction)
            deadline = time.monotonic() + 1
            while not current and time.monotonic() < deadline:
                time.sleep(.05)
                current = focus()
            assert any(name in expected for name, _ in current), (direction, expected, current)
        member_names = {m["name"] for m in members}
        for row in rows:
            first,last=row[0]["name"],row[-1]["name"]
            set_focus(last); check_move("Right", {first})
            check_move("Left", {last})
        if not args.narrow:
            assert rows[0][0]["name"]=="パーティ編成" and rows[0][-1]["name"]=="貼紙を見る", rows
        for card in rows[-1]:
            set_focus(card["name"]); check_move("Down", member_names)
        shot("member-focus")
        # Settings tabs: shoulder presses change the visible page, not the
        # footer focus or the contents of the previously selected tab.
        pad("Menu");wait("保存");time.sleep(.4)
        pages=[("一般","起動時に最後に開いた宿に入る"),("画面","表示モード"),("会話","会話の表示方針"),("サウンド","BGMを再生する")]
        captured_pages = set()
        def page_selected(index):
            name, marker=pages[index]
            visible={c["name"] for c in state()["controls"]}
            assert marker in visible,(name,visible)
            assert not any(other in visible for _,other in pages if other!=marker),(name,visible)
            # Check both directions, but keep just one capture of each tab.
            if index not in captured_pages:
                shot("settings-"+str(index))
                captured_pages.add(index)
        page_selected(0)
        for index in (1,2,3,0):pad("Next");page_selected(index)
        for index in (3,2,1,0):pad("Previous");page_selected(index)
        pad("Back");wait("保存",until="absent");wait("貼紙を見る")
        pad("ToggleCamp");wait("荷物袋");time.sleep(.3)
        set_focus("荷物袋"); check_move("Left", {"パーティ編成"})
        check_move("Right", {"荷物袋"})
        check_move("Down", member_names)
        pad("Back");wait("貼紙を見る")
    elif args.case in ("defeat", "start-error"):
        act("スタート"); act("検証の宿", kind="ListItem"); act("入る")
        act("貼紙を見る")
        if args.narrow: act("詳細")
        act("依頼を受ける")
        if args.case == "start-error":
            wait(id="CloseButton")
            wait("依頼を受ける")
            wait("依頼を受けています…", kind="Text", until="absent")
            shot("start-error")
            act(id="CloseButton")
            wait(id="CloseButton", until="absent")
            shot("after-error")
        else:
            act("全滅する")
            accept, undo = "結果を受け入れて宿に戻る", "結果を取り消して宿に戻る"
            wait(accept); wait(undo)
            pad("Down"); assert focused(undo), focus()
            shot("undo")
            pad("Up"); assert focused(accept), focus()
            shot("accept")
            pad("Accept"); wait("キャンセル"); shot("confirm")
            pad("Back"); wait(undo)
            pad("Down"); assert focused(undo), focus()
            pad("Back" if args.narrow else "Accept")
            wait("貼紙を見る"); shot("returned")
            saved = json.loads((inns / "test.json").read_text(encoding="utf8"))
            assert [m["name"] for m in saved["party"]["members"]] == [m["name"] for m in members]
    elif args.case == "battle":
        act("スタート"); act("検証の宿", kind="ListItem"); act("入る")
        if args.formation_review:
            verify_formation_review()
            print("PASS formation review", flush=True)
            sys.exit(0)
        if args.description_check: verify_description("inn")
        act("貼紙を見る")
        if args.narrow: act("詳細")
        act("依頼を受ける"); wait("番兵と戦う")
        if args.description_check:
            verify_description("adventure", adventure=True)
            print("PASS shared description inspector", flush=True)
            sys.exit(0)
        if not focused(name="番兵と戦う"):
            req("focus",name="番兵と戦う",type="Button");time.sleep(.3)
        assert focused(name="番兵と戦う"),focus()
        shot("prebattle-menu")
        pad("Down")
        member_ids={f"AdventurePartyMember{i}" for i in range(len(members))}
        assert focus() and focus()[0][1] in member_ids,focus()
        first=focus()[0][1]
        shot("prebattle-member")
        pad("Accept");assert focused(id=first),focus()  # No accidental ordinary left-click action.
        pad("Inspect");wait(id="InspectorClose");shot("prebattle-inspector")
        pad("Back");wait(id="InspectorClose",until="absent")
        assert focused(id=first),focus()
        pad("Down")
        assert focus() and focus()[0][1] not in member_ids and not focused(name="番兵と戦う"),focus()
        footer_focus=focus()[0]
        assert footer_focus[0] in ("キャンプ","テーブル","設定","冒険を中断","冒険を中止","宿へ戻る"),footer_focus
        shot("prebattle-footer")
        pad("Up");assert focus() and focus()[0][1] in member_ids,focus()
        pad("Up");assert focused(name="番兵と戦う"),focus()
        if args.prebattle_only:
            print("PASS prebattle",args.member_count,"narrow" if args.narrow else "wide",flush=True)
            sys.exit(0)
        pad("Accept",1.3); wait(id="BattleMember0"); time.sleep(.6)
        shot("hand-xbox")
        (run/"hand-xbox.json").write_text(json.dumps(req("state",bounds=True,text=True),ensure_ascii=False),encoding="utf8")
        assert focused(id="BattleCard0"), focus()
        for profile in ("sony","nintendo","mouse","xbox"):
            pad("profile:"+profile)
            shot("hand-"+profile)
            (run/("hand-"+profile+".json")).write_text(json.dumps(req("state",bounds=True,text=True),ensure_ascii=False),encoding="utf8")
        for profile in ("xbox","sony","nintendo"): check_battle_prompts(run,profile,args.narrow)
        check_balance_alignment(json.loads((run/"hand-xbox.json").read_text(encoding="utf8")),
                                run/"hand-xbox.png",prefix="Adventure",shared_visible=False)
        pad("Up"); assert focused(id="BattleCard0"), focus()
        pad("Down"); assert focused(id="BattleCard0"), focus()
        pad("Left"); assert focused(id="BattleCard0"), focus()
        for _ in range(9): pad("Right",.2)
        assert focus() and focus()[0][1].startswith("BattleCard"),focus()
        pad("Up"); assert focus()[0][1].startswith("BattleCard"),focus()
        pad("Down"); assert focus()[0][1].startswith("BattleCard"),focus()
        before=focus()[0][1]
        pad("Search"); assert focus()[0][1].startswith("BattleMember"),focus()
        shot("field")
        pad("Up",.8); shot("field-enemy")
        assert focus() and focus()[0][1].startswith("BattleEnemy"),focus()
        pad("Inspect"); wait(id="EnemyOwnedClose"); shot("enemy-inspector")
        pad("Back"); wait(id="EnemyOwnedClose",until="absent")
        pad("Back"); assert focused(id=before),focus()
        pad("Inspect"); wait(id="InspectorTitle",kind="Text");shot("hand-inspector")
        pad("Back"); wait(id="InspectorTitle",kind="Text",until="absent"); assert focused(id=before),focus()
        pad("Next"); assert focused(id="BattleCard0")
        assert any("冒険者2の手札" in c.get("name","") for c in state()["controls"] if c.get("id")=="BattlePrompt")
        pad("Previous"); assert focused(id="BattleCard0")
        assert any("冒険者1の手札" in c.get("name","") for c in state()["controls"] if c.get("id")=="BattlePrompt")
        pad("ScrollUp"); shot("round-collapsed")
        pad("ScrollUp"); shot("round-expanded")
        if any(c.get("id")=="BattleEscape" for c in state()["controls"]):
            pad("Back"); wait(id="BattleCancelTarget")
            shot("escape-confirm")
            pad("Back"); wait(id="BattleCancelTarget",until="absent")
            assert focused(id="BattleCard0"), focus()
        # Find an attacking card and enter legal-target selection.
        for _ in range(7):
            n, i = focus()[0]
            if n in ("攻撃", "渾身の一撃", "会心の一撃"): break
            pad("Right")
        assert focus()[0][0] in ("攻撃", "渾身の一撃", "会心の一撃")
        card = focus()[0][1]
        pad("Accept"); wait(id="BattleCancelTarget"); shot("target")
        pad("Back"); wait(id="BattleCancelTarget", until="absent"); assert focused(id=card), focus()
        pad("Accept"); wait(id="BattleCancelTarget"); pad("Accept",.8)
        wait(id="BattleCancelTarget", until="absent"); shot("order")
        assert focused(id=card), focus()
        # A direct action button starts the round without leaving the hand.
        shot("round-ready"); pad("ToggleCamp",1.2)
        shot("round-running")
    elif args.case == "formation":
        act("スタート"); act("検証の宿", kind="ListItem"); act("入る"); act("パーティ編成")
        wait("待機者",kind="ListItem")
        # Establish only the list focus via UIA, then A moves to the explicit enlist button.
        req("focus", name="待機者", type="ListItem");time.sleep(.4)
        if args.narrow:
            pad("Inspect");wait(id="FormationDetailBack");shot("profile-narrow")
            pad("Back");wait("待機者",kind="ListItem");assert focused(name="待機者"),focus()
        pad("Accept");assert focused(name="待機者を編入"),focus()
        shot("enlist-ready");pad("Accept",1.2)
        wait("待機者",kind="Button");shot("enlisted")
        pad("Back");wait("貼紙を見る")
    else:
        act("スタート"); act("検証の宿",kind="ListItem"); act("入る"); act("カード置場")
        wait("保管薬", kind="Button")
        req("focus", name="保管薬", type="Button");time.sleep(.4)
        pad("Accept");time.sleep(.4);shot("card-detail")
        # The detail opens without a transfer; B dismisses it without changing ownership.
        pad("Back");wait("保管薬",kind="Button")
        pad("Accept");wait("荷物袋へ引き出す")
        if not focused(name="荷物袋へ引き出す"): pad("Accept")
        pad("Accept",.9)
        if not args.narrow: wait("保管薬",kind="Button")
        shot("transferred")
        pad("Back");wait("貼紙を見る")
        saved = json.loads((inns / "test.json").read_text(encoding="utf-8-sig"))
        assert not saved.get("storage"), saved.get("storage")
        assert saved["party"]["backpack"], saved["party"]
    print("PASS", args.case, "narrow" if args.narrow else "wide", flush=True)
finally:
    result = req("force-quit")
    print(result, flush=True)
    assert result["exited"]
    p.wait()

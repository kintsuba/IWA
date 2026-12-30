"""Real IWA regression: publish cached/verified catalog pages without hiding usable rows."""

import argparse
import json
import os
from pathlib import Path
import subprocess
import time
import uuid


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("app", type=Path)
parser.add_argument("--count", type=int, default=3000)
parser.add_argument("--scenarios", type=Path, help="Reuse an isolated synthetic flat catalog.")
parser.add_argument("--dark", action="store_true")
parser.add_argument("--large-text", action="store_true")
parser.add_argument("--small", action="store_true", help="Use a 550 by 500 window.")
parser.add_argument("--cancel-first", action="store_true", help="Return to the inn during the cold scan, then reopen.")
parser.add_argument("--legacy-loading", action="store_true", help="Assert the old verify-before-display behaviour with an older RE.")
args = parser.parse_args()
root = Path(__file__).resolve().parents[1]
run = root / "out" / ("catalog-cold-" + uuid.uuid4().hex[:8])
inns = run / "Inns"
inns.mkdir(parents=True)
scenarios = args.scenarios.resolve() if args.scenarios else run / "Scenario"
if not args.scenarios:
    scenarios.mkdir()
    for index in range(args.count):
        name = f"探索 {index:04d}"
        folder = scenarios / name
        (folder / "Area").mkdir(parents=True)
        (folder / "Summary.xml").write_text(
            f'<Summary dataVersion="4"><Property><Name>{name}</Name><Author>確認用</Author>'
            '<Level min="1" max="5"/><StartAreaId>1</StartAreaId></Property></Summary>', encoding="utf8")
        (folder / "Area/1.xml").write_text(
            '<Area><Property><Id>1</Id><Name>入口</Name></Property></Area>', encoding="utf8")
(run / "settings.json").write_text(json.dumps(dict(
    PlayMusic=False, PlayEffects=False, InnAutoSave=False, OpenLastInn=False,
    ShareDiscordActivity=False, DarkMode=args.dark, HasFolderSettings=True)), encoding="utf8")
fonts = run / "fonts.json"
fonts.write_text(json.dumps({role: {"scale": 1.5} for role in (
    "heading", "input", "listItem", "listDetail", "button", "status", "body", "tab")}
    if args.large_text else {}), encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(
    format="reiwa-cardwirth-inn", version=7, name="初回読込の宿",
    party=dict(money=0, backpack=[], members=[dict(name="検証者", coupons={}, level=3)]),
    adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=1),
    ensure_ascii=False), encoding="utf8")
log = run / "rows.jsonl"
env = os.environ.copy()
env["IWA_BOARD_PERF_LOG_FILE"] = str(log)
assert not (run / "Cache/scenario-catalog-v1.sqlite3").exists()
print(run, flush=True)


with subprocess.Popen([
    "powershell.exe", "-NoProfile", "-File", str(root / "Inspect-IWA.ps1"),
    "-Executable", str(args.app.resolve()), "-InnDirectory", str(inns),
    "-ScenarioDirectory", str(scenarios), "-FontSettings", str(fonts)
], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf8", cwd=root, env=env) as proc:
    ready = json.loads(proc.stdout.readline())
    assert ready["ready"], ready

    def req(command, **kw):
        proc.stdin.write(json.dumps(dict(command=command, **kw)) + "\n")
        proc.stdin.flush()
        reply = json.loads(proc.stdout.readline())
        assert reply.get("ok"), (command, kw, reply)
        return reply["result"]

    def act(name, typ="Button"):
        req("wait", name=name, type=typ)
        req("activate", name=name, type=typ)

    def recheck():
        if any(c["name"] == "シナリオの管理" for c in req("state")["controls"]):
            act("シナリオの管理")
            act("シナリオを再確認", "MenuItem")
        else:
            act("シナリオを再確認")

    def shot(name):
        req("screenshot", path=str(run / (name + ".png")))

    def rows_log():
        return [json.loads(line) for line in log.read_text(encoding="utf8").splitlines()]

    def assert_loading(label):
        req("wait", name="シナリオを読み込んでいます…", type="Text", until="visible")
        controls = req("state", text=True, bounds=True)["controls"]
        assert not any(c["type"] == "ListItem" and c["name"].startswith("探索 ") for c in controls), controls
        assert any(c["name"] == "シナリオを検索" and not c["enabled"] for c in controls), controls
        shot(label)

    def assert_cached_usable(label):
        req("wait", name="シナリオを検索", type="Edit", until="enabled")
        # Container template/accessibility names arrive one layout later than
        # the search control becomes enabled. Wait for a realized work row.
        deadline = time.monotonic() + 5
        while True:
            controls = req("state", text=True, bounds=True)["controls"]
            if any(c["type"] == "ListItem" and c["name"].startswith("探索 ") for c in controls): break
            if time.monotonic() >= deadline: raise AssertionError(controls)
            time.sleep(.08)
        assert not any(c["name"] == "シナリオを読み込んでいます…" for c in controls), controls
        shot(label)

    def visible_works():
        return sorted([c for c in req("state", bounds=True)["controls"]
            if c["type"] == "ListItem" and c["name"].startswith("探索 ") and "bounds" in c],
            key=lambda c: c["bounds"]["y"])

    def final_count(n, cold=False):
        deadline = time.monotonic() + 120
        progress_shot = False
        while time.monotonic() < deadline:
            controls = req("state", text=True)["controls"]
            if (any(c["type"] == "Text" and c["name"] == f"{n}件" for c in controls)
                    and any(c["name"] == "シナリオを検索" and c["enabled"] for c in controls)):
                return
            progress = next((c for c in controls if c["id"] == "ScenarioLoadProgress"), None)
            if cold and progress:
                assert not any(c["type"] == "ListItem" and c["name"].startswith("探索 ") for c in controls)
                if progress["name"] != "0件確認済み" and not progress_shot:
                    shot("01b-cold-progress")
                    progress_shot = True
            time.sleep(.4)
        shot("timeout")
        raise AssertionError(("catalog did not finish", n, controls))

    try:
        width, height = (550, 500) if args.small else (650, 540) if args.large_text else (1600, 900)
        req("resize", width=width, height=height)
        act("スタート")
        act("初回読込の宿", "ListItem")
        act("入る")
        start = time.perf_counter()
        act("貼紙を見る")
        if args.count:
            if args.legacy_loading or args.cancel_first:
                req("wait", name="シナリオを読み込んでいます…", type="Text", until="visible")
            if args.cancel_first:
                act("宿へ戻る")
                req("wait", name="貼紙を見る", type="Button")
                act("貼紙を見る")
                if args.legacy_loading: req("wait", name="シナリオを読み込んでいます…", type="Text", until="visible")
            if args.legacy_loading: assert_loading("01-cold-loading")
            else:
                req("wait", name="シナリオを検索", type="Edit", until="visible")
                shot("01-cold-first")
        final_count(args.count, cold=True)
        req("wait", name="シナリオを読み込んでいます…", type="Text", until="absent")
        if args.count:
            req("wait", name="探索 0000", type="ListItem")
        else:
            req("wait", name="表示するシナリオがありません。", type="Text")
        time.sleep(.35)
        shot("02-cold-complete")
        cold_ms = (time.perf_counter() - start) * 1000
        cold_rows = [entry["rows"] for entry in rows_log() if entry["changed"]]
        if args.legacy_loading: assert cold_rows == ([args.count] if args.count else []), cold_rows
        elif args.count: assert cold_rows and cold_rows[-1] == args.count and cold_rows == sorted(cold_rows), cold_rows
        if args.count:
            act("宿へ戻る")
            start = time.perf_counter()
            log_start = len(rows_log())
            act("貼紙を見る")
            if args.count >= 1000:
                if args.legacy_loading: assert_loading("03a-warm-loading")
                else: assert_cached_usable("03a-warm-usable")
            final_count(args.count, cold=True)
            req("wait", name="シナリオを読み込んでいます…", type="Text", until="absent")
            req("wait", name="探索 0000", type="ListItem")
            warm_ms = (time.perf_counter() - start) * 1000
            time.sleep(.35)
            shot("03-warm")
            warm_rows = [entry["rows"] for entry in rows_log()[log_start:] if entry["changed"]]
            if args.legacy_loading: assert warm_rows == [args.count], warm_rows
            else: assert warm_rows and warm_rows[-1] == args.count and warm_rows == sorted(warm_rows), warm_rows
            if args.count >= 1000:
                # The restored selection can scroll into view after the first layout.
                for _ in range(3):
                    req("scroll", name="フォルダーとシナリオ", type="List", percent=50)
                    time.sleep(.5)
                    visible = visible_works()
                    if visible and int(visible[0]["name"].split()[-1]) > 100:
                        break
                assert visible and int(visible[0]["name"].split()[-1]) > 100, visible
                keep = visible[min(1, len(visible)-1)]["name"]
                act(keep, "ListItem")
                time.sleep(.3)
                shot("05-before-recheck")
                log_start = len(rows_log())
                recheck()
                if args.legacy_loading: assert_loading("06-recheck-loading")
                else: assert_cached_usable("06-recheck-usable")
                final_count(args.count, cold=True)
                time.sleep(.6)
                shot("07-recheck-complete")
                assert keep in [c["name"] for c in visible_works()], (keep, visible_works())
                assert len([entry for entry in rows_log()[log_start:] if entry["changed"]]) <= 1
                req("scroll", name="フォルダーとシナリオ", type="List", percent=0)
                time.sleep(.3)
            req("set", name="シナリオを検索", type="Edit", value="探索 0000")
            final_count(1)
            shot("04-search")
            if width <= 650:
                act("探索 0000", "ListItem")
                act("詳細")
                req("wait", name="探索 0000", type="Text")
                recheck()
                if args.legacy_loading:
                    req("wait", id="ScenarioDetailLoadProgress", until="visible")
                    shot("11-compact-detail-loading")
                    req("wait", id="ScenarioDetailLoadProgress", until="absent")
                else:
                    req("wait", name="探索 0000", type="Text")
                    shot("11-compact-detail-usable")
                req("wait", name="探索 0000", type="Text")
                shot("12-compact-detail-restored")
                act("一覧に戻る")
                final_count(1)
            if args.count >= 1000 and not args.scenarios:
                # A file-system recheck must retain the current search, then
                # invalidate the changed row rather than hide the whole list.
                summary = scenarios / "探索 0000" / "Summary.xml"
                summary.write_text(summary.read_text(encoding="utf8").replace("探索 0000", "探索 更新済み"), encoding="utf8")
                if args.legacy_loading: assert_loading("08-watcher-loading")
                final_count(0, cold=True)
                shot("09-watcher-complete")
                req("set", name="シナリオを検索", type="Edit", value="探索 更新済み")
                final_count(1)
                req("wait", name="探索 更新済み", type="ListItem")
                shot("10-updated-search")
            print(f"cold {cold_ms:.0f} ms; warm {warm_ms:.0f} ms; cold rows {cold_rows}; warm rows {warm_rows}", flush=True)
        else:
            print(f"empty {cold_ms:.0f} ms; no row changes", flush=True)
    finally:
        assert req("force-quit")["exited"] is True
print("PASS", flush=True)

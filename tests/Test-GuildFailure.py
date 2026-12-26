"""Exercise the real guild failure/retry UI using a process-local failing HTTPS proxy."""
import json
import os
from pathlib import Path
import subprocess
import sys
import threading
import time
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
dark = "--dark" in sys.argv
large = "--large-text" in sys.argv
scratch = root / "out" / ("guild-failure-" + uuid.uuid4().hex[:8])
inns = scratch / "Inns"
inns.mkdir(parents=True)
scenario = scratch / "Scenario"
scenario.mkdir()
(inns / "test.json").write_text(json.dumps(dict(
    format="reiwa-cardwirth-inn", version=7, name="ギルド確認の宿", party=dict(money=0, backpack=[],
    members=[dict(name="検証者", coupons={}, level=3)]), adventurers=[], gossips=[], completion_stamps=[],
    last_adventurer_id=1)), encoding="utf8")
settings = scratch / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
    OpenLastInn=False, ShareDiscordActivity=False, DarkMode=dark,
    **({role: {"scale": 1.5} for role in ("status", "input", "cardCaption", "body", "listDetail")} if large else {}))),
    encoding="utf8")

calls = []
class FailedProxy(BaseHTTPRequestHandler):
    def do_CONNECT(self):
        calls.append(self.path)
        self.send_error(502, "Test connection failure")
    def log_message(self, *_): pass

proxy = ThreadingHTTPServer(("127.0.0.1", 0), FailedProxy)
threading.Thread(target=proxy.serve_forever, daemon=True).start()
env = os.environ.copy()
env.update(HTTPS_PROXY=f"http://127.0.0.1:{proxy.server_port}", NO_PROXY="")
try:
    with subprocess.Popen(["powershell.exe", "-NoProfile", "-File", str(root / "Inspect-IWA.ps1"),
        "-Executable", str(app), "-InnDirectory", str(inns), "-ScenarioDirectory", str(scenario),
        "-FontSettings", str(settings)], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True,
        encoding="utf8", cwd=root, env=env) as process:
        assert json.loads(process.stdout.readline())["ready"]
        print("artifacts:", scratch, flush=True)
        def req(command, **kw):
            process.stdin.write(json.dumps(dict(command=command, **kw)) + "\n")
            process.stdin.flush()
            response = json.loads(process.stdout.readline())
            assert response.get("ok"), (command, kw, response)
            return response["result"]
        def act(**query):
            req("wait", **query)
            req("activate", **query)
        def state():
            return req("state", text=True, bounds=True)
        def check_failure(label):
            req("wait", id="GuildRetry")
            time.sleep(.4)
            view = state()
            controls = view["controls"]
            heading = next(c for c in controls if c["id"] == "GuildResultNotice")
            reason = next(c for c in controls if c["id"] == "GuildResultReason")
            retry = next(c for c in controls if c["id"] == "GuildRetry")
            assert heading["name"] in ("ギルドに接続できません", "一覧を読み込めません")
            assert reason["name"] and retry["enabled"]
            assert not any(c.get("name") == "0件" for c in controls)
            assert heading["bounds"]["y"] < retry["bounds"]["y"], (heading, retry)
            assert retry["bounds"]["height"] >= 25, retry
            req("screenshot", path=str(scratch / (label + ".png")))
            print(label, heading["name"], reason["name"], "requests:", len(calls), flush=True)
        try:
            req("resize", width=1100, height=760)
            act(name="スタート", type="Button")
            act(name="ギルド確認の宿", type="ListItem")
            act(name="入る", type="Button")
            act(name="冒険者のギルド", type="Button")
            check_failure("normal")
            assert calls and all(call == "cardwirth.net:443" for call in calls), calls
            count = len(calls)
            act(id="GuildRetry")
            # The retry must reach the proxy again, rather than just redraw the same notice.
            deadline = time.monotonic() + 8
            while len(calls) <= count and time.monotonic() < deadline:
                time.sleep(.1)
            assert len(calls) > count, calls
            check_failure("retried")
            req("resize", width=650, height=540)
            check_failure("narrow")
            # Invalid input is not a connection error and must not offer a stale retry.
            before_invalid = len(calls)
            req("set", name="ギルドの作品名", type="Edit", value="🐈")
            act(name="検索", type="Button")
            req("wait", id="GuildResultNotice")
            time.sleep(.4)
            view = state()
            assert not any(c.get("id") == "GuildRetry" for c in view["controls"]), view
            assert len(calls) == before_invalid, calls
            req("screenshot", path=str(scratch / "invalid-query.png"))
            print("guild failure, retry, compact layout, and invalid query verified", flush=True)
        finally:
            assert req("force-quit")["exited"] is True
finally:
    proxy.shutdown()
    proxy.server_close()

"""Exercise the JSON inspector's test-only shutdown against a real IWA adventure."""
import json
from pathlib import Path
import subprocess
import sys
import uuid
import psutil

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
base = root / "out" / ("inspect-shutdown-" + uuid.uuid4().hex[:8])
base.mkdir(parents=True)
sessions = []
clients = []


def start(*args):
    p = subprocess.Popen(
        ["powershell.exe", "-NoProfile", "-File", str(root / "Inspect-IWA.ps1"), *map(str, args)],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf8", cwd=root,
    )
    sessions.append(p)
    ready = json.loads(p.stdout.readline())
    assert ready.get("ready"), ready
    return p, psutil.Process(ready["pid"])


def request(p, command, **kwargs):
    p.stdin.write(json.dumps(dict(command=command, **kwargs)) + "\n")
    p.stdin.flush()
    return json.loads(p.stdout.readline())


def ok(p, command, **kwargs):
    result = request(p, command, **kwargs)
    assert result.get("ok"), (command, kwargs, result)
    return result.get("result")


def launch(label, keep=False):
    scratch = base / label
    inn = scratch / "Inns"
    scenario = scratch / "Scenario" / "Shutdown test"
    inn.mkdir(parents=True)
    (scenario / "Area").mkdir(parents=True)
    settings = scratch / "settings.json"
    settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
                                        OpenLastInn=False, ShareDiscordActivity=False)), encoding="utf8")
    (inn / "test.json").write_text(json.dumps(dict(
        format="reiwa-cardwirth-inn", version=7, name="Shutdown inn",
        party=dict(money=0, backpack=[], members=[dict(name="Tester", coupons={}, level=1)]),
        adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=1,
    )), encoding="utf8")
    (scenario / "Summary.xml").write_text(
        '<Summary dataVersion="4"><Property><Name>Shutdown test</Name><Author>Test</Author>'
        '<Description>Test</Description><Level min="1" max="3"/><StartAreaId>1</StartAreaId>'
        '</Property></Summary>', encoding="utf8")
    (scenario / "Area" / "1.xml").write_text(
        '<Area dataVersion="4"><Property><Id>1</Id><Name>Wait</Name></Property><Events>'
        '<Event><Ignitions><Number>1</Number></Ignitions><Contents><ContentsLine>'
        '<Talk type="Message"><Text>DO NOT ADVANCE</Text></Talk><End complete="True"/>'
        '</ContentsLine></Contents></Event></Events></Area>', encoding="utf8")
    args = ["-Executable", app, "-InnDirectory", inn, "-ScenarioDirectory", scenario.parent,
            "-FontSettings", settings]
    if keep:
        args.append("-KeepOpen")
    p, client = start(*args)
    clients.append(client)
    return p, client


def adventure(p):
    opened = ok(p, "open-screen", screen="board", inn="Shutdown inn")
    assert opened == dict(screen="board", inn="Shutdown inn"), opened
    assert not request(p, "open-screen", screen="inn", inn="Shutdown inn")["ok"]
    ok(p, "activate", wait=True, name="依頼を受ける", type="Button")
    ok(p, "wait", name="OK", type="Button")


def assert_exited(p, client, children):
    assert p.wait(timeout=15) == 0
    client.wait(timeout=10)
    _, alive = psutil.wait_procs(children, timeout=10)
    assert not alive, ("orphan engine", alive)


try:
    # Keep a second test client alive while another is terminated.
    preserved, other = launch("preserved", keep=True)
    missing = request(preserved, "open-screen", screen="inn", inn="Unknown inn")
    assert not missing["ok"] and "found 0" in missing["error"], missing
    ok(preserved, "wait", name="スタート", type="Button")
    ok(preserved, "quit")
    assert preserved.wait(timeout=15) == 0 and other.is_running()

    p, client = launch("force")
    adventure(p)
    children = client.children(recursive=True)
    assert children, "expected a running engine"
    reply = ok(p, "force-quit")
    assert reply == dict(pid=client.pid, exited=True), reply
    assert_exited(p, client, children)
    assert other.is_running()
    print("force-quit during adventure: passed", flush=True)

    p, client = launch("quit")
    adventure(p)
    children = client.children(recursive=True)
    ok(p, "quit")
    assert_exited(p, client, children)
    assert other.is_running()
    print("quit fallback during adventure: passed", flush=True)

    p, client = launch("eof")
    adventure(p)
    children = client.children(recursive=True)
    p.stdin.close()
    assert_exited(p, client, children)
    assert other.is_running()
    print("EOF fallback during adventure: passed", flush=True)

    p, attached = start("-ProcessId", other.pid)
    assert attached.pid == other.pid
    assert not request(p, "open-screen", screen="inn", inn="Shutdown inn")["ok"]
    reply = request(p, "force-quit")
    assert not reply["ok"] and other.is_running(), reply
    ok(p, "quit")
    assert p.wait(timeout=15) == 0 and other.is_running()
    p, attached = start("-ProcessId", other.pid, "-AllowForceQuit")
    ok(p, "force-quit")
    assert_exited(p, other, [])
    print("keep-open and attach opt-in: passed", flush=True)
finally:
    # Emergency cleanup is limited to the exact fixture processes created above.
    for p in sessions:
        if p.poll() is None:
            if not p.stdin.closed:
                p.stdin.close()
            try:
                p.wait(timeout=10)
            except subprocess.TimeoutExpired:
                p.kill()
                p.wait(timeout=5)
    for client in clients:
        if client.is_running():
            client.kill()
            client.wait(timeout=5)

print("Inspector shutdown verified:", base)

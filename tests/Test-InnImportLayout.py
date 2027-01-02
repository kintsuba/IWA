"""Check the inn import prompt, placeholder and path field in real IWA."""
import json
from collections import Counter
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import Image

root = Path(__file__).resolve().parents[1]
app = Path(sys.argv[1]).resolve()
dark = "--dark" in sys.argv
large = "--large-text" in sys.argv
scratch = root / "out" / ("inn-import-ui-" + ("dark-large-" if dark and large else "") + uuid.uuid4().hex[:8])
inns = scratch / "Inns"
scenarios = scratch / "Scenario"
inns.mkdir(parents=True)
scenarios.mkdir()
settings = scratch / "settings.json"
config = dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False, OpenLastInn=False,
              DarkMode=dark, ShareDiscordActivity=False)
if large:
    config.update({role: {"scale": 1.5} for role in ("input", "dialog", "button", "heading")})
settings.write_text(json.dumps(config), encoding="utf8")
placeholder = r"例　C:\CardWirthPy\Yado\風の宿"
field_name = "移行元の宿フォルダー"
with subprocess.Popen(["powershell.exe", "-NoProfile", "-File", str(root/"Inspect-IWA.ps1"),
    "-Executable", str(app), "-InnDirectory", str(inns), "-ScenarioDirectory", str(scenarios),
    "-FontSettings", str(settings)], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
    text=True, encoding="utf8", cwd=root) as p:
    ready = json.loads(p.stdout.readline())
    assert ready["ready"], ready
    print("artifacts:", scratch, flush=True)

    def req(command, **kw):
        p.stdin.write(json.dumps(dict(command=command, **kw))+"\n")
        p.stdin.flush()
        r = json.loads(p.stdout.readline())
        assert r["ok"], (command, kw, r)
        return r.get("result")

    def act(name, kind="Button"):
        req("wait", name=name, type=kind)
        req("activate", name=name, type=kind)

    def capture(label, wide):
        time.sleep(.55)
        view = req("state", bounds=True, text=True)
        controls = view["controls"]
        field = next(c for c in controls if c["name"] == field_name and c["type"] == "Edit")
        b, win = field["bounds"], view["window"]
        x,y,w,h = map(round, (b["x"]-win["x"], b["y"]-win["y"], b["width"], b["height"]))
        # The expanded dialog should have room for a full path at wide widths.
        if wide:
            assert w >= 565, (label, (x,y,w,h))
        assert x >= 0 and x+w <= win["width"] and y >= 0 and y+h <= win["height"], (label, b, win)
        path = scratch/(label+".png")
        req("screenshot", path=str(path))
        pixels = Image.open(path).convert("RGB")
        # Only the main action receives the accent, and only when it is enabled.
        def accent_count(name):
            b = next(c["bounds"] for c in controls if c["name"] == name and c["type"] == "Button")
            a,t,w2,h2=map(round,(b["x"]-win["x"], b["y"]-win["y"], b["width"], b["height"]))
            counts=Counter(pixels.crop((a+3,t+3,a+w2-3,t+h2-3)).getdata())
            return sum(n for rgb,n in counts.items() if all(abs(x-y)<=2 for x,y in zip(rgb,(236,164,175) if dark else (121,45,58))))
        confirm_enabled = next(c["enabled"] for c in controls if c["name"]=="内容を確認" and c["type"]=="Button")
        assert accent_count("キャンセル") < 40, label
        assert (accent_count("内容を確認") > 1000) == confirm_enabled, (label, confirm_enabled)
        base = pixels.getpixel((x+w-18, y+5))
        rows = []
        # Avoid both the frame and the clear-text control at the end.
        for yy in range(y+3, y+h-3):
            count = 0
            for xx in range(x+6, min(x+w-46, x+435)):
                delta = sum(a-b for a,b in zip(pixels.getpixel((xx,yy)),base))/3
                if (delta > 32 if dark else delta < -32):
                    count += 1
            if count > 2:
                rows.append(yy)
        assert rows, (label, (x,y,w,h), base)
        offset = (rows[0]+rows[-1])/2 - (y+h/2)
        print(label, "field", (x,y,w,h), "glyph offset", offset, flush=True)
        return offset, controls

    try:
        req("resize", width=1100, height=760)
        act("スタート")
        act("宿をインポート")
        req("wait", name=field_name, type="Edit")
        for width,height in ((1100,760), (650,540)):
            req("resize", width=width, height=height)
            req("set", name=field_name, type="Edit", value="")
            empty, controls = capture(f"{width}-empty",width==1100)
            empty_height = next(c["bounds"]["y"] for c in controls if c.get("name")=="フォルダーを選択" and c["type"]=="Button")
            assert not next(c for c in controls if c["name"]=="内容を確認" and c["type"]=="Button")["enabled"]
            explanation = next(c for c in controls if "Py-Reboot、Classic、NEXTの宿を取り込めます。" in c["name"])
            assert "ClassicとNEXTは試験対応です。" in explanation["name"]
            assert "Environment.xml または Environment.wyd" in explanation["name"]
            if large and width == 650:
                # When the instructions exceed the available height, only they scroll.
                req("scroll", name="取り込みの説明", percent=100)
                scrolled, _ = capture(f"{width}-instructions-end",False)
                assert abs(empty-scrolled)<=2.5
            req("set", name=field_name, type="Edit", value=placeholder)
            typed, controls = capture(f"{width}-typed",width==1100)
            typed_height = next(c["bounds"]["y"] for c in controls if c.get("name")=="フォルダーを選択" and c["type"]=="Button")
            assert abs(empty_height-typed_height)<=1,(width,empty_height,typed_height)
            assert next(c for c in controls if c["name"]=="内容を確認" and c["type"]=="Button")["enabled"]
            assert abs(empty)<=3.5 and abs(typed)<=3.5 and abs(empty-typed)<=2.5,(width,empty,typed)
        act("キャンセル")
        time.sleep(.8)
        req("wait", name="宿をインポート", type="Button")
        print("Inn import dialog width, instructions, input alignment and cancel verified.", flush=True)
    except Exception:
        try:
            req("screenshot", path=str(scratch/"failure.png"))
            (scratch/"failure.json").write_text(json.dumps(req("state",bounds=True,text=True),ensure_ascii=False),encoding="utf8")
        except Exception: pass
        raise
    finally:
        assert req("force-quit")["exited"] is True
        p.wait(timeout=15)

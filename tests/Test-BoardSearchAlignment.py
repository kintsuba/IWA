"""Check the scenario search placeholder and typed glyphs in real IWA screenshots."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from zipfile import ZipFile
from PIL import Image

root = Path(__file__).resolve().parents[1]
app = Path(sys.argv[1]).resolve()
dark = "--dark" in sys.argv
large = "--large-text" in sys.argv
scratch = root / "out" / ("board-search-" + ("dark-large-" if dark and large else "") + uuid.uuid4().hex[:8])
inns = scratch / "Inns"
scenarios = scratch / "Scenario"
inns.mkdir(parents=True)
scenarios.mkdir()
config = dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False, OpenLastInn=False, DarkMode=dark)
if large:
    config["input"] = {"scale": 1.5}
settings = scratch / "settings.json"
settings.write_text(json.dumps(config), encoding="utf8")
(inns / "test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn", version=7, name="検索確認の宿",
    party=dict(money=0, backpack=[], members=[dict(name="冒険者", coupons={}, level=1)]),
    adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=1)), encoding="utf8")
with ZipFile(scenarios / "probe.wsn", "w") as z:
    z.writestr("Summary.xml", '<Summary dataVersion="4"><Property><Name>検索確認</Name><Author>検証</Author><StartAreaId>1</StartAreaId></Property></Summary>')
    z.writestr("Area/Area1.xml", '<Area><Property><Id>1</Id></Property></Area>')

with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),
    "-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),
    "-FontSettings",str(settings)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root) as p:
    ready=json.loads(p.stdout.readline()); assert ready["ready"],ready
    print("artifacts:",scratch,flush=True)
    def req(command, **kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline());assert r.get("ok"),(command,kw,r)
        return r.get("result")
    def act(name, kind="Button"):
        req("wait",name=name,type=kind);req("activate",name=name,type=kind);time.sleep(.25)
    def capture(label):
        time.sleep(.6)
        view=req("state",text=True,bounds=True)
        field,=[c for c in view["controls"] if c.get("name")=="シナリオを検索" and c["type"]=="Edit"]
        b=field["bounds"];win=view["window"]
        x,y,w,h=map(round,(b["x"]-win["x"],b["y"]-win["y"],b["width"],b["height"]))
        path=scratch/(label+".png");req("screenshot",path=str(path))
        with Image.open(path) as im:
            # Skip the magnifier, field frame, and the clear button at the right.
            pixels=im.convert("RGB")
            left=x+36;right=min(x+w-46,x+365)
            base=pixels.getpixel((right-2,y+5))
            rows=[]
            for yy in range(y+3,y+h-3):
                # Enlarged placeholder bounds can extend past the bottom border.
                if max(abs(a-b) for a,b in zip(pixels.getpixel((x+3,yy)),base))>2:
                    continue
                n=0
                for xx in range(left,right):
                    rgb=pixels.getpixel((xx,yy))
                    delta=sum(a-b for a,b in zip(rgb,base))/3
                    if (delta>32 if dark else delta < -32): n+=1
                if n>2: rows.append(yy)
            assert rows,(label,(x,y,w,h),base)
            center=(rows[0]+rows[-1])/2
            offset=center-(y+h/2)
            print(label, "field", (x,y,w,h), "glyph bounds", (rows[0],rows[-1]), "offset", offset,flush=True)
            # UIA may include the protruding placeholder text line in the
            # edit's bounds. Check the painted input background instead, and
            # verify the adjacent controls do not move while typing.
            fill_rows=[yy for yy in range(y,min(pixels.height,y+h+5))
                       if max(abs(a-b) for a,b in zip(pixels.getpixel((x+3,yy)),base))<=2]
            assert fill_rows,(label,base)
            filter_y=next(c["bounds"]["y"] for c in view["controls"] if c.get("name")=="絞り込み" and c["type"]=="Button")
            sort_y=next(c["bounds"]["y"] for c in view["controls"] if c.get("name")=="並び順" and c["type"] in ("Button","ComboBox"))
            return offset,(fill_rows[-1]-fill_rows[0]+1,filter_y,sort_y)
    try:
        req("resize",width=1100,height=760)
        act("スタート");act("検索確認の宿","ListItem");act("入る");act("貼紙を見る")
        req("wait",name="シナリオを検索",type="Edit")
        for width,height in ((1100,760),(650,540)):
            req("resize",width=width,height=height)
            req("set",name="シナリオを検索",type="Edit",value="")
            placeholder,empty_height=capture(f"{width}-empty")
            req("set",name="シナリオを検索",type="Edit",value="作品名・作者で検索")
            typed,typed_height=capture(f"{width}-typed")
            assert all(abs(a-b)<=1 for a,b in zip(empty_height,typed_height)),(width,empty_height,typed_height)
            assert abs(placeholder)<=3 and abs(typed)<=3 and abs(placeholder-typed)<=2.5,(width,placeholder,typed)
        req("set",name="シナリオを検索",type="Edit",value="検索確認")
        req("wait",name="検索確認",type="ListItem")
        print("Placeholder and input vertically centered; search still works.",flush=True)
    finally:
        assert req("force-quit")["exited"] is True

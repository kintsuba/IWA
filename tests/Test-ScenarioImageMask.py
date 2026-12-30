"""Run real IWA against opaque and alpha PNG card/talker fixtures (requires Pillow)."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import Image, ImageDraw

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
scratch = root / "out" / ("scenario-image-mask-" + uuid.uuid4().hex[:8])
scenario = scratch / "Scenarios" / "画像マスク検証"
material = scenario / "Material"
material.mkdir(parents=True)
(scenario / "Area").mkdir()
inns = scratch / "Inns"
inns.mkdir()
settings = scratch / "settings.json"
settings.write_text(json.dumps(dict(PlayMusic=False, PlayEffects=False, InnAutoSave=False,
                                    OpenLastInn=False, ShareDiscordActivity=False)), encoding="utf8")

GREEN = (0, 255, 0)
ORANGE = (255, 96, 0)
YELLOW = (255, 255, 0)
PINK = (255, 0, 255)
CYAN = (0, 230, 230)
BACKGROUND = (16, 87, 173)
MARKER = (240, 20, 80)


def indexed(path, transparency=None):
    image = Image.new("P", (74, 94), 0)
    first = GREEN if transparency is None else YELLOW
    image.putpalette(list(first + MARKER + PINK) + [0] * (768 - 9))
    draw = ImageDraw.Draw(image)
    draw.rectangle((16, 16, 57, 77), fill=1)
    if transparency is not None:
        draw.rectangle((26, 31, 47, 62), fill=2)
        image.save(path, transparency=transparency)
    else:
        image.save(path)


indexed(material / "opaque.png")
indexed(material / "trns.png", transparency=2)
rgba = Image.new("RGBA", (74, 94), ORANGE + (255,))
ImageDraw.Draw(rgba).rectangle((16, 16, 57, 77), fill=MARKER + (255,))
rgba.save(material / "rgba.png")  # Explicit alpha channel; even an opaque corner is intentional.
partial = rgba.copy()
ImageDraw.Draw(partial).rectangle((26, 31, 47, 62), fill=PINK + (0,))
partial.save(material / "partial.png")
Image.new("RGB", (632, 420), BACKGROUND).save(material / "bg.png")
user = Image.new("RGB", (74, 94), CYAN)
ImageDraw.Draw(user).rectangle((16, 16, 57, 77), fill=MARKER)
user.save(scratch / "user.png")
(inns / "test.json").write_text(json.dumps(dict(
    format="reiwa-cardwirth-inn", version=7, name="画像試験の宿",
    party=dict(money=0, backpack=[], members=[dict(name="冒険者", coupons={}, level=1,
         registration=dict(id=1, profile=dict(sex="男性", age="若者", aptitude="標準型", traits=[],
                                              portrait=str(scratch / "user.png"))))]),
    adventurers=[], gossips=[], completion_stamps=[], last_adventurer_id=1,
)), encoding="utf8")
(scenario / "Summary.xml").write_text('''<Summary dataVersion="4"><Property><Name>画像マスク検証</Name>
<Author>検証用</Author><Description>画像</Description><Level min="1" max="3"/><StartAreaId>1</StartAreaId>
</Property></Summary>''', encoding="utf8")
menu = []
for n, (name, path) in enumerate((("不透明PNG", "opaque"), ("RGBA", "rgba"), ("tRNS", "trns"),
                                 ("部分透過RGBA", "partial"), ("冒険者画像", "user"))):
    talk = (f'<Talk type="Message" path="Material/{path}.png"><Text>{name}</Text></Talk>'
            if path != "user" else '<Talk type="Dialog" targetm="Random"><Dialogs><Dialog><Text>冒険者画像</Text></Dialog></Dialogs></Talk>')
    image = path if path != "user" else "rgba"
    menu.append(f'''<MenuCard><Property><Name>{name}</Name><ImagePath>Material/{image}.png</ImagePath>
<Location left="{20+n*118}" top="60"/><Size scale="100%"/></Property><Events><Event><Ignitions><Number>1</Number></Ignitions>
<Contents>{talk}</Contents></Event></Events></MenuCard>''')
(scenario / "Area" / "01.xml").write_text('''<Area dataVersion="4"><Property><Id>1</Id><Name>画像検証</Name></Property>
<BgImages><BgImage mask="False"><ImagePath>Material/bg.png</ImagePath><Location left="0" top="0"/>
<Size width="632" height="420"/></BgImage></BgImages><MenuCards spreadtype="Custom">'''
    + ''.join(menu) + '</MenuCards></Area>', encoding="utf8")

with subprocess.Popen(["powershell.exe", "-NoProfile", "-File", str(root / "Inspect-IWA.ps1"),
                       "-Executable", str(app), "-InnDirectory", str(inns),
                       "-ScenarioDirectory", str(scenario.parent), "-FontSettings", str(settings)],
                      stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf8", cwd=root) as p:
    ready = json.loads(p.stdout.readline())
    assert ready["ready"], ready
    def req(command, **kwargs):
        p.stdin.write(json.dumps(dict(command=command, **kwargs)) + "\n")
        p.stdin.flush()
        r = json.loads(p.stdout.readline())
        assert r.get("ok"), (command, kwargs, r)
        return r.get("result")
    def activate(name, kind="Button"):
        req("wait", name=name, type=kind)
        req("activate", name=name, type=kind)
    def take(label):
        # Give the async image decode, animation and compositor time to settle.
        time.sleep(1.0)
        file = scratch / (label + ".png")
        req("screenshot", path=str(file))
        with Image.open(file) as image:
            return dict((rgb, count) for count, rgb in image.convert("RGB").getcolors(20_000_000))
    try:
        req("resize", width=1200, height=800)
        activate("スタート")
        activate("画像試験の宿", "ListItem")
        activate("入る")
        activate("貼紙を見る")
        activate("依頼を受ける")
        req("wait", name="不透明PNG", type="Button")
        colors = take("cards")
        assert colors.get(GREEN,0) == 0, ("opaque menu card must mask", colors.get(GREEN))
        assert colors.get(ORANGE,0) > 100, "RGBA corner disappeared"
        assert colors.get(YELLOW,0) > 100, "tRNS opaque corner disappeared"
        assert colors.get(PINK,0) == 0, "intrinsic transparent pixels became opaque"
        assert colors.get(BACKGROUND,0) > 10000, "unmasked background disappeared"
        for name, color, expected in (("不透明PNG",GREEN,False), ("RGBA",ORANGE,True), ("tRNS",YELLOW,True),
                                     ("部分透過RGBA",ORANGE,True), ("冒険者画像",CYAN,False)):
            activate(name)
            req("wait", name="OK", type="Button")
            colors = take(name)
            # Menu cards hide during dialogue. The user portrait also appears on the party row,
            # so its case is checked in the screen region above the character row below.
            if name == "冒険者画像":
                with Image.open(scratch / (name + ".png")) as im:
                    head = im.convert("RGB").crop((0, 0, im.width, int(im.height * .62)))
                    colors = dict((rgb,count) for count,rgb in head.getcolors(20_000_000))
            assert (colors.get(color,0)>100) == expected, (name, color, colors.get(color,0))
            assert colors.get(PINK,0)==0, (name, "intrinsic transparency changed")
            assert colors.get(MARKER,0)>100, (name, "art not rendered")
            activate("OK")
            req("wait", name=name, type="Button")
    finally:
        assert req("force-quit")["exited"];p.wait(timeout=15)
print(f"Scenario image masks verified: {scratch}")

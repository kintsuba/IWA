"""Compare actual visible glyph bounds with their containing button or row.

UI Automation provides only layout boxes. The PNG detects font-specific optical
misalignment that those boxes and VerticalAlignment.Center cannot detect.
"""
import json
from collections import Counter
from PIL import Image


def check(directory, profile, dark):
    view = json.loads((directory / (profile + ".json")).read_text(encoding="utf8"))
    pixels = Image.open(directory / (profile + ".png")).convert("RGB")
    win = view["window"]
    controls = view["controls"]
    errors = []

    def bounds(control):
        b = control["bounds"]
        x, y, w, h = map(round, (b["x"]-win["x"], b["y"]-win["y"], b["width"], b["height"]))
        return x, y, x+w, y+h

    def points(rect, light):
        x, y, right, bottom = rect
        return [(xx, yy) for yy in range(y, bottom) for xx in range(x, right)
                if ((sum(pixels.getpixel((xx, yy)))/3 > 100) if light
                    else (sum(pixels.getpixel((xx, yy)))/3 < 135))]

    def middle(items):
        assert items, (profile, "no pixels detected")
        ys = [y for _, y in items]
        return (min(ys)+max(ys))/2

    def verify(label, expected, *actual):
        offsets = [round(value-expected, 1) for value in actual]
        pair = round(max(actual)-min(actual), 1)
        print(profile, label, "offsets", offsets, "difference", pair, flush=True)
        if any(abs(off)>2.5 for off in offsets) or pair>2.0:
            errors.append((label, offsets, pair))

    for row in (c for c in controls if c["type"]=="ListItem"):
        x,y,right,bottom = bounds(row)
        verify(row["name"], (y+bottom-1)/2,
               middle(points((x+8,y+4,right-8,bottom-4), dark)))

    for name, caption in (("宿を新規作成", "新規"), ("宿をインポート", "取込"), ("入る", "入る")):
        button = next(c for c in controls if c["name"]==name and c["type"]=="Button")
        text = next(c for c in controls if c["name"]==caption and c["type"]=="Text")
        x,y,right,bottom = bounds(button)
        split = bounds(text)[0]-2
        light = dark or name=="入る"
        label = middle(points((split,y+3,right-3,bottom-3),light))
        slots = [label]
        if profile != "mouse":
            slots.append(middle(points((x+3,y+3,split,bottom-3),light)))
            if name == "入る":
                # The primary button has a solid burgundy background and ivory
                # glyph, so its circular badge exposes jagged bitmap reduction.
                # Measure partial coverage as well as peak contrast to catch
                # both undersampling and overly faded icons.
                colors = Counter(pixels.crop((x+3,y+3,split,bottom-3)).getdata())
                background = colors.most_common(1)[0][0]
                foreground = (255,245,223)
                contrast = sum(foreground)-sum(background)
                coverage = [(max(0,min(1,(sum(rgb)-sum(background))/contrast)), count)
                            for rgb,count in colors.items()]
                total = sum(count for alpha,count in coverage if alpha > .01)
                partial = sum(count for alpha,count in coverage if .01 < alpha < .99)
                ratio = partial/total
                peak = max(alpha for alpha,_ in coverage)
                print(profile, "icon partial coverage", round(ratio,2), "peak", round(peak,2), flush=True)
                assert ratio >= .65 and peak >= .90, (profile, "aliased or faded badge", ratio, peak)
        verify(name,(y+bottom-1)/2,*slots)

    for button in (c for c in controls if c["type"]=="Button" and
                   (c["name"] in ("タイトルに戻る","設定") or c["name"].endswith("の管理"))):
        x,y,right,bottom = bounds(button)
        light = dark or button["name"]=="設定"
        ink = points((x+2,y+2,right-2,bottom-2),light)
        slots = []
        if profile != "mouse":
            columns = sorted({xx for xx,_ in ink})
            # The icon at the right is separated from the shortcut by a gap.
            gap = max(zip(columns,columns[1:]), key=lambda pair: pair[1]-pair[0])
            assert gap[1]-gap[0]>=3, (profile,button["name"],gap)
            slots.append(middle([(xx,yy) for xx,yy in ink if xx<=gap[0]]))
            ink = [(xx,yy) for xx,yy in ink if xx>=gap[1]]
        slots.append(middle(ink))
        if button["name"] == "タイトルに戻る":
            heading = next(c for c in controls if c["name"]=="宿の選択" and c["type"]=="Text")
            slots.append(middle(points(bounds(heading), dark)))
        verify(button["name"],(y+bottom-1)/2,*slots)

    assert not errors, (profile, errors)

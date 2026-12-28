"""Check the actual bright pixels in the status bar, not element line boxes."""
from PIL import Image


def check_balance_alignment(view, image_path, prefix="Inn", shared_visible=True):
    win = view["window"]
    controls = view["controls"]
    image = Image.open(image_path).convert("RGB")
    def rect(control):
        b = control["bounds"]
        return tuple(round(v) for v in (b["x"]-win["x"], b["y"]-win["y"], b["width"], b["height"]))
    reference = next((c for c in controls if c["type"]=="Button" and c["name"]=="資金の振り分け"), None)
    if reference is None:
        reference = next(c for c in controls if c["type"]=="Button" and c["name"]=="設定")
    _, y, _, h = rect(reference)
    center = y+(h-1)/2
    label = next(c for c in controls if c["type"]=="Text" and c["id"]==prefix+("SharedMoney" if shared_visible else "PartyMoney"))
    _, fy, _, fh = rect(label)
    if reference["name"]=="設定" and fy+fh/2 < y:
        # In the two-row bar there is no allocation button alongside the
        # adventure balance. Read the actual bar's upper boundary at its
        # blank left margin and derive the upper row from the lower controls.
        bottom_start = min(rect(c)[1] for c in controls if c["type"]=="Button" and "bounds" in c
                           and abs(rect(c)[1]-y)<6)
        bar_top = y
        base = image.getpixel((12, y+h//2))
        while bar_top>0 and image.getpixel((12,bar_top-1))==base:
            bar_top-=1
        center = (bar_top+4+bottom_start-4-1)/2
        print("two-row balance center", center,flush=True)
    glyph_centers = []
    for identifier in (("共有資金", prefix+"SharedMoney") if shared_visible else ()) + ("パーティ所持金", prefix+"PartyMoney"):
        text = next((c for c in controls if c["type"]=="Text" and (c["name"]==identifier or c["id"]==identifier)), None)
        if text is None:
            assert identifier in ("パーティ所持金", prefix+"PartyMoney"), (identifier,view)
            continue
        x,y,w,h=rect(text)
        rows = [yy for yy in range(max(0,y-2), min(image.height,y+h+2))
                if any(sum(image.getpixel((xx,yy)))/3 > 135 for xx in range(max(0,x),min(image.width,x+w)))]
        assert rows,(identifier,rect(text))
        actual=(min(rows)+max(rows))/2
        offset=actual-center
        glyph_centers.append(actual)
        print("status glyph", identifier, "center offset", offset, flush=True)
        assert abs(offset)<=2.5, (identifier,offset)
    assert max(glyph_centers)-min(glyph_centers)<=2.0,glyph_centers

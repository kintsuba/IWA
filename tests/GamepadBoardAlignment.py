"""Check rendered centers of scenario board controller hints, not UIA line boxes."""
import json
from PIL import Image

def check_board_prompts(directory, profile, dark):
    view=json.loads((directory/("prompts-"+profile+".json")).read_text(encoding="utf8"))
    im=Image.open(directory/("prompts-"+profile+".png")).convert("RGB")
    win=view["window"]
    def rect(c):
        b=c["bounds"]
        return (round(b["x"]-win["x"]),round(b["y"]-win["y"]),
                round(b["x"]-win["x"]+b["width"]),round(b["y"]-win["y"]+b["height"]))
    def control(name, kind):
        return next(c for c in view["controls"] if c["name"]==name and c["type"]==kind)
    def center(rectangle, light):
        x,y,r,b=rectangle
        points=[yy for xx in range(x,r) for yy in range(y,b)
                if ((sum(im.getpixel((xx,yy)))/3>125) if light else (sum(im.getpixel((xx,yy)))/3<135))]
        assert points,(profile,rectangle,"no rendered ink")
        return (min(points)+max(points))/2
    for name in ("宿へ戻る","パーティー確認","詳細" if dark else "依頼を受ける","設定"):
        x,y,r,b=rect(control(name,"Button"))
        light=dark or name in ("依頼を受ける","設定")
        label=next((c for c in view["controls"] if c["name"]==name and c["type"]=="Text"),None)
        if label is None: split=(x+r)//2
        else: split=rect(label)[0]-2
        left=center((x+3,y+3,split,b-3),light)
        right=center((split,y+3,r-3,b-3),light)
        expected=(y+b-1)/2
        offsets=(round(left-expected,1),round(right-expected,1))
        print(profile, name, "visible centers",offsets,flush=True)
        assert max(abs(o) for o in offsets)<=2.5 and abs(left-right)<=2,(profile,name,offsets)
    x,y,r,b=rect(control("シナリオを検索","Edit"))
    stick=center((x+3,y+3,x+31,b-3),dark)
    search=center((x+33,y+3,x+64,b-3),dark)
    assert abs(stick-search)<=2.5,(profile,"search hint",stick,search)

    scope=next(c for c in view["controls"] if c.get("id")=="ScenarioFolderTab") if not dark else control("表示する作品","ComboBox")
    x,y,r,b=rect(scope)
    scope_hint=center((x-28,y+2,x-1,b-2),dark)
    assert abs(scope_hint-(y+b-1)/2)<=2.5,(profile,"scope hint",scope_hint,(y+b-1)/2)

    x,y,r,b=rect(control("並び順","Button" if dark else "ComboBox"))
    sort_hint=center((x-28,y+2,x-1,b-2),dark)
    assert abs(sort_hint-(y+b-1)/2)<=2.5,(profile,"sort hint",sort_hint,(y+b-1)/2)

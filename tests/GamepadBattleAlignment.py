"""Compare the rendered optical centers of battle button and footer prompts."""
import json
from PIL import Image

def check_battle_prompts(directory, profile, dark):
    view=json.loads((directory/('hand-'+profile+'.json')).read_text(encoding='utf8'))
    im=Image.open(directory/('hand-'+profile+'.png')).convert('RGB')
    win=view['window']
    def rect(c):
        b=c['bounds']
        return (round(b['x']-win['x']),round(b['y']-win['y']),
                round(b['x']-win['x']+b['width']),round(b['y']-win['y']+b['height']))
    def control(name, kind):
        return next(c for c in view['controls'] if c['name']==name and c['type']==kind)
    def extent(rectangle, light):
        x,y,r,b=rectangle
        points=[yy for xx in range(x,r) for yy in range(y,b)
                if (sum(im.getpixel((xx,yy)))/3>165 if light else sum(im.getpixel((xx,yy)))/3<115)]
        assert points,(profile,rectangle,'no rendered ink')
        return min(points),max(points)
    def center(rectangle, light):
        lo,hi=extent(rectangle,light)
        return (lo+hi)/2
    def by_id(id):
        return next(c for c in view['controls'] if c['id']==id)
    for label in ('逃げる','行動開始'):
        x,y,r,b=rect(control(label,'Button'))
        tx,ty,tr,tb=rect(control(label,'Text'))
        light=dark or label=='行動開始'
        glyph=center((x+4,y+4,tx-1,b-4),light)
        text=center((tx,y+4,tr,b-4),light)
        expected=(y+b-1)/2
        assert max(abs(glyph-expected),abs(text-expected))<=2.5 and abs(glyph-text)<=2,(profile,label,glyph,text,expected)
    for label in ('冒険者','決定','詳細','盤面確認'):
        x,y,r,b=rect(control(label,'Text'))
        # Mincho has a taller line box even though its rendered ink stays
        # within the glyph tile. Exclude the adjoining header/card border.
        mid=(y+b)//2
        glyph=center((x-(57 if label=='冒険者' else 29),mid-12,x-2,mid+13),dark)
        text=center((x,mid-12,r,mid+13),dark)
        assert abs(glyph-text)<=2,(profile,label,glyph,text)
    # Compare visible ink in the compacted Mincho header and badge against
    # adjacent buttons, not against the original Gothic font's line box.
    x,y,r,b=rect(by_id("BattlePrompt"))
    _,button_y,_,button_b=rect(by_id("BattleEscape"))
    assert abs(center((x,y,r,b),dark)-(button_y+button_b-1)/2)<=2.5,(profile,"hand header")
    spans=[extent(rect(by_id(id)),dark) for id in ("BattleRoundName","BattleRoundLabel")]
    _,button_y,_,button_b=rect(by_id("BattleRoundToggle"))
    assert abs((min(lo for lo,_ in spans)+max(hi for _,hi in spans))/2-(button_y+button_b-1)/2)<=2.5,(profile,"round badge")
    print(profile,'battle prompt optical centers passed',flush=True)

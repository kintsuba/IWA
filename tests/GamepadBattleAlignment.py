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
    def center(rectangle, light):
        x,y,r,b=rectangle
        points=[yy for xx in range(x,r) for yy in range(y,b)
                if (sum(im.getpixel((xx,yy)))/3>165 if light else sum(im.getpixel((xx,yy)))/3<115)]
        assert points,(profile,rectangle,'no rendered ink')
        return (min(points)+max(points))/2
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
        glyph=center((x-(57 if label=='冒険者' else 29),y-4,x-2,b+3),dark)
        text=center((x,y-3,r,b+3),dark)
        assert abs(glyph-text)<=2,(profile,label,glyph,text)
    print(profile,'battle prompt optical centers passed',flush=True)

"""Verify classic background masks in IWA, optionally using local original scenery.

The optional scenario directory is read-only. No third-party assets are bundled.
"""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import uuid
from PIL import Image, ImageDraw

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT.parent/"CardWirthRE"/"tests"))
from background_inheritance import binary_cells
from coupon_roundtrip import write_summary, write_classic_area
from dialogue import field,node,number
from next_combat_cards import classic_combat_menu,classic_image,classic_message

KEY=(33,255,0)
BASE=(38,84,168)
MARKER=(232,45,70)

def synthetic(root):
    folder=root/"MaskCheck"
    write_summary(folder,40000,"Background mask regression")
    Image.new("RGB",(632,420),BASE).save(folder/"Base.bmp")
    img=Image.new("RGB",(609,393),KEY)
    ImageDraw.Draw(img).rectangle((100,30,500,55),fill=MARKER)
    img.save(folder/"Mask.bmp")
    menu=classic_combat_menu("Unmasked",node(5,"",[],number(2)),520,classic_image())
    for id,mask in ((1,True),(2,False)):
        write_classic_area(folder,classic_message("Masked" if mask else "Unmasked"),[menu] if mask else [],area_id=id)
        path=folder/f"Area{id}.wid"
        data=path.read_bytes()
        default=(number(1)+number(0)*2+number(40632)+number(420)+field("Black.bmp")+bytes(1)+field("")+bytes(1))
        assert data.endswith(default)
        path.write_bytes(data[:-len(default)]+binary_cells(
            (("Base",0,632,False,""),("Mask",0,609,mask,"")),is_next=False))
    return folder

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("app",type=Path)
    parser.add_argument("engine",type=Path)
    parser.add_argument("--scenario",type=Path,help="Existing local directory of the shop scenario (optional)")
    args=parser.parse_args()
    run=ROOT/"out"/("background-cell-mask-"+uuid.uuid4().hex[:8])
    inns=run/"Inns";inns.mkdir(parents=True)
    scenario=args.scenario.resolve() if args.scenario else synthetic(run/"Scenario")
    settings=run/"settings.json"
    settings.write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,
                                      OpenLastInn=False,ShareDiscordActivity=False)),encoding="utf8")
    (inns/"test.json").write_text(json.dumps(dict(format="reiwa-cardwirth-inn",version=7,name="Mask test",
        party=dict(money=4000,backpack=[],members=[dict(name="Test",coupons={},level=6)]),
        adventurers=[],gossips=[],completion_stamps=[],last_adventurer_id=1)),encoding="utf8")
    env={**os.environ,"CARDWIRTHRE_ENGINE":str(args.engine.resolve())}
    p=subprocess.Popen(["powershell.exe","-NoProfile","-File",str(ROOT/"Inspect-IWA.ps1"),
        "-Executable",str(args.app.resolve()),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenario.parent),
        "-FontSettings",str(settings)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=ROOT,env=env)
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw),ensure_ascii=False)+"\n");p.stdin.flush()
        reply=json.loads(p.stdout.readline());assert reply.get("ok"),(command,reply)
        return reply.get("result")
    def act(name,kind="Button"):
        req("wait",name=name,type=kind);req("activate",name=name,type=kind);time.sleep(.3)
    def proceed():
        deadline=time.monotonic()+12
        while time.monotonic()<deadline:
            view=req("state",text=True)
            for c in view["controls"]:
                if c.get("type")=="Button" and c.get("enabled") and c.get("name") in ("OK","ＯＫ"):
                    req("activate",name=c["name"],type="Button");time.sleep(.4);return
            time.sleep(.2)
        raise AssertionError("No continuation button")
    def shot(label):
        time.sleep(.8)
        path=run/(label+".png");req("screenshot",path=str(path))
        with Image.open(path) as im:
            colors=im.convert("RGB").getcolors(10_000_000)
            assert colors is not None
            return {c:n for n,c in colors}
    try:
        assert json.loads(p.stdout.readline())["ready"]
        req("resize",width=1100,height=760)
        act("スタート");act("Mask test","ListItem");act("入る");act("貼紙を見る");act("依頼を受ける")
        proceed()
        if args.scenario:
            req("wait",name="居合投擲",type="Button")
            req("wait",name="死神の愛撫",type="Button")
            masked=shot("actual-knife-shop")
            assert masked.get(KEY,0)<20,("green image visible",masked.get(KEY,0))
            print("Original knife shop: masked green absent, original menu visible",run,flush=True)
        else:
            req("wait",name="Unmasked",type="Button")
            masked=shot("masked")
            assert masked.get(KEY,0)==0,masked.get(KEY)
            assert masked.get(BASE,0)>10000 and masked.get(MARKER,0)>100,masked.get(BASE)
            act("Unmasked")
            # Control: an unmasked copy of the same source must remain opaque.
            unmasked=shot("unmasked")
            assert unmasked.get(KEY,0)>10000,unmasked.get(KEY)
            print("Classic masked/unmasked cells verified",run,flush=True)
    except Exception:
        try:
            req("screenshot",path=str(run/"failure.png"))
            (run/"failure-state.json").write_text(json.dumps(req("state",text=True),ensure_ascii=False),encoding="utf8")
        except Exception:
            pass
        raise
    finally:
        try:
            exited=req("force-quit");assert exited["exited"];print("force-quit",exited,flush=True)
        finally:
            p.stdin.close();p.wait(timeout=15)

if __name__=="__main__":
    main()

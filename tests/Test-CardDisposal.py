"""Single-card disposal UI: isolated save, exact quote, cancellation, preservation and pad route."""
import argparse, json, os, subprocess, time, uuid
from pathlib import Path

p=argparse.ArgumentParser(description=__doc__)
p.add_argument("app",type=Path)
p.add_argument("--baseline",action="store_true")
p.add_argument("--narrow",action="store_true")
p.add_argument("--dark",action="store_true")
p.add_argument("--large-text",action="store_true")
p.add_argument("--pad",action="store_true")
p.add_argument("--right-menu",action="store_true",help="Also inspect the right-click action menu.")
args=p.parse_args()
root=Path(__file__).resolve().parents[1]
run=root/"out"/("inventory-disposal-"+uuid.uuid4().hex[:8])
inns=run/"Inns";inns.mkdir(parents=True)
scenarios=run/"Scenario";scenarios.mkdir()
cfg=run/"settings.json"
cfg.write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=True,DarkMode=args.dark,
    OpenLastInn=False,ShareDiscordActivity=False)),encoding="utf8")
fonts=run/"fonts.json"
fonts.write_text(json.dumps({r:dict(scale=1.5) for r in ("dialog","heading","body","input","status","button","menuItem","cardCaption","listItem","listDetail")} if args.large_text else {}),encoding="utf8")
padfile=run/"pad.txt";padfile.touch()
def item(ident,name,quantity,rarity="Normal",uses=2,maximum=3):
    return dict(kind="classic_item",id=ident,name=name,quantity=quantity,origin=str(run/"missing-source"),
        wsn=dict(image=[],xml=f'<ItemCard dataVersion="4"><Property><Id>{ident}</Id><Name>{name}</Name><Description>売却検証用の薬草です。</Description><UseLimit max="{maximum}">{uses}</UseLimit><Price>101</Price><Premium>{rarity}</Premium></Property></ItemCard>'))
fixture=dict(format="reiwa-cardwirth-inn",version=8,name="売却確認の宿",
    party=dict(money=120,backpack=[item(1,"薬草",3),item(2,"保護札",1,"Premium"),item(3,"予備薬",1)],
               members=[dict(name="冒険者",level=3,coupons={})]),shared_money=200,adventurers=[],
    storage=[item(4,"保管薬",2)],gossips=[],completion_stamps=[],last_adventurer_id=0)
save=inns/"test.json";save.write_text(json.dumps(fixture,ensure_ascii=False),encoding="utf8")
with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(args.app.resolve()),
        "-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],
        stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",cwd=root,
        env=dict(os.environ,IWA_PAD_TEST_INPUT=str(padfile))) as proc:
    ready=json.loads(proc.stdout.readline());assert ready["ready"],ready
    print("artifacts:",run,flush=True)
    def req(command,**kw):
        proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush()
        r=json.loads(proc.stdout.readline());assert r["ok"],(command,kw,r);return r.get("result")
    def act(name=None,type="Button",id=None):
        q=dict(id=id) if id else dict(name=name,type=type)
        req("wait",**q);req("activate",**q)
    def wait(name=None,type="Button",id=None,until="enabled"):
        q=dict(id=id) if id else dict(name=name,type=type)
        req("wait",until=until,**q)
    def shot(name):
        req("screenshot",path=str(run/(name+".png")))
    def state():
        return req("state",text=True,bounds=True)
    def pad(action):
        for attempt in range(30):
            try:
                with padfile.open("a",encoding="utf8") as stream:stream.write(action+"\n")
                break
            except PermissionError:
                if attempt==29:raise
                time.sleep(.05)
        time.sleep(.35)
    def open_menu(id):
        if args.pad:
            req("focus",id=id);pad("Accept")
            wait(id="InventoryDisposalMenu")
            req("focus",id="InventoryDisposalMenu");pad("Accept")
        else:
            act(id=id);wait(id="InventoryDisposalMenu");act(id="InventoryDisposalMenu")
        wait(id="InventoryDisposal-discard",until="visible")
    def read():
        return json.loads(save.read_text(encoding="utf-8-sig"))
    def right_click(id):
        v=state();b=next(c["bounds"] for c in v["controls"] if c["id"]==id);w=v["window"]
        req("right-click",x=round(b["x"]+b["width"]/2-w["x"]),y=round(b["y"]+b["height"]/2-w["y"]))
    try:
        req("resize",width=550 if args.narrow else 1600,height=600 if args.narrow else 900)
        act("スタート");act("売却確認の宿",type="ListItem");act("入る");act("荷物袋")
        wait(id="inventory-bag-item-0");shot("inventory-initial")
        before=save.read_bytes()
        if args.baseline:
            act(id="inventory-bag-item-0");wait("冒険者に渡す");shot("detail-before")
            assert save.read_bytes()==before
            if args.right_menu:
                req("key",key="Escape");wait("冒険者に渡す",until="absent")
                right_click("inventory-bag-item-0");act("カードの操作")
                wait("複数選択",type="MenuItem");shot("menu-before")
            print("PASS baseline",flush=True)
        else:
            # Pad and pointer routes share the same confirmation dialog.
            if args.right_menu:
                right_click("inventory-bag-item-0");act("カードの操作")
                wait(id="InventoryDisposal-sell");shot("right-menu")
                req("key",key="Escape");wait(id="InventoryDisposal-sell",until="absent")
            open_menu("inventory-bag-item-0");shot("operations")
            if args.pad:
                req("focus",id="InventoryDisposal-sell");pad("Accept")
            else:act(id="InventoryDisposal-sell")
            wait("売却");wait("キャンセル");shot("sell-quote")
            labels=[c["name"] for c in state()["controls"] if c["type"]=="Text"]
            assert any("33 spで売却" in s for s in labels),labels
            assert any("120 → 153 sp" in s for s in labels),labels
            assert any("3枚のうち1枚" in s for s in labels),labels
            if args.pad:pad("Back")
            else:act("キャンセル")
            wait("キャンセル",until="absent")
            assert save.read_bytes()==before
            open_menu("inventory-bag-item-0")
            act(id="InventoryDisposal-sell");wait("売却");act("売却")
            wait("売却",until="absent")
            until=time.monotonic()+5
            while read()["party"]["money"]!=153 and time.monotonic()<until:time.sleep(.1)
            saved=read()
            assert saved["party"]["money"]==153 and saved["party"]["backpack"][0]["quantity"]==2 and saved["shared_money"]==200,saved
            shot("sold")
            open_menu("inventory-bag-item-0");act(id="InventoryDisposal-discard");wait("破棄")
            shot("discard-confirm")
            assert any("代金は受け取れません" in c["name"] for c in state()["controls"] if c["type"]=="Text")
            act("破棄");wait("破棄",until="absent")
            until=time.monotonic()+5
            while read()["party"]["backpack"][0]["quantity"]!=1 and time.monotonic()<until:time.sleep(.1)
            saved=read()
            assert saved["party"]["money"]==153 and saved["party"]["backpack"][0]["quantity"]==1
            open_menu("inventory-bag-item-1")
            wait(id="InventoryDisposal-sell",until="disabled")
            wait(id="InventoryDisposal-discard",until="disabled");shot("premium-protected")
            pad("Back")
            wait(id="InventoryDisposal-sell",until="absent")
            act("宿へ戻る");wait("貼紙を見る");shot("inn-after")
            assert read()["party"]["money"]==153
            print("PASS card disposal",flush=True)
    except Exception:
        try:
            shot("failure");(run/"failure.json").write_text(json.dumps(state(),ensure_ascii=False),encoding="utf8")
        except Exception:pass
        raise
    finally:
        assert req("force-quit")["exited"]

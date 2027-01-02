"""Single-card disposal UI: isolated save, exact quote, cancellation, preservation and pad route."""
import argparse, json, os, subprocess, time, uuid
from pathlib import Path

p=argparse.ArgumentParser(description=__doc__)
p.add_argument("app",type=Path)
p.add_argument("--baseline",action="store_true")
p.add_argument("--layout-only",action="store_true",help="Capture card action layout without changing the save.")
p.add_argument("--layout-before",action="store_true",help="Capture legacy layout without asserting uniformity.")
p.add_argument("--functional-only",action="store_true",help="Avoid screenshots/state snapshots while a transient popup is open (layout checked separately).")
utility = p.add_mutually_exclusive_group()
utility.add_argument("--utility",action="store_true",help="Exercise premium disposal in normal, utility and debug modes.")
utility.add_argument("--utility-legacy",action="store_true",help="New IWA with pre-utility-disposal RE; no premium override should appear.")
p.add_argument("--narrow",action="store_true")
p.add_argument("--dark",action="store_true")
p.add_argument("--large-text",action="store_true")
p.add_argument("--pad",action="store_true")
p.add_argument("--right-menu",action="store_true",help="Also inspect the right-click action menu.")
p.add_argument("--context-key",action="store_true",help="Open the card context with Shift+F10 instead of moving the system pointer.")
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
def item(ident,name,quantity,rarity="Normal",uses=2,maximum=3,star=0):
    return dict(kind="classic_item",id=ident,name=name,quantity=quantity,origin=str(run/"missing-source"),
        wsn=dict(image=[],xml=f'<ItemCard dataVersion="4"><Property><Id>{ident}</Id><Name>{name}</Name><Description>売却検証用の薬草です。</Description><UseLimit max="{maximum}">{uses}</UseLimit><Price>101</Price><Premium>{rarity}</Premium><Star>{star}</Star></Property></ItemCard>'))
fixture=dict(format="reiwa-cardwirth-inn",version=8,name="売却確認の宿",
    party=dict(money=120,backpack=[item(1,"薬草",3),item(2,"保護札",1,"Premium"),item(3,"予備薬",1)],
               members=[dict(name="冒険者",level=3,coupons={})]),shared_money=200,adventurers=[],
    storage=[item(4,"保管薬",2)],gossips=[],completion_stamps=[],last_adventurer_id=0)
if args.utility or args.utility_legacy:
    fixture["party"]["backpack"][1]["quantity"]=2
    fixture["party"]["backpack"].append(item(5,"スター付きプレミア",1,"Premium",star=1))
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
        # UIA visibility can precede the composition frame of a popup.
        # Allow its opening animation to complete before visual evidence.
        if name in ("operations","premium-protected","right-menu","menu-before","detail-protected","detail-before"):
            if args.functional_only:return
            time.sleep(.35)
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
        # Dialog Closed is raised before its asynchronous ShowAsync continuation
        # releases the mutation gate. The back button is enabled when that
        # continuation has finished; the presence of the card is not sufficient.
        wait("宿へ戻る")
        if args.pad:
            req("focus",id=id);wait(id=id,until="focused");pad("Accept")
        else:
            act(id=id)
        wait(id="InventoryDisposalMenu")
        # Every open, including the centered card with top placement, must
        # expose this footer within the visible window at enlarged fonts.
        if not args.functional_only:
            v=state();bounds=next(c["bounds"] for c in v["controls"] if c["id"]=="InventoryDisposalMenu")
            window=v["window"]
            assert bounds["height"] >= 32 and bounds["y"] >= window["y"] and bounds["y"]+bounds["height"] <= window["y"]+window["height"],(bounds,window)
        if id=="inventory-bag-item-1":shot("detail-protected")
        if args.pad:
            req("focus",id="InventoryDisposalMenu");wait(id="InventoryDisposalMenu",until="focused");pad("Accept")
        else:
            act(id="InventoryDisposalMenu")
        wait(id="InventoryDisposal-discard",until="visible")
    def read():
        return json.loads(save.read_text(encoding="utf-8-sig"))
    def right_click(id):
        if args.context_key:
            # Native key dispatch requires that the isolated test window is
            # active, unlike UIA focus alone.
            window=state()["window"]
            req("left-click",x=round(window["width"]/2),y=58)
            req("focus",id=id);wait(id=id,until="focused")
            req("key",key="F10",shift=True)
            return
        v=state();b=next(c["bounds"] for c in v["controls"] if c["id"]==id);w=v["window"]
        req("right-click",x=round(b["x"]+b["width"]/2-w["x"]),y=round(b["y"]+b["height"]/2-w["y"]))
    try:
        req("resize",width=550 if args.narrow else 1600,height=600 if args.narrow else 900)
        act("スタート");act("売却確認の宿",type="ListItem");act("入る");act("荷物袋")
        wait(id="inventory-bag-item-0");shot("inventory-initial")
        before=save.read_bytes()
        if args.layout_only:
            act(id="inventory-bag-item-0");wait(id="InventoryDisposalMenu")
            time.sleep(.15)
            view=state(); controls=view["controls"]
            names=("カード置場に1枚預ける","冒険者に渡す","売却・破棄")
            rows=[next(c for c in controls if c["type"]=="Button" and c["name"]==name) for name in names]
            bounds=[r["bounds"] for r in rows]; print("action bounds",json.dumps(bounds),flush=True)
            (run/"action-layout.json").write_text(json.dumps(dict(window=view["window"],bounds=bounds)),encoding="utf8")
            shot("action-layout")
            if not args.layout_before:
                for key in ("x","width","height"):
                    assert max(b[key] for b in bounds)-min(b[key] for b in bounds)<=2,(key,bounds)
                assert min(b["height"] for b in bounds)>=39,bounds
            act(id="InventoryDisposalMenu");wait(id="InventoryDisposal-sell");shot("operations")
            act(id="InventoryDisposal-discard");wait("破棄");wait("キャンセル");shot("discard-confirm")
            act("キャンセル");wait("キャンセル",until="absent");wait("宿へ戻る")
            assert save.read_bytes()==before
            if not args.layout_before:
                # Both destinations are peers. Only their outlines use the selection colour.
                from PIL import Image
                from collections import Counter
                edge = (169,194,155) if args.dark else (82,97,77)
                window = view["window"]
                with Image.open(run/"action-layout.png") as capture:
                    image = capture.convert("RGB")
                    for index,b in enumerate(bounds):
                        x,y = round(b["x"]-window["x"]),round(b["y"]-window["y"])
                        w,h = round(b["width"]),round(b["height"])
                        pixels = Counter(image.crop((x,y,x+w,y+h)).getdata())
                        outline = sum(n for rgb,n in pixels.items() if max(abs(v-ref) for v,ref in zip(rgb,edge))<=2)
                        assert (outline>w/2)==(index<2), (names[index],outline)
                        for fill in ((121,45,58),(236,164,175),edge):
                            assert pixels[fill]<w*h/4, (names[index],fill,pixels[fill])
            print("PASS action layout and cancel",flush=True)
            raise SystemExit(0)
        if args.utility or args.utility_legacy:
            def return_inn():
                pad("Back");wait(id="InventoryDisposal-discard",until="absent")
                act("宿へ戻る");wait(id="InnOperationMenu")
            def toggle(id):
                act(id="InnOperationMenu");act(id=id)
                wait(id=id,until="absent");wait("荷物袋")
                act("荷物袋");wait(id="inventory-bag-item-1")
            def protected(index=1):
                open_menu(f"inventory-bag-item-{index}")
                wait(id="InventoryDisposal-sell",until="disabled")
                wait(id="InventoryDisposal-discard",until="disabled")
            def utility_menu():
                open_menu("inventory-bag-item-1")
                wait(id="InventoryDisposal-sell",until="disabled")
                wait(id="InventoryDisposal-discard")
            def discard(accept,label):
                act(id="InventoryDisposal-discard");wait("破棄");wait("キャンセル");shot(label)
                assert any("プレミアカードを破棄します" in c["name"] for c in state()["controls"] if c["type"]=="Text")
                act("破棄" if accept else "キャンセル")
                wait("破棄",until="absent");wait("宿へ戻る")
            protected();shot("premium-normal");return_inn()
            toggle("ToggleUtilityMode")
            if args.utility_legacy:
                protected();shot("premium-utility-legacy");return_inn()
                toggle("ToggleDebugMode")
                protected();shot("premium-debug-legacy")
                assert save.read_bytes()==before
                print("PASS premium protection with old engine",flush=True)
                raise SystemExit(0)
            utility_menu();shot("premium-utility")
            discard(False,"utility-cancel-confirm")
            assert save.read_bytes()==before
            utility_menu();discard(True,"utility-discard-confirm")
            state_after=read()
            assert state_after["party"]["money"]==120 and state_after["shared_money"]==200
            assert state_after["party"]["backpack"][1]["quantity"]==1
            # Additional protection must not be waived by premium permission.
            protected(3);shot("utility-star-protected");return_inn()
            toggle("ToggleUtilityMode")
            protected();shot("premium-normal-restored");return_inn()
            toggle("ToggleDebugMode")
            utility_menu();shot("premium-debug")
            discard(True,"debug-discard-confirm")
            state_after=read()
            assert state_after["party"]["money"]==120 and state_after["shared_money"]==200
            assert all(row["name"]!="保護札" for row in state_after["party"]["backpack"])
            assert any(row["name"]=="スター付きプレミア" for row in state_after["party"]["backpack"])
            print("PASS utility and debug premium discard",flush=True)
            raise SystemExit(0)
        if args.baseline:
            act(id="inventory-bag-item-0");wait("冒険者に渡す");wait(id="InventoryDisposalMenu",until="absent");shot("detail-before")
            assert save.read_bytes()==before
            if args.right_menu or args.context_key:
                req("key",key="Escape");wait("冒険者に渡す",until="absent")
                right_click("inventory-bag-item-0");act("カードの操作")
                wait("複数選択",type="MenuItem");shot("menu-before")
            print("PASS baseline",flush=True)
        else:
            # Pad and pointer routes share the same confirmation dialog.
            if args.right_menu or args.context_key:
                # Exercise this entry point itself (rather than immediately
                # switching to the separate card-detail flyout).
                right_click("inventory-bag-item-0");act("カードの操作")
                wait(id="InventoryDisposal-sell");wait(id="InventoryDisposal-discard")
                if args.context_key:
                    req("focus",id="InventoryDisposal-sell");wait(id="InventoryDisposal-sell",until="focused")
                    req("key",key="Enter")
                else:
                    shot("right-menu");act(id="InventoryDisposal-sell")
                wait("売却");wait("キャンセル");shot("right-sell-quote")
                labels=[c["name"] for c in state()["controls"] if c["type"]=="Text"]
                assert any("33 SPで売却" in name for name in labels),labels
                act("キャンセル");wait("キャンセル",until="absent");wait("宿へ戻る")
                assert save.read_bytes()==before
                print("PASS context-menu quote and cancellation",flush=True)
                raise SystemExit(0)
            open_menu("inventory-bag-item-0");shot("operations")
            if args.pad:
                req("focus",id="InventoryDisposal-sell");wait(id="InventoryDisposal-sell",until="focused");pad("Accept")
            else:act(id="InventoryDisposal-sell")
            wait("売却");wait("キャンセル");shot("sell-quote")
            labels=[c["name"] for c in state()["controls"] if c["type"]=="Text"]
            assert any("33 SPで売却" in s for s in labels),labels
            assert any("120 → 153 SP" in s for s in labels),labels
            assert any("3枚のうち1枚" in s for s in labels),labels
            if args.pad:pad("Back")
            else:act("キャンセル")
            wait("キャンセル",until="absent")
            wait("宿へ戻る")
            wait(id="inventory-bag-item-0",until="focused")
            assert save.read_bytes()==before
            open_menu("inventory-bag-item-0")
            act(id="InventoryDisposal-sell");wait("売却");act("売却")
            wait("売却",until="absent")
            wait("宿へ戻る")
            until=time.monotonic()+5
            while read()["party"]["money"]!=153 and time.monotonic()<until:time.sleep(.1)
            saved=read()
            assert saved["party"]["money"]==153 and saved["party"]["backpack"][0]["quantity"]==2 and saved["shared_money"]==200,saved
            shot("sold")
            open_menu("inventory-bag-item-0");act(id="InventoryDisposal-discard");wait("破棄")
            shot("discard-confirm")
            assert any("代金は受け取れません" in c["name"] for c in state()["controls"] if c["type"]=="Text")
            act("破棄");wait("破棄",until="absent")
            wait("宿へ戻る")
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

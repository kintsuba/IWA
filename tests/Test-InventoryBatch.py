"""End-to-end multi-selection using an isolated inn and real long-press input."""
import json
from collections import Counter
from PIL import Image
from pathlib import Path
import subprocess
import sys
import time
import uuid

root=Path(__file__).resolve().parents[1]
app=Path(sys.argv[1]).resolve()
dark="--dark" in sys.argv
resize_only="--resize-only" in sys.argv
large_text="--large-text" in sys.argv
wide_width=1440 if large_text else 1120
run=root/"out"/("inventory-batch-"+uuid.uuid4().hex[:8])
inns=run/"Inns";inns.mkdir(parents=True)
scenarios=run/"Scenario";scenarios.mkdir()
cfg=run/"settings.json"
cfg.write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,InnAutoSave=False,DarkMode=dark,
    OpenLastInn=False,ShareDiscordActivity=False)),encoding="utf8")
fonts=run/"fonts.json"
fonts.write_text(json.dumps({role:dict(scale=1.5) for role in
    ("dialog","body","heading","button","status","input","cardCaption","menuItem","listItem","listDetail")} if large_text else {}),encoding="utf8")
# Generate valid, distinct synthetic Classic cards using RE's test fixture writer.
sys.path.insert(0,str(root.parent/"CardWirthRE"/"tests"))
from next_combat_cards import classic_combat_card, life_motion
def card(name,qty,idx):
    data=classic_combat_card(3,name,2,life_motion(0,0,2),card_id=idx)
    return dict(kind="classic_item",id=idx,name=name,quantity=qty,origin=str(run),classic_wid=list(data))
fixture=dict(format="reiwa-cardwirth-inn",version=8,name="一括移動確認の宿",last_adventurer_id=2,
    party=dict(money=1000,backpack=[card("薬A",2,1),card("薬B",1,2),card("薬C",5,3),card("薬D",1,4)],
               members=[dict(name="低レベル",level=1,coupons={}),dict(name="高レベル",level=10,coupons={})]),
    shared_money=0,adventurers=[],storage=[card("保管薬",2,5)])
if resize_only:
    fixture["storage"].append(card("保管薬B",1,6))
    fixture["party"]["members"][0]["items"]=[{k:v for k,v in card(name,1,idx).items() if k!="kind"}
        for name,idx in (("所有薬A",7),("所有薬B",8))]
(inns/"test.json").write_text(json.dumps(fixture,ensure_ascii=False),encoding="utf8")

with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),
    "-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),
    "-FontSettings",str(fonts)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,
    encoding="utf8",cwd=root) as p:
    ready=json.loads(p.stdout.readline());assert ready["ready"],ready
    print("artifacts:",run,flush=True)
    def req(command,**kw):
        p.stdin.write(json.dumps(dict(command=command,**kw))+"\n");p.stdin.flush()
        r=json.loads(p.stdout.readline());assert r["ok"],(command,kw,r)
        return r.get("result")
    def state():
        # UIA may briefly lose a node while a dropdown or flyout is being removed.
        for i in range(6):
            try: return req("state",text=True,bounds=True)
            except AssertionError as error:
                if "null-valued expression" not in str(error) or i==5: raise
                time.sleep(.15)
    def wait_for(predicate,label):
        end=time.monotonic()+10
        while time.monotonic()<end:
            view=state()
            if predicate(view["controls"]): return view
            time.sleep(.16)
        raise AssertionError((label,[(c["name"],c["id"],c["type"]) for c in view["controls"]]))
    def act(name=None,kind="Button",id=None):
        q=dict(id=id) if id else dict(name=name,type=kind)
        req("wait",**q);req("activate",**q);time.sleep(.35)
    def point(id,hold=False,by_name=False,right=False):
        time.sleep(.3)
        def match(c):
            return c["type"]=="Button" and c["name" if by_name else "id"]==id and "bounds" in c
        view=wait_for(lambda cs:any(match(c) for c in cs),id)
        b=next(c["bounds"] for c in view["controls"] if match(c))
        w=view["window"]
        x=round(b["x"]+b["width"]/2-w["x"]);y=round(b["y"]+b["height"]/2-w["y"])
        req("right-click" if right else "hold-click" if hold else "left-click",x=x,y=y,**({"milliseconds":850} if hold else {}))
        time.sleep(.35)
    def count(n):
        wait_for(lambda cs:any(c["id"]=="InventoryBatchCount" and c["name"]==f"{n}枚選択中" for c in cs),f"{n} selected")
    def cleared():
        wait_for(lambda cs:not any(c["id"]=="InventoryBatchMove" for c in cs),"selection cleared")
    def ids(loc):
        return {c["id"] for c in state()["controls"] if c["type"]=="Button" and c["id"].startswith("inventory-"+loc+"-")}
    def wait_ids(loc,n):
        return wait_for(lambda cs:sum(c["type"]=="Button" and c["id"].startswith("inventory-"+loc+"-") for c in cs)==n,f"{loc} has {n} rows")
    def shot(name): req("screenshot",path=str(run/(name+".png")))
    def check_marks(label, expected):
        # Check actual painted empty/checked squares as well as the accessible state.
        view=state(); win=view["window"]
        shot(label)
        im=Image.open(run/(label+".png")).convert("RGB")
        for id,mark in expected.items():
            c=next(c for c in view["controls"] if c["id"]==id)
            status=c.get("itemStatus","")
            assert status.startswith("選択中 ")== (mark is True), (id,status,mark)
            assert status.startswith("未選択 ")== (mark is False), (id,status,mark)
            b=c["bounds"]
            x,y,w,h=map(round,(b["x"]-win["x"],b["y"]-win["y"],b["width"],b["height"]))
            pixels=Counter(im.crop((x+round(w*.73),y+round(h*.10),x+w-2,y+round(h*.46))).getdata())
            empty=(243,235,221)
            filled=(82,97,77)
            def amount(rgb):
                return sum(n for p,n in pixels.items() if all(abs(a-b)<=2 for a,b in zip(p,rgb)))
            if mark is None:
                assert amount(empty)<30 and amount(filled)<30,(label,id,amount(empty),amount(filled))
            elif mark:
                assert amount(filled)>50,(label,id,amount(filled))
            else:
                assert amount(empty)>70,(label,id,amount(empty))
    try:
        focused="--checkboxes-only" in sys.argv
        if resize_only:
            # Each case starts with a two-pane layout where the remembered
            # narrow tab is NOT the selected source. All selected cards must
            # remain visible after resizing, or the original bug is possible.
            req("resize",width=wide_width,height=790)
            act("スタート");act("一括移動確認の宿","ListItem");act("入る");act("カード置場")
            wait_ids("bag",4); wait_ids("storage",2)
            req("left-click",x=wide_width//2,y=58);time.sleep(.3)
            def select_pair(location,total):
                first,second=(f"inventory-{location}-item-{i}" for i in (0,1))
                shot(f"resize-{location}-before-selection");point(first,right=True);act("カードの操作");act("複数選択","MenuItem");act(id=second);count(total)
                check_marks(f"resize-{location}-wide",{first:True,second:True})
                req("resize",width=650,height=720)
                wait_for(lambda cs:any(c["id"]==first and c.get("itemStatus", "").startswith("選択中 ") for c in cs),
                         f"{location} remains visible in narrow layout")
                count(total)
                check_marks(f"resize-{location}-narrow",{first:True,second:True})
                hidden="storage" if location=="bag" else "bag"
                wait_ids(hidden,0)
            select_pair("bag",3)
            act("宿のカード置場");cleared();wait_ids("storage",2)
            # Remember the bag as narrow tab while keeping storage on the
            # right of the next wide layout.
            act("共有の荷物袋");req("resize",width=wide_width,height=790)
            wait_ids("bag",4);wait_ids("storage",2)
            select_pair("storage",3)
            act("共有の荷物袋");cleared()
            req("resize",width=wide_width,height=790);wait_ids("storage",2)
            act("仲間の所有カード");act("アイテム");wait_ids("member-0",2)
            req("resize",width=650,height=720);act("共有の荷物袋")
            req("resize",width=wide_width,height=790);wait_ids("member-0",2)
            select_pair("member-0",2)
            # A still-visible selection can be moved normally at narrow width.
            act(id="InventoryBatchMove");cleared();wait_ids("member-0",0)
            act("共有の荷物袋");wait_ids("bag",6)
            shot("resize-pocket-returned")
            print("Bag, storage and pocket selections remain visible when narrowing; tab changes clear them and a visible selection can move.",flush=True)
            raise SystemExit(0)
        req("resize",width=wide_width,height=790)
        act("スタート");act("一括移動確認の宿","ListItem");act("入る")
        act("荷物袋" if focused else "カード置場")
        wait_ids("bag",4)
        if not focused: wait_ids("storage",1)
        check_marks("before-selection",{"inventory-bag-item-0":None,"inventory-bag-item-1":None})
        # UIA navigation does not necessarily activate the window. Focus the blank
        # cover above the cards before measuring a physical mouse hold.
        req("left-click",x=wide_width//2,y=58);time.sleep(.3)
        point("inventory-bag-item-0",True);count(2)
        marks={"inventory-bag-item-0":True,"inventory-bag-item-1":False,"inventory-bag-item-2":False}
        if not focused: marks["inventory-storage-item-0"]=None
        check_marks("checkboxes",marks)
        act(id="inventory-bag-item-1");count(3)
        check_marks("two-checked",{"inventory-bag-item-0":True,"inventory-bag-item-1":True})
        act(id="inventory-bag-item-1");count(2)
        check_marks("unchecked-again",{"inventory-bag-item-0":True,"inventory-bag-item-1":False})
        if focused:
            # Resize with the bag still active; the selection and its boxes must survive.
            req("resize",width=650,height=540);count(2)
            check_marks("narrow-checkboxes",{"inventory-bag-item-0":True,"inventory-bag-item-1":False})
            act(id="inventory-bag-item-0");cleared()
            check_marks("last-unchecked",{"inventory-bag-item-0":None,"inventory-bag-item-1":None})
            print("Checked, unchecked and exit states verified in wide and narrow layouts.",flush=True)
            raise SystemExit(0)
        point("inventory-bag-item-1");count(3)
        shot("selected-bag")
        # A card of a different source cannot be silently added.
        point("inventory-storage-item-0");count(3)
        act(id="InventoryBatchMove");act("カード置場へ預ける","MenuItem")
        wait_ids("bag",2);wait_ids("storage",3);cleared()
        shot("after-storage")
        point("inventory-storage-item-1",True);count(2)
        point("inventory-storage-item-2");count(3)
        act(id="InventoryBatchMove")
        wait_ids("bag",4);wait_ids("storage",1);cleared()
        shot("after-withdraw")
        # 5+1 items cannot fit in a level-one member's three slots.
        point("inventory-bag-item-0",True);count(5)
        point("inventory-bag-item-1");count(6)
        act(id="InventoryBatchMove");act("1. 低レベルに渡す","MenuItem")
        count(6);wait_ids("bag",4)
        wait_for(lambda cs:any("所持欄がいっぱい" in c["name"] for c in cs if c["type"]=="Text"),"capacity explanation")
        shot("capacity-rejected")
        act(id="InventoryBatchClear");cleared()
        # The move destination can be selected from the batch menu even while
        # the storage pane is open; the currently displayed member is irrelevant.
        point("inventory-bag-item-2",True);count(2)
        point("inventory-bag-item-3");count(3)
        act(id="InventoryBatchMove");act("2. 高レベルに渡す","MenuItem")
        wait_ids("bag",2);cleared()
        act("仲間の所有カード")
        point("InventoryPocketMember1")
        act("アイテム");wait_ids("member-1",3)
        shot("after-give")
        point("inventory-member-1-item-0",True);count(1)
        point("inventory-member-1-item-1");count(2)
        act(id="InventoryBatchMove")
        wait_ids("member-1",1);cleared()
        shot("after-return")
        req("resize",width=650,height=540)
        act("共有の荷物袋")
        point("inventory-bag-item-0",True);count(5)
        shot("narrow-selected")
        req("set",name="荷物袋を検索",type="Edit",value="薬C");cleared()
        req("set",name="荷物袋を検索",type="Edit",value="")
        point("inventory-bag-item-0",True);count(5)
        req("key",key="Escape");cleared()
        # Ordinary click still opens the original one-card detail/actions.
        act(id="inventory-bag-item-0")
        wait_for(lambda cs:any(c["type"]=="Button" and ("預ける" in c["name"] or "に渡す" in c["name"]) for c in cs),"single-card action")
        shot("single-card")
        act("宿へ戻る");act("宿を出る")
        act("保存する")
        req("wait",name="入る",type="Button")
        saved=json.loads((inns/"test.json").read_text(encoding="utf-8-sig"))
        assert not saved["party"]["members"][0].get("items",[]), saved
        assert len(saved["party"]["members"][1]["items"])==1
        assert sum(card["quantity"] for card in saved["party"]["backpack"])==8
        assert sum(card["quantity"] for card in saved["storage"])==2
        print("Long press, toggling, cross-source guard, atomic failure, all transfer directions, narrow UI and saved inventory passed.",flush=True)
    except Exception:
        try:
            shot("failure")
            (run/"failure-state.json").write_text(json.dumps(state(),ensure_ascii=False),encoding="utf8")
        except Exception: pass
        raise
    finally:
        assert req("force-quit")["exited"];p.wait(timeout=15)

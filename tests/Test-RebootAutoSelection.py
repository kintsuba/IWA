"""Test experimental auto-selection settings in an isolated real IWA."""
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid

app = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(root.parent/"CardWirthRE"/"tests"))
from reboot_auto_selection import fixture, create_inn

for dark, scale in ((False, 1), (True, 1), (False, 1.5), (True, 1.5)):
    scratch = root/"out"/f"auto-selection-{dark}-{scale}-{uuid.uuid4().hex[:8]}"
    inns=scratch/"Inns"; inns.mkdir(parents=True)
    scenarios=scratch/"Scenario";scenarios.mkdir()
    fixture(scenarios/"probe.wsn")
    inn=inns/"test.json";create_inn(inn)
    data=json.loads(inn.read_text(encoding="utf8"));data["name"]="自動選択の宿"
    inn.write_text(json.dumps(data),encoding="utf8")
    settings=scratch/"settings.json"
    settings.write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,OpenLastInn=False,
        ShareDiscordActivity=False,InnAutoSave=True,DarkMode=dark)),encoding="utf8")
    fonts=scratch/"fonts.json"
    fonts.write_text(json.dumps({role:{"scale":scale} for role in ("body","status","fieldLabel","button","tab","input","cardCaption")}),encoding="utf8")
    with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(app),
        "-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)],
        stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",cwd=root) as proc:
        assert json.loads(proc.stdout.readline())["ready"]
        def req(command,**kw):
            proc.stdin.write(json.dumps(dict(command=command,**kw))+"\n");proc.stdin.flush()
            reply=json.loads(proc.stdout.readline());assert reply["ok"],(command,kw,reply)
            return reply.get("result")
        def act(name=None,kind="Button",id=None):
            query=dict(id=id) if id else dict(name=name,type=kind)
            req("wait",**query);req("activate",**query);time.sleep(.35)
        def shot(name):
            time.sleep(.6);req("screenshot",path=str(scratch/f"{name}.png"))
        def open_settings():
            act("設定")
            req("wait",id="RebootAutoSelection")
        def saved():
            return json.loads(settings.read_text(encoding="utf8")).get("RebootAutoSelection",False)
        try:
            req("resize",width=1100,height=760)
            act("スタート");act("自動選択の宿","ListItem");act("入る")
            open_settings()
            assert not saved()
            shot("wide-off")
            act(id="RebootAutoSelection");shot("wide-on")
            req("resize",width=650,height=540);shot("narrow-on")
            act("キャンセル")
            assert not saved()
            open_settings();shot("narrow-off")
            act(id="RebootAutoSelection");act("保存")
            assert saved(),settings.read_text(encoding="utf8")
            open_settings();shot("reopened-on")
            act("キャンセル")
            if not dark and scale==1:
                req("resize",width=1100,height=760)
                act("貼紙を見る");req("wait",name="Auto selection",type="ListItem")
                act("Auto selection","ListItem");act("依頼を受ける");req("wait",id="BattleStartRound")
                view=req("state",text=True)
                labels=[c["name"] for c in view["controls"] if c.get("id") in ("BattleIntent0","BattleIntent1")]
                assert len(labels)==2 and all("Plain" in label for label in labels),(labels,view)
                shot("battle-auto-selected")
            print("verified",dark,scale,scratch,flush=True)
        finally:
            assert req("force-quit")["exited"];proc.wait(timeout=15)

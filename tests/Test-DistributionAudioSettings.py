"""Settings screen when the release deliberately excludes the optional sound bank."""
import json, subprocess, sys, time, uuid
from pathlib import Path
root=Path(__file__).resolve().parents[1]
app=Path(sys.argv[1]).resolve()
assert not (app.parent/"Audio/Aspirin.sf2").exists(), "Use a bank-free development build"
for dark,large in ((False,False),(True,True)):
    out=root/"out"/("issue9-audio-"+uuid.uuid4().hex[:8])
    inns=out/"Inns"; scenarios=out/"Scenario"
    inns.mkdir(parents=True); scenarios.mkdir()
    (out/"settings.json").write_text(json.dumps(dict(PlayMusic=False,PlayEffects=False,DarkMode=dark,OpenLastInn=False)),encoding="utf8")
    fonts=out/"fonts.json"
    fonts.write_text(json.dumps({r:{"scale":1.5} for r in ("status","body","button","fieldLabel","tab")} if large else {}),encoding="utf8")
    with subprocess.Popen(["powershell.exe","-NoProfile","-File",str(root/"Inspect-IWA.ps1"),"-Executable",str(app),"-InnDirectory",str(inns),"-ScenarioDirectory",str(scenarios),"-FontSettings",str(fonts)], stdin=subprocess.PIPE,stdout=subprocess.PIPE,encoding="utf8",text=True) as p:
        ready=json.loads(p.stdout.readline());assert ready["ready"],ready
        def req(command,**kwargs):
            p.stdin.write(json.dumps(dict(command=command,**kwargs))+"\n");p.stdin.flush()
            r=json.loads(p.stdout.readline());assert r.get("ok"),r
            return r["result"]
        def act(name,typ):req("wait",name=name,type=typ);req("activate",name=name,type=typ);time.sleep(.35)
        try:
            req("resize",width=1100,height=760)
            act("設定","Button");act("サウンド","ListItem")
            groups=[c for c in req("state",text=True,bounds=True)["controls"] if c["name"]=="MIDIの詳細設定"]
            for g in groups:
                try:
                    req("activate",name=g["name"],type=g["type"]);time.sleep(.5)
                    if "音源未設定" in [c["name"] for c in req("state",text=True,bounds=True)["controls"]]: break
                except AssertionError: pass
            for width,height in ((1100,760),(650,540)):
                req("resize",width=width,height=height);time.sleep(.6)
                names=[x["name"] for x in req("state",text=True,bounds=True)["controls"]]
                # UIA scroll pattern: settings dialog content is intentionally scrollable.
                script = r"""
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$proc = Get-Process -Id PID
$window = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
$all = $window.FindAll('Descendants',[System.Windows.Automation.Condition]::TrueCondition)
foreach ($el in $all) {
    if($el.Current.IsOffscreen){continue}
    $impl=$null
    if($el.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern,[ref]$impl) -and $impl.Current.VerticallyScrollable) {
        $impl.SetScrollPercent(-1,100)
    }
}
""".replace("PID",str(ready["pid"]))
                subprocess.run(["powershell.exe","-NoProfile","-Command",script],check=True)
                time.sleep(.5)
                names=[x["name"] for x in req("state",text=True,bounds=True)["controls"]]
                assert "音源未設定" in names,names
                assert "選択を解除" in names,names
                req("screenshot",path=str(out/f"settings-{width}.png"))
            print("PASS",out,flush=True)
        finally:
            assert req("force-quit")["exited"] is True

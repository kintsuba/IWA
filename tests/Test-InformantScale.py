"""Synthetic index cost and cache reuse; never touches installed scenarios or inns."""
import json, os, subprocess, sys, tempfile, time, statistics
from pathlib import Path

engine=Path(sys.argv[1]).resolve()
for count in (1000,3000):
    with tempfile.TemporaryDirectory(prefix="informant-scale-") as directory:
        root=Path(directory)
        for i in range(count):
            work=root/f"quest-{i:04d}"; (work/"SkillCard").mkdir(parents=True)
            (work/"Summary.xml").write_text(f'<Summary dataVersion="4"><Property><Name>Quest {i}</Name><StartAreaId>1</StartAreaId></Property></Summary>',encoding="utf8")
            (work/"SkillCard/01.xml").write_text(f'<SkillCard><Property><Id>1</Id><Name>Skill {i}</Name><Level>1</Level><Description>Recovery</Description><KeyCodes>Heal</KeyCodes></Property></SkillCard>',encoding="utf8")
        db=root/"catalog.sqlite3"
        env=dict(os.environ,CARDWIRTHRE_CATALOG_CACHE=str(db))
        paths=list(root.glob("quest-*/Summary.xml"))
        for pass_no in (1,2):
            start=time.perf_counter(); timings=[]; cached=0; first=None
            with subprocess.Popen([engine],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf8",env=env) as p:
                for path in paths:
                    t=time.perf_counter()
                    p.stdin.write(json.dumps(dict(version=1,command="scenario_card_definitions",path=str(path)))+"\n");p.stdin.flush()
                    reply=json.loads(p.stdout.readline()); r=reply["result"]
                    assert r["partial"] is False and len(r["cards"])==1,reply
                    cached+=r.get("cached")==True
                    timings.append((time.perf_counter()-t)*1000)
                    if first is None:first=timings[-1]
                p.stdin.close(); assert p.wait(timeout=10)==0
            assert cached==(0 if pass_no==1 else count), (count,pass_no,cached)
            print(json.dumps(dict(works=count,pass_no=pass_no,cache_hits=cached,seconds=round(time.perf_counter()-start,3),
                first_ms=round(first,2),request_p95_ms=round(statistics.quantiles(timings,n=20)[18],2),cache_bytes=db.stat().st_size)),flush=True)

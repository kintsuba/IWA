"""Offline release selection, ZIP verification, update and rollback with isolated files."""
from pathlib import Path
import os
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
with tempfile.TemporaryDirectory() as temp:
    work = Path(temp)
    def run(*args):
        subprocess.run(args, cwd=work, check=True)

    run(compiler, "/nologo", "/target:winexe", "/platform:x64", "/codepage:65001",
        "/reference:System.Windows.Forms.dll", "/out:Launcher.exe",
        root / "tools/ReleaseLauncher.cs.txt", root / "DistributionTerms.cs")
    (work / "Test.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
<DefineConstants>REIWA_DISTRIBUTION</DefineConstants></PropertyGroup></Project>""")
    (work / "ReleaseUpdate.cs").write_bytes((root / "ReleaseUpdate.cs").read_bytes())
    (work / "Program.cs").write_bytes((root / "tests/ReleaseUpdateFixture.cs.txt").read_bytes())
    run("dotnet", "run")

    (work / "Rollback.cs").write_text("""
using System;
using System.IO;
class Rollback {
    static void Main() {
        try { ReiWaLauncher.ApplyUpdate(Path.GetFullPath("rollback/.update-11111111111111111111111111111111/CardWirth REIWA"), "old"); }
        catch (IOException) { return; }
        throw new Exception("Expected collision");
    }
}
""")
    run(compiler, "/nologo", "/main:Rollback", "/platform:x64", "/codepage:65001",
        "/reference:System.Windows.Forms.dll", "/out:Rollback.exe", "Rollback.cs",
        root / "tools/ReleaseLauncher.cs.txt", root / "DistributionTerms.cs")
    old = work / "rollback"
    for folder, version in [(old, "old"), (old / (".update-" + "1"*32) / "CardWirth REIWA", "new")]:
        (folder / "App/Inns").mkdir(parents=True)
        for name in ["CardWirth REIWA.exe", "はじめに.txt", "著作権・利用条件.txt",
                     "App/IWA.exe", "App/release-version.txt", "App/Inns/test"]:
            (folder / name).write_text(version)
    (old / "App/Scenario").mkdir()
    (old / "App/Scenario/test").write_text("scenario")
    before = {p:p.read_bytes() for p in old.rglob("*") if p.is_file()}
    run(work / "Rollback.exe")
    assert before == {p:p.read_bytes() for p in old.rglob("*") if p.is_file()}
    print("PASS update rollback")

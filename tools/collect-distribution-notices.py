"""Collect version-pinned notices and audit every file in a clean Windows publish.

No network access. Unknown package versions or files stop packaging. Package
identity is based on byte equality, including files copied by native MSBuild
targets that are absent from IWA.deps.json.
"""
import argparse
from collections import defaultdict
from functools import lru_cache
import hashlib
import json
import os
import re
from pathlib import Path
import shutil

HERE = Path(__file__).resolve().parent
# All runtime packages observed in the clean Windows x64 publish, including
# SDK meta packages and native packages not present in the deps file.
DOTNET = "Microsoft.NETCore.App.Runtime.win-x64/10.0.15"
SDK = "Microsoft.Windows.SDK.NET.Ref/10.0.19041.87"
WEBVIEW = "Microsoft.Web.WebView2/1.0.3719.77"
TOOLKIT = {
    "CommunityToolkit.Common/8.2.1",
    *(f"CommunityToolkit.WinUI.{name}/8.2.251219" for name in (
        "Animations", "Behaviors", "Controls.Primitives", "Controls.SettingsControls",
        "Extensions", "Helpers", "Triggers"
    )),
    "Microsoft.Xaml.Behaviors.WinUI.Managed/3.0.0",
}
WINSDK = {f"Microsoft.WindowsAppSDK{suffix}/2.7.0" for suffix in (
    "", ".Base", ".DWrite", ".Foundation", ".InteractiveExperiences",
    ".Runtime", ".WinUI",
)}
# Toolkit still restores these dependencies via the meta-package. They have
# ExcludeAssets=all and must not contribute any compile/build/runtime assets.
EXCLUDED_PACKAGES = {
    *(f"Microsoft.WindowsAppSDK.{name}/2.7.0" for name in ("AI", "ML", "Search", "Widgets")),
    "Microsoft.Windows.AI.MachineLearning/2.5.96",
    "System.Numerics.Tensors/9.0.0",
}
EXCLUDED_PACKAGE_IDS = {name.split("/")[0].casefold() for name in EXCLUDED_PACKAGES}


def is_excluded_package(name):
    return name.split("/")[0].casefold() in EXCLUDED_PACKAGE_IDS


PACKAGE_FILES = {
    DOTNET: ["LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"],
    WEBVIEW: ["LICENSE.txt", "NOTICE.txt"],
    "Newtonsoft.Json/13.0.1": ["LICENSE.md"],
    **{p: ["license.txt"] for p in WINSDK},
}
for name in ("", ".Base", ".Runtime", ".WinUI"):
    PACKAGE_FILES[f"Microsoft.WindowsAppSDK{name}/2.7.0"].append("NOTICE.txt")

EXISTING = {
    **{p: ["TOOLKIT-LICENSES.txt"] for p in TOOLKIT},
    "DiscordRichPresence/1.6.1.70": ["Discord-LICENSE.txt"],
    "MeltySynth/2.4.1": ["Audio/MeltySynth-LICENSE.txt"],
}
WINUIEX = "WinUIEx/2.9.3"
KNOWN = set(PACKAGE_FILES) | set(EXISTING) | {SDK, WINUIEX}
# SDK-package-generated projections are represented as a reference, not a separate package.
ALIASES = {
    "Microsoft.Web.WebView2.Core.Projection/1.0.3719.77": WEBVIEW,
}
PRODUCT_FILES = {
    "IWA.exe", "IWA.dll", "IWA.pri", "IWA.deps.json", "IWA.runtimeconfig.json",
    "versions.json", "cardwirth-engine.exe", "LICENSE-IWA.txt",
    "LICENSE-CardWirthRE.txt", "THIRD-PARTY-SOURCE-RE.txt",
    "THIRD-PARTY-NOTICES-RE.txt", "TOOLKIT-LICENSES.txt", "Discord-LICENSE.txt",
    "DiscordApplicationId.txt", "Audio/MeltySynth-LICENSE.txt", "Audio/SoundFont.txt",
}
# Never added by the release packager. Audio is an explicit optional asset only.
EXCLUDED = {"IWA.pdb", "Audio/Aspirin.sf2"}


@lru_cache(maxsize=None)
def sha(path: Path) -> str:
    with path.open("rb") as stream:
        h = hashlib.sha256()
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            h.update(chunk)
        return h.hexdigest()


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def package_dir(roots, name):
    ident, version = name.split("/")
    for root in roots:
        folder = root / ident.lower() / version
        if folder.is_dir():
            return folder
    raise ValueError(f"Missing resolved NuGet package: {name}")


def copy_notice(source, dest):
    if not source.is_file() or source.stat().st_size == 0:
        raise ValueError(f"Missing required notice: {source.name}")
    if source.is_symlink():
        raise ValueError(f"Unexpected linked notice: {source.name}")
    dest.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, dest)
    return {"file": dest.name, "sha256": sha(dest)}


def audit_pad_prompts(build):
    """Match the clean publish to the checked-in CC0 asset manifest."""
    relative = "Assets/PadPrompts"
    source = HERE.parent / relative
    published = build / relative
    manifest = source / "source.json"
    if sha(published / "source.json") != sha(manifest):
        raise ValueError("Changed gamepad artwork manifest")
    data = read_json(manifest)
    if (data["author"], data["name"], data["version"], data["license"]) != (
        "Kenney", "Input Prompts", "1.5A", "CC0-1.0"
    ):
        raise ValueError("Unexpected gamepad artwork source or license")
    expected = {"source.json": sha(manifest)}
    for entry in data["files"]:
        name = entry["file"]
        if not re.fullmatch(r"[A-Za-z0-9_-]+\.(svg|txt)", name) or name in expected:
            raise ValueError(f"Invalid gamepad artwork name: {name}")
        expected[name] = entry["sha256"].lower()
    if "LICENSE-Kenney.txt" not in expected:
        raise ValueError("Missing gamepad artwork license")
    for name, digest in expected.items():
        path = published / name
        if not path.is_file() or path.is_symlink() or sha(path) != digest:
            raise ValueError(f"Missing or changed gamepad artwork: {name}")
    return {f"{relative}/{name}": digest for name, digest in expected.items()}


def collect(build, assets_file, sdk_licenses, output):
    sha.cache_clear()
    deps = read_json(build / "IWA.deps.json")
    assets = read_json(assets_file)
    roots = [Path(p) for p in assets["packageFolders"]]
    target = [v for k, v in assets["targets"].items() if k.endswith("/win-x64")]
    if len(target) != 1:
        raise ValueError("Expected exactly one Windows x64 restore target")
    target = target[0]
    for name, info in target.items():
        if not is_excluded_package(name):
            continue
        if name not in EXCLUDED_PACKAGES:
            raise ValueError(f"Review excluded package version: {name}")
        for kind, entries in info.items():
            if kind in {"type", "dependencies"}:
                continue
            # NuGet represents disabled asset groups with a placeholder (_._).
            if not isinstance(entries, dict) or any(Path(p).name != "_._" for p in entries):
                raise ValueError(f"Excluded package has active restore assets: {name} ({kind})")
    used = set()
    for name, info in deps["libraries"].items():
        if info["type"] == "project":
            if name != "IWA/1.0.0":
                raise ValueError(f"Unexpected project: {name}")
            continue
        package = name.removeprefix("runtimepack.")
        if info["type"] == "reference":
            if package not in ALIASES:
                raise ValueError(f"Review unrecognized reference: {package}")
            package = ALIASES[package]
        if is_excluded_package(package):
            raise ValueError(f"Excluded package appears in publish dependencies: {package}")
        if package not in KNOWN:
            raise ValueError(f"Review unrecognized package/version: {package}")
        if info["type"] == "package" and package not in target:
            raise ValueError(f"Publish/restore graph mismatch: {package}")
        used.add(package)
    # Include all known SDK subpackages: some contain only build targets, others
    # copy framework/native files without being listed in the deps manifest.
    used |= WINSDK & target.keys()
    package_roots = {p: package_dir(roots, p) for p in used}
    candidates = defaultdict(list)
    for p in sorted(set(target) | used):
        if p not in package_roots:
            package_roots[p] = package_dir(roots, p)
        folder = package_roots[p]
        # assets.json lists concrete files from the installed package. The SDK
        # runtime packs may not appear there, so enumerate those packs.
        names = assets["libraries"].get(p, {}).get("files")
        paths = (folder / name for name in names) if names else folder.rglob("*")
        for path in paths:
            if path.is_file():
                candidates[path.name.lower()].append((p, path))
    pad_prompts = audit_pad_prompts(build)
    inventory = []
    for path in sorted(build.rglob("*")):
        if not path.is_file():
            continue
        rel = path.relative_to(build).as_posix()
        if path.is_symlink():
            raise ValueError(f"Unexpected linked publish file: {rel}")
        if rel in EXCLUDED:
            continue
        if rel in pad_prompts:
            inventory.append({"file": rel, "sha256": pad_prompts[rel], "source": "Kenney Input Prompts 1.5A (CC0-1.0)"})
            continue
        if rel in PRODUCT_FILES:
            inventory.append({"file": rel, "sha256": sha(path), "source": "REIWA"})
            continue
        matches = []
        for p, candidate in candidates[path.name.lower()]:
            if candidate.stat().st_size == path.stat().st_size and sha(candidate) == sha(path):
                matches.append((p, candidate))
        if not matches:
            raise ValueError(f"Unrecognized publish file: {rel}")
        if any(is_excluded_package(p) for p, _ in matches) and not any(p in KNOWN for p, _ in matches):
            raise ValueError(f"Excluded package file in publish output: {rel}")
        unknown = {p for p, _ in matches} - KNOWN
        if unknown and not any(p in KNOWN for p, _ in matches):
            raise ValueError(f"Review publish file {rel}: {sorted(unknown)}")
        # Duplicate native files may exist in two SDK subpackages. Record each
        # byte-identical reviewed origin rather than guessing one.
        origins = [{"package": p, "path": c.relative_to(package_roots[p]).as_posix()}
                   for p, c in sorted(matches) if p in KNOWN]
        used.update(o["package"] for o in origins)
        inventory.append({"file": rel, "sha256": sha(path), "sources": origins})
    if output.exists():
        raise ValueError("Notice output already exists; use a fresh build/output")
    output.mkdir(parents=True)
    notices = {}
    for name in sorted(used):
        # The existing license files already travel with the application.
        if name in EXISTING:
            files = EXISTING[name]
            for f in files:
                if not (build / f).is_file() or not (build / f).stat().st_size:
                    raise ValueError(f"Missing existing notice: {f}")
            notices[name] = [{"file": f"../{f}", "sha256": sha(build / f)} for f in files]
            continue
        dest = output / name
        if name == SDK:
            sdk_terms = HERE / "distribution-licenses/Windows-SDK-License.rtf"
            if sha(sdk_terms) != "dd07eb178e00c6bba4148457fc00ff77cd4887eb521d504186fe59c9ec8bbe62":
                raise ValueError("Windows SDK license must match the reviewed official original")
            sources = [sdk_terms,
                       sdk_licenses / "sdk_third_party_notices.rtf",
                       HERE / "distribution-licenses/CsWinRT-LICENSE.txt"]
        elif name == WINUIEX:
            sources = [HERE / "distribution-licenses/WinUIEx-2.9.3-LICENSE.txt"]
        else:
            sources = [package_roots[name] / f for f in PACKAGE_FILES[name]]
        notices[name] = []
        for source in sources:
            entry = copy_notice(source, dest / source.name)
            entry["file"] = f"{name}/{entry['file']}"
            notices[name].append(entry)
    # A machine-readable receipt is useful for comparing the final ZIP, not
    # just the source tree. Do not include user-specific filesystem paths.
    manifest = {
        "target": "win-x64",
        "packages": notices,
        "excluded_packages": sorted(EXCLUDED_PACKAGES & target.keys()),
        "files": inventory,
        "sources": {
            SDK: "https://learn.microsoft.com/en-us/legal/windows-sdk/redist#microsoftwindowssdknetref",
            WINUIEX: "https://github.com/dotMorten/WinUIEx/blob/72f2975d2a237c0d7ad1113fe617d5894e66feb6/LICENSE",
            "CsWinRT": "https://github.com/microsoft/CsWinRT/blob/master/LICENSE",
        },
    }
    (output / "inventory.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    # Versioned terms receipt: not tied to application binaries or build IDs.
    # It changes when the terms or their relevant source hashes change.
    terms = [
        "CardWirth REIWA 配布版の利用条件",
        "",
        "IWA・CardWirthREの自作コードはMITライセンスです。この利用条件は",
        "同梱するMicrosoftの再配布対象コンポーネントに適用され、自作コード",
        "のライセンスを変更するものではありません。",
        "",
        "Microsoft Windows App SDK、Windows SDKの原文を確認し、",
        "適用される条件に同意した場合にのみ配布版を利用してください。",
        "同意しない場合は起動せず、配布版の利用を中止してください。",
        "再配布する場合は原文を添え、配布者・利用者にも条件への同意を求める",
        "など、原文の再配布条件に従う必要があります。",
        "Microsoftによる提供・推奨を示すものではありません。",
        "",
        "該当するライセンス原文（Appからの相対パス）",
    ]
    for name in sorted(WINSDK | {SDK}):
        for entry in notices.get(name, []):
            if "license" in Path(entry["file"]).name.lower():
                terms.extend((f"DistributionLicenses/{entry['file']}", f"SHA-256: {entry['sha256']}"))
    (output / "DistributionTerms.txt").write_text("\n".join(terms) + "\n", encoding="utf-8-sig")
    print(f"{len(inventory)} publish files, {len(notices)} package versions reviewed")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--build", type=Path, required=True)
    parser.add_argument("--assets", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--sdk-licenses", type=Path, default=Path(os.environ.get(
        "ProgramFiles(x86)", r"C:\Program Files (x86)")) / "Windows Kits/10/Licenses/10.0.19041.0")
    args = parser.parse_args()
    try:
        collect(args.build, args.assets, args.sdk_licenses, args.output)
    except (OSError, ValueError, KeyError) as exc:
        parser.exit(1, f"Distribution audit failed: {exc}\n")


if __name__ == "__main__":
    main()

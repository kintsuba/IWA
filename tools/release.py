"""Build a local Windows alpha candidate, then publish exactly the checked files."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
import zipfile

ROOT = Path(__file__).resolve().parents[1]
IWA = "kintsuba/IWA"
RE = "kintsuba/CardWirthRE"
VERSION = r"[0-9]+\.[0-9]+\.[0-9]+-alpha\.[1-9][0-9]*"


def require(ok, message):
    if not ok:
        raise ValueError(message)


def output(*args):
    return subprocess.check_output(args, cwd=ROOT, encoding="utf-8").strip()


def run(*args):
    subprocess.run(args, cwd=ROOT, check=True)


def api(endpoint):
    return json.loads(output("gh", "api", "--hostname", "github.com", "repos/" + endpoint))


def listing(kind):
    pages = json.loads(output("gh", "api", "--hostname", "github.com", "--paginate", "--slurp",
                              f"repos/{IWA}/{kind}?per_page=100"))
    return [entry for page in pages for entry in page]


def next_version(tags):
    versions = [tuple(map(int, re.split(r"\.|-alpha\.", tag[1:])))
                for tag in tags if re.fullmatch("v" + VERSION, tag)]
    major, minor, patch, number = max(versions, default=(0, 1, 0, 0))
    return f"{major}.{minor}.{patch}-alpha.{number + 1}"


def state():
    releases = {r["tag_name"]: r for r in listing("releases")}
    tags = {t["name"]: t["commit"]["sha"] for t in listing("tags")}
    return releases, tags


def revision(root):
    require(output("git", "-C", root, "branch", "--show-current") == "main", f"Expected main: {root}")
    require(not output("git", "-C", root, "status", "--porcelain"), f"Uncommitted changes: {root}")
    return output("git", "-C", root, "rev-parse", "HEAD")


def hashes(files):
    return {f.name: hashlib.sha256(f.read_bytes()).hexdigest() for f in files}


def paths(folder, version):
    stem = f"REIWA-win-x64-{version}"
    return [folder / (stem + suffix) for suffix in (".zip", "-terms.zip", ".md")]


def launcher_icon_args(icon, rights):
    require(bool(icon) == bool(rights), "Specify both --launcher-icon and --launcher-icon-rights")
    if icon is None:
        return []
    icon, rights = icon.resolve(), rights.resolve()
    require(icon.is_file() and icon.suffix.lower() == ".ico", "Launcher icon must be an ICO file")
    require(rights.is_file(), "Missing launcher icon rights notice")
    require(hashlib.sha256(icon.read_bytes()).hexdigest().lower() in rights.read_text(encoding="utf-8-sig").lower(),
            "Launcher icon rights notice must identify the exact ICO by SHA-256")
    return ["-LauncherIcon", icon, "-LauncherIconRights", rights]


def approved_launcher_icon(assets, icon=None, rights=None):
    if icon is not None or rights is not None:
        return icon, rights
    # Do not treat development provenance as redistribution permission.
    default_rights = assets / "CardWirth-REIWA-rights.txt"
    if default_rights.is_file():
        return assets / "CardWirth-REIWA.ico", default_rights
    return None, None


def prepare(engine, version, assets, launcher_icon=None, launcher_icon_rights=None):
    require(re.fullmatch(VERSION, version), "Expected X.Y.Z-alpha.N")
    launcher_icon, launcher_icon_rights = approved_launcher_icon(assets, launcher_icon, launcher_icon_rights)
    icon_args = launcher_icon_args(launcher_icon, launcher_icon_rights)
    if not icon_args:
        print("No approved launcher icon notice; this candidate will have no custom executable icon.")
    revision(ROOT)
    revision(engine)
    parent = ROOT / "out/releases"
    parent.mkdir(parents=True, exist_ok=True)
    folder = Path(tempfile.mkdtemp(prefix=version + "-", dir=parent))
    files = paths(folder, version)
    run("pwsh", "-NoProfile", "-File", ROOT / "New-REIWAReleaseZip.ps1",
        "-EngineRoot", engine, "-OutputZip", files[0], "-ReleaseVersion", version,
        "-ApprovedClassicAssets", assets, "-IncludeClassicMedia",
        *icon_args)
    run(sys.executable, "-E", "-X", "utf8", ROOT / "tools/prepare-alpha-release.py", files[0])
    with tempfile.TemporaryDirectory(dir=folder) as scratch, zipfile.ZipFile(files[0]) as archive:
        executable = archive.extract("CardWirth REIWA/App/cardwirth-engine.exe", scratch)
        run("node", engine / "clients/jsonl-client.mjs", "--demo", executable)
    receipt = folder / "candidate.json"
    receipt.write_text(json.dumps({"version": version, "sha256": hashes(files)}, indent=2), encoding="utf-8")
    print(receipt)
    return receipt


def verify(receipt, engine, pinned=False):
    data = json.loads(receipt.read_text(encoding="utf-8"))
    version = data["version"]
    require(re.fullmatch(VERSION, version), "Invalid candidate version")
    files = paths(receipt.parent, version)
    require(hashes(files) == data["sha256"], "Candidate files changed")
    with zipfile.ZipFile(files[0]) as archive:
        versions = json.loads(archive.read("CardWirth REIWA/App/versions.json").decode("utf-8-sig"))
        guide = archive.read("CardWirth REIWA/はじめに.txt").decode("utf-8-sig")
        require(guide.splitlines()[0].endswith(" " + version), "ZIP version mismatch")
    require(not versions["IwaDirty"] and not versions["CardWirthReDirty"], "Dirty candidate")
    if not pinned:
        require(versions["IWA"] == revision(ROOT) and versions["CardWirthRE"] == revision(engine),
                "Local revisions differ from candidate")
    run(sys.executable, "-E", "-X", "utf8", ROOT / "tests/Test-DistributionNotices.py", files[0])
    return "v" + version, versions, files, data["sha256"]


def check_ci(sha, timeout):
    deadline = time.monotonic() + timeout
    while True:
        runs = api(f"{RE}/actions/workflows/test.yml/runs?head_sha={sha}&branch=main&event=push")["workflow_runs"]
        if runs:
            job = runs[0]
            require(job["head_sha"] == sha, "Unexpected CI revision")
            if job["status"] == "completed":
                require(job["conclusion"] == "success", "CI failed: " + job["html_url"])
                print(job["html_url"])
                return
        require(time.monotonic() < deadline, "No completed RE Tests run for " + sha)
        time.sleep(20)


def check_release(release, tag, sha, files, digests, draft):
    require(release["tag_name"] == tag and release["draft"] == draft and release["prerelease"],
            "Unexpected release state")
    require(release["target_commitish"] == sha, "Release target changed")
    notes = files[2].read_text(encoding="utf-8").strip()
    require(release["body"].replace("\r\n", "\n").strip() == notes, "Release notes changed")
    assets = release["assets"]
    require(len(assets) == 2 and {a["name"] for a in assets} == {p.name for p in files[:2]},
            "Unexpected release assets")
    for asset in assets:
        require(asset["state"] == "uploaded" and asset.get("digest") == "sha256:" + digests[asset["name"]],
                "Asset not verified: " + asset["name"])


def publish(candidate, engine, action, push_engine=False):
    require(action in ("check", "draft", "publish"), "Unknown action")
    require(not push_engine or action == "draft", "Only drafting can push RE")
    releases, tags = state()
    requested = "v" + json.loads(candidate.read_text(encoding="utf-8"))["version"]
    tag, versions, files, digests = verify(candidate, engine, pinned=requested in releases)
    sha, engine_sha = versions["IWA"], versions["CardWirthRE"]
    require(tag == requested, "Candidate version changed")
    require(tag not in tags, f"Tag already exists: {tag}")
    existing = releases.get(tag)
    require(action != "publish" or existing, "No existing draft to publish")
    if existing:
        check_release(existing, tag, sha, files, digests, True)
    if not existing:
        require(api(f"{IWA}/commits/main")["sha"] == sha, "IWA main differs from candidate")
    if not existing and api(f"{RE}/commits/main")["sha"] != engine_sha:
        require(push_engine, "RE main differs from candidate. Push RE first.")
        run("git", "-C", engine, "push", f"https://github.com/{RE}.git", engine_sha + ":refs/heads/main")
        require(api(f"{RE}/commits/main")["sha"] == engine_sha, "RE push not confirmed")
    check_ci(engine_sha, 1200 if action != "check" else 0)
    if action == "check":
        print("Ready:", tag)
        return
    require(hashes(files) == digests, "Candidate changed during CI")
    if not existing:
        current, current_tags = state()
        require(tag not in current and tag not in current_tags, "Version taken during CI")
        require(api(f"{IWA}/commits/main")["sha"] == sha and api(f"{RE}/commits/main")["sha"] == engine_sha,
                "Remote main changed during CI")
        run("gh", "release", "create", tag, *files[:2], "--repo", "github.com/" + IWA,
            "--draft", "--prerelease", "--target", sha, "--title", "CardWirth REIWA " + tag,
            "--notes-file", files[2])
        existing = state()[0][tag]
    endpoint = f"{IWA}/releases/{existing['id']}"
    draft = api(endpoint)
    check_release(draft, tag, sha, files, digests, True)
    if action == "draft":
        print(draft["html_url"])
        return
    require(action == "publish" and tag not in state()[1], "Unexpected action or tag collision")
    run("gh", "api", "--hostname", "github.com", "--silent", "--method", "PATCH", "repos/" + endpoint,
        "-f", "tag_name=" + tag, "-f", "target_commitish=" + sha,
        "-F", "draft=false", "-F", "prerelease=true", "-f", "make_latest=false")
    published = api(endpoint)
    check_release(published, tag, sha, files, digests, False)
    require(api(f"{IWA}/commits/{tag}")["sha"] == sha, "Published tag differs from candidate")
    print(published["html_url"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--engine", type=Path, default=ROOT.parent / "CardWirthRE")
    commands = parser.add_subparsers(dest="action", required=True)
    commands.add_parser("next")
    for action in ("prepare", "release"):
        build = commands.add_parser(action, help="Local build only" if action == "prepare" else
                                    "Build, push RE main if needed, wait for CI and stop at a draft")
        build.add_argument("--version")
        build.add_argument("--assets", type=Path, default=Path.home() / "Downloads/REIWA-release-inputs")
        build.add_argument("--launcher-icon", type=Path, help="Approved redistributable ICO for both executables")
        build.add_argument("--launcher-icon-rights", type=Path, help="Rights notice identifying the exact ICO by SHA-256")
    for action in ("check", "draft", "publish"):
        command = commands.add_parser(action)
        command.add_argument("candidate", type=Path)
        if action == "draft":
            command.add_argument("--push-engine", action="store_true")
    args = parser.parse_args()
    engine = args.engine.resolve()
    if args.action in ("next", "prepare", "release"):
        releases, tags = state()
        used = releases.keys() | tags.keys()
        version = getattr(args, "version", None) or next_version(used)
        require("v" + version not in used, "Version is already in use")
        if args.action == "next":
            print(version)
        else:
            if args.action == "release" and not args.version:
                require(not any(item["draft"] and re.fullmatch("v" + VERSION, tag)
                                for tag, item in releases.items()), "Existing alpha draft: inspect before creating another")
            receipt = prepare(engine, version, args.assets.resolve(), args.launcher_icon, args.launcher_icon_rights)
            if args.action == "release":
                publish(receipt, engine, "draft", push_engine=True)
    else:
        publish(args.candidate.resolve(), engine, args.action, getattr(args, "push_engine", False))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, KeyError, OSError, subprocess.CalledProcessError) as exc:
        sys.exit(f"Release stopped: {exc}")

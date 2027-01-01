"""Create local release notes and a terms-only download from a checked ZIP."""
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys
import zipfile


def prepare(path):
    check = Path(__file__).resolve().parents[1] / "tests/Test-DistributionNotices.py"
    subprocess.run([sys.executable, "-X", "utf8", check, path], check=True)
    terms = path.with_name(path.stem + "-terms.zip")
    notes = path.with_suffix(".md")
    if notes.exists() or terms.exists():
        raise FileExistsError("Choose a new candidate name")
    folder = "CardWirth REIWA/"
    with zipfile.ZipFile(path) as source:
        guide = source.read(folder + "はじめに.txt").decode("utf-8-sig").replace("\r\n", "\n")
        version = re.search(r"（Windows x64） (\d+\.\d+\.\d+-alpha\.\d+)$", guide.splitlines()[0])
        if not version or not path.stem.endswith("-" + version[1]):
            raise ValueError("Missing or inconsistent alpha version")
        versions = json.loads(source.read(folder + "App/versions.json").decode("utf-8-sig"))
        for project in ("IWA", "CardWirthRE"):
            if f"{project}: {versions[project]}" not in guide:
                raise ValueError(f"Wrong revision for {project}")
        conditions = "App/DistributionLicenses/DistributionTerms.txt"
        lines = source.read(folder + conditions).decode("utf-8-sig").splitlines()
        originals = [line for line in lines if line.startswith("DistributionLicenses/")]
        if not originals or any(Path(name).suffix.lower() not in {".txt", ".rtf"} for name in originals):
            raise ValueError("Review the Microsoft license list")
        files = ["著作権・利用条件.txt", conditions] + ["App/" + name for name in originals]
        for name in ("CardWirth-1.28-ReadMe_1st_Full.txt", "CardWirthPy-Classic-Skin-ReadMe.txt"):
            if folder + "App/" + name in source.namelist():
                files.append("App/" + name)
        data = {name: source.read(folder + name) for name in files}
    with zipfile.ZipFile(terms, "x", zipfile.ZIP_DEFLATED) as out:
        for name, content in data.items():
            out.writestr(name, content)
    with zipfile.ZipFile(terms) as archive:
        if {n: archive.read(n) for n in archive.namelist()} != data:
            raise ValueError("Terms archive differs from the candidate")
    with notes.open("x", encoding="utf-8", newline="\n") as out:
        out.write(f"""# CardWirth REIWA {version[1]}（Windows x64）

同じ冒険者でクラシックとNEXTの依頼に挑み、帰宿後に持ち帰ったカードを次の冒険で使えます。Gitや開発環境は不要です。

## ダウンロード前に

先に添付の「{terms.name}」を展開し、{conditions} と記載の原文をご確認ください。同意する場合のみ本体をダウンロードしてご利用ください。ミラーなどで再配布する場合も原文を添え、利用者と再配布者に同意を求めてください。

""")
        for item in (path, terms):
            out.write(f"- {item.name} SHA-256 {hashlib.sha256(item.read_bytes()).hexdigest()}\n")
        out.write("\n~~~text\n" + guide.rstrip() + "\n~~~\n")


if __name__ == "__main__":
    prepare(Path(sys.argv[1]))

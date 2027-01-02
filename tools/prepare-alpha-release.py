"""Create local release notes and a terms-only download from a checked ZIP."""
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys
import zipfile


TERMS_URL = "https://kintsuba.github.io/cardwirth-reiwa-site/terms/"
PUBLISHED_TERMS = "0c117b5a72b3ac329ea7bdafa588b1f2b1ea70feb4634e79bbdfbd96ad92d064"


def terms_digest(terms):
    # ZIP timestamps and entry order may change between builds.
    digest = hashlib.sha256()
    with zipfile.ZipFile(terms) as archive:
        for name in sorted(archive.namelist()):
            digest.update(name.encode("utf-8") + b"\0")
            digest.update(hashlib.sha256(archive.read(name)).digest())
    return digest.hexdigest()


def terms_instruction(terms):
    if terms_digest(terms) == PUBLISHED_TERMS:
        return f"[利用条件とライセンス原文]({TERMS_URL})をご確認ください"
    return f"`{terms.name}` を開き、利用条件とライセンスの原文をご確認ください"


def release_notes(path, terms, version):
    changes = Path(__file__).resolve().parents[1] / "docs" / "releases" / f"{version}.md"
    intro = changes.read_text(encoding="utf-8").strip() if changes.exists() else "開発中のため、今後のアップデートで仕様が変わることがあります。既存の宿を取り込む際は、念のため事前に宿データのバックアップを取ってください。"
    checksums = "\n".join(f"{hashlib.sha256(item.read_bytes()).hexdigest()}  {item.name}"
                          for item in (path, terms))
    return f"""{intro}

## 動作環境・導入方法

Windows（x64）対応です。シナリオは同梱していないため、別途ご用意ください。

1. {terms_instruction(terms)}
2. 利用条件に同意いただける場合は、本体の `{path.name}` をダウンロードしてください
3. ZIPファイルを展開後、 `CardWirth REIWA.exe` を起動してください

再配布する場合は、ライセンスの原文を添え、配布先の方にも利用条件への同意を求めてください。

## フィードバック

不具合の報告やご要望は [GitHub Issues](https://github.com/kintsuba/IWA/issues) にお願いします。次のような場合も、ぜひお知らせください。

- 宿を取り込んだところ、冒険者の情報や所持品が元の宿と違っていた
- 戦闘中の行動選択やカードの消費が原作と違っていた

シナリオのプレイ中に起きた不具合については、作品名と発生時の状況を添えていただけると助かります。

<details>
<summary>SHA-256</summary>

```text
{checksums}
```

</details>
"""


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
        if source.read(folder + "App/release-version.txt").decode("utf-8-sig").strip() != version[1]:
            raise ValueError("Update version does not match the release")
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
        for name in ("CardWirth-1.28-ReadMe_1st_Full.txt", "CardWirthPy-Classic-Skin-ReadMe.txt",
                     "REIWA-ICON-RIGHTS.txt"):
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
        out.write(release_notes(path, terms, version[1]))


if __name__ == "__main__":
    prepare(Path(sys.argv[1]))

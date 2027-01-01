"""Fetch the official CC0 Fairytale release; never fall back to the old bank."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import struct
import urllib.error
import urllib.request
from urllib.parse import urlsplit

REPO = "NeoSoundFonts/Aspirin-DX-Soundbank"
RELEASES = f"https://github.com/{REPO}/releases"
LATEST = f"https://api.github.com/repos/{REPO}/releases/latest"
MAX_BANK = 256 * 1024 * 1024  # IWA's own limit
NAME = "Aspirin DX Soundbank - Fairytale Edition"
# If upstream changes its licensing/provenance documentation, review the diff
# before updating these hashes. A new audio-only release is automatic.
DOCUMENTS = {
    "LICENSE": ("Fairytale-LICENSE.txt", "a2010f343487d3f7618affe54f789f5487602331c0a8d03f49e9a7c547cf0499"),
    "Credits.md": ("Fairytale-Credits.md", "9d62c5469af1542ac0f76fdeB2201379560245423ea0f5dc49a89686c6dd8bf4".lower()),
    "Readme.md": ("Fairytale-Readme.md", "29e1b61f7e046c128f29f0dea5c61d1d68c19d270f61a77a08b09cbe0839976a"),
}


def sha(data):
    return hashlib.sha256(data).hexdigest()


class GitHubRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        parsed = urlsplit(newurl)
        if parsed.scheme != "https" or parsed.netloc not in {
            "github.com", "api.github.com", "raw.githubusercontent.com",
            "release-assets.githubusercontent.com", "objects.githubusercontent.com",
        }:
            raise ValueError("Unexpected GitHub download redirect")
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def fetch(url, MAX):
    request = urllib.request.Request(url, headers={"User-Agent": "REIWA-release-builder",
                                                    "Accept": "application/vnd.github+json"})
    for attempt in range(3):
        try:
            with urllib.request.build_opener(GitHubRedirect()).open(request, timeout=60) as response:
                data = response.read(MAX + 1)
            break
        except (TimeoutError, urllib.error.URLError) as exc:
            if attempt == 2 or not isinstance(getattr(exc, "reason", exc), TimeoutError):
                raise
            print(f"Fairytale download timed out, retrying ({attempt + 1}/2)", flush=True)
    if not data or len(data) > MAX:
        raise ValueError("Missing or oversized upstream download")
    return data


def choose_release(release):
    tag = release["tag_name"]
    if (not re.fullmatch(r"\d{4}-\d{2}-\d{2}", tag) or release["draft"] or release["prerelease"]
            or release["html_url"] != f"{RELEASES}/tag/{tag}"):
        raise ValueError("Unexpected Fairytale release metadata")
    name = f"Version-{tag.replace('-', '')}.sf2"
    bank_assets = [a for a in release["assets"] if a["name"].lower().endswith(".sf2")]
    if len(bank_assets) != 1 or bank_assets[0]["name"] != name:
        raise ValueError("Review changed upstream release asset layout")
    asset = bank_assets[0]
    if (asset["browser_download_url"] != f"{RELEASES}/download/{tag}/{name}"
            or asset["state"] != "uploaded" or not 12 < asset["size"] <= MAX_BANK
            or not re.fullmatch(r"sha256:[0-9a-f]{64}", asset.get("digest") or "")):
        raise ValueError("Missing or unexpected release asset size, URL or SHA-256")
    return tag, asset


def chunks(data, start, end):
    while start < end:
        if start + 8 > end:
            raise ValueError("Truncated SF2 chunk")
        ident, size = struct.unpack_from("<4sI", data, start)
        start += 8
        if start + size + (size & 1) > end:
            raise ValueError("Invalid SF2 chunk size")
        yield ident, start, size
        start += size + (size & 1)


def validate_bank(data):
    if (len(data) < 12 or len(data) > MAX_BANK or data[:4] != b"RIFF" or data[8:12] != b"sfbk"
            or struct.unpack_from("<I", data, 4)[0] != len(data) - 8):
        raise ValueError("Invalid SF2 header")
    info, presets, samples = {}, None, False
    for ident, offset, size in chunks(data, 12, len(data)):
        if ident != b"LIST" or size < 4:
            raise ValueError("Unexpected SF2 chunk")
        kind = data[offset:offset+4]
        for sub, start, count in chunks(data, offset+4, offset+size):
            if kind == b"INFO" and sub in {b"INAM", b"ICOP"}:
                if sub in info or count > 4096:
                    raise ValueError("Invalid SF2 metadata")
                info[sub] = data[start:start+count].rstrip(b"\0")
            if kind == b"sdta" and sub == b"smpl" and count > 0:
                samples = True
            if kind == b"pdta" and sub == b"phdr":
                if presets is not None or count < 38 or count % 38:
                    raise ValueError("Invalid SF2 preset headers")
                presets = [struct.unpack_from("<20sHH", data, i) for i in range(start, start+count, 38)]
    if info != {b"INAM": NAME.encode(), b"ICOP": b"Creative Commons 0 1.0"}:
        raise ValueError("Not the CC0 Fairytale Edition")
    if not samples or not presets or presets[-1][0].rstrip(b"\0") != b"EOP":
        raise ValueError("Missing SF2 samples or preset terminator")
    keys = {(bank, program) for _, program, bank in presets[:-1]}
    if not {(0, p) for p in range(128)} | {(128, 0)} <= keys:
        raise ValueError("Missing General MIDI presets or standard drum kit")
    return len(presets) - 1


def prepare(output, receipt_path=None):
    url = LATEST
    if receipt_path:
        expected = json.loads(receipt_path.read_text(encoding="utf-8"))
        if not re.fullmatch(r"\d{4}-\d{2}-\d{2}", expected["tag"]):
            raise ValueError("Invalid Fairytale tag")
        url = LATEST.removesuffix("latest") + "tags/" + expected["tag"]
    tag, asset = choose_release(json.loads(fetch(url, 1024 * 1024)))
    if receipt_path and (tag != expected["tag"] or asset["digest"] != "sha256:" + expected["sha256"]):
        raise ValueError("Fairytale release differs from the pinned receipt")
    documents = {}
    for remote, (local, approved_hash) in DOCUMENTS.items():
        data = fetch(f"https://raw.githubusercontent.com/{REPO}/{tag}/{remote}", 256 * 1024)
        if sha(data) != approved_hash:
            raise ValueError(f"Upstream {remote} changed; review license/source documentation before packaging")
        documents[local] = data
    bank = fetch(asset["browser_download_url"], asset["size"])
    if len(bank) != asset["size"] or sha(bank) != asset["digest"].removeprefix("sha256:"):
        raise ValueError("Downloaded SF2 differs from official release digest/size")
    count = validate_bank(bank)
    receipt = {"name": NAME, "license": "CC0-1.0", "tag": tag,
               "release": f"{RELEASES}/tag/{tag}", "asset": asset["browser_download_url"],
               "sha256": sha(bank), "size": len(bank), "presets": count,
               "documents": {name: sha(data) for name, data in documents.items()}}
    documents["Fairytale-Release.json"] = (json.dumps(receipt, indent=2) + "\n").encode()
    documents["SoundFont.txt"] = (f"{NAME}\nCC0 1.0 (see Fairytale-LICENSE.txt).\n"
        f"Release: {receipt['release']}\nAsset: {receipt['asset']}\nSHA-256: {receipt['sha256']}\n"
        "Sample credits: Fairytale-Credits.md. Upstream description: Fairytale-Readme.md.\n"
        "The older CardWirthNext Aspirin bank is not included.\n").encode()
    documents["Aspirin.sf2"] = bank  # existing IWA default path; different bytes from legacy Aspirin
    # Each release has a private scratch directory; no cached bank or old fallback.
    for name, data in documents.items():
        (output / name).write_bytes(data)
    print(f"{NAME}: {tag}, {len(bank)} bytes, {count} presets, SHA-256 {receipt['sha256']}")
    return receipt


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--receipt", type=Path)
    args = parser.parse_args()
    try:
        prepare(args.output, args.receipt)
    except (OSError, ValueError, KeyError, TypeError) as exc:
        parser.exit(1, f"Fairytale download failed: {exc}\n")

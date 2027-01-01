"""Offline checks for the dynamic, fail-closed Fairytale release downloader."""
import importlib.util
import json
from pathlib import Path
import struct
import tempfile
import unittest
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location("fairytale", Path(__file__).resolve().parents[1] / "tools/fetch-fairytale-soundfont.py")
F = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(F)


def chunk(name, content):
    return name + struct.pack("<I", len(content)) + content + b"\0" * (len(content) % 2)


def bank(name=F.NAME, copyright="Creative Commons 0 1.0", programs=range(128), drums=True):
    info = b"INFO" + chunk(b"INAM", name.encode() + b"\0") + chunk(b"ICOP", copyright.encode() + b"\0")
    rows = [(b"Test", p, 0) for p in programs] + ([(b"Drum", 0, 128)] if drums else []) + [(b"EOP", 0, 0)]
    phdr = b"".join(struct.pack("<20sHH14x", *row) for row in rows)
    body = b"sfbk" + chunk(b"LIST", info) + chunk(b"LIST", b"sdta" + chunk(b"smpl", b"\0\0")) + chunk(b"LIST", b"pdta" + chunk(b"phdr", phdr))
    return chunk(b"RIFF", body)


class FetchTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.out = Path(self.temp.name)
        self.tag = "2030-01-01"
        self.data = bank()
        self.asset = {"name": "Version-20300101.sf2", "state": "uploaded", "size": len(self.data),
                      "digest": "sha256:" + F.sha(self.data),
                      "browser_download_url": F.RELEASES + "/download/2030-01-01/Version-20300101.sf2"}
        self.release = {"tag_name": self.tag, "draft": False, "prerelease": False,
                        "html_url": F.RELEASES + "/tag/" + self.tag, "assets": [self.asset]}
        self.docs = {name: name.encode() for name in F.DOCUMENTS}
        self.patch = patch.object(F, "DOCUMENTS", {name: (local, F.sha(self.docs[name])) for name, (local, _) in F.DOCUMENTS.items()})
        self.patch.start()

    def tearDown(self):
        self.patch.stop()
        self.temp.cleanup()

    def fetch(self, url, limit):
        if url == F.LATEST:
            return json.dumps(self.release).encode()
        if url == self.asset["browser_download_url"]:
            return self.data
        for name, data in self.docs.items():
            if url == f"https://raw.githubusercontent.com/{F.REPO}/{self.tag}/{name}":
                return data
        raise AssertionError(url)

    def prepare(self):
        with patch.object(F, "fetch", side_effect=self.fetch) as fetch:
            result = F.prepare(self.out)
            self.assertEqual(fetch.call_count, 5)
        return result

    def rejection(self, match):
        with self.assertRaisesRegex(ValueError, match):
            self.prepare()
        self.assertEqual(list(self.out.iterdir()), [])

    def test_retry_timeout_only(self):
        with patch.object(F.urllib.request, "build_opener") as opener:
            response = opener.return_value.open.return_value
            response.__enter__.return_value.read.side_effect = [TimeoutError(), b"ok"]
            self.assertEqual(F.fetch(F.LATEST, 3), b"ok")
            self.assertEqual(opener.call_count, 2)
            opener.return_value.open.side_effect = F.urllib.error.URLError("blocked")
            with self.assertRaises(F.urllib.error.URLError):
                F.fetch(F.LATEST, 3)
            self.assertEqual(opener.call_count, 3)

    def test_rebuild_matches_pinned_release(self):
        receipt = self.prepare()
        path = self.out / "Fairytale-Release.json"
        url = F.LATEST.removesuffix("latest") + "tags/" + self.tag
        with patch.object(F, "fetch", side_effect=lambda u, n: self.fetch(F.LATEST if u == url else u, n)) as fetch:
            self.assertEqual(F.prepare(self.out, path), receipt)
            self.assertEqual(fetch.call_args_list[0].args[0], url)
            self.asset["digest"] = "sha256:" + "0" * 64
            with self.assertRaisesRegex(ValueError, "pinned"):
                F.prepare(self.out, path)

    def test_each_run_fetches_latest_and_preserves_receipt(self):
        receipt = self.prepare()
        self.assertEqual(receipt["tag"], self.tag)
        self.assertEqual(receipt["presets"], 129)
        self.assertEqual(receipt["sha256"], F.sha(self.data))
        self.assertEqual((self.out / "Aspirin.sf2").read_bytes(), self.data)
        self.assertEqual(json.loads((self.out / "Fairytale-Release.json").read_text()), receipt)
        self.prepare() # no cache, including unchanged release

    def test_changed_credits(self):
        self.docs["Credits.md"] = b"new sources"
        self.rejection("Credits.md changed")

    def test_changed_license(self):
        self.docs["LICENSE"] = b"new license"
        self.rejection("LICENSE changed")

    def test_ambiguous_assets(self):
        self.release["assets"].append(dict(self.asset, name="Normal.sf2"))
        self.rejection("asset layout")

    def test_bad_url(self):
        self.asset["browser_download_url"] = "https://example.org/file.sf2"
        self.rejection("asset size, URL or SHA-256")

    def test_missing_digest(self):
        self.asset["digest"] = None
        self.rejection("SHA-256")

    def test_modified_bytes(self):
        self.data += b"more"
        self.rejection("digest/size")

    def test_wrong_edition(self):
        self.data = bank(name="Normal")
        self.asset.update(size=len(self.data), digest="sha256:" + F.sha(self.data))
        self.rejection("Not the CC0 Fairytale Edition")

    def test_missing_program_or_drums(self):
        for data in (bank(programs=range(127)), bank(drums=False)):
            with self.assertRaisesRegex(ValueError, "Missing General MIDI"):
                F.validate_bank(data)

    def test_corrupt_riff(self):
        with self.assertRaisesRegex(ValueError, "Invalid SF2 header"):
            F.validate_bank(self.data[:-1])


if __name__ == "__main__":
    unittest.main()

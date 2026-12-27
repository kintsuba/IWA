"""Unit checks and optional independent final ZIP check for distribution notices."""
import hashlib
import importlib.util
import json
from pathlib import Path, PurePosixPath
import sys
import tempfile
import unittest
from unittest.mock import patch
import zipfile

ROOT = Path(__file__).resolve().parents[1]
SPEC = importlib.util.spec_from_file_location("collect_notices", ROOT / "tools/collect-distribution-notices.py")
AUDIT = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(AUDIT)
PACKAGE = AUDIT.DOTNET


class DistributionAuditTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.build = self.root / "build"
        self.build.mkdir()
        self.output = self.root / "output"
        self.cache = self.root / "packages"
        self.package = self.cache / PACKAGE.lower()
        self.package.mkdir(parents=True)
        (self.package / "LICENSE.TXT").write_text("sample notice")
        (self.package / "runtime.dll").write_bytes(b"known binary")
        (self.build / "runtime.dll").write_bytes(b"known binary")
        self.assets = self.root / "assets.json"
        self.assets.write_text(json.dumps({"packageFolders": {str(self.cache): {}},
            "targets": {"test/win-x64": {}}, "libraries": {}}))
        self.deps = {"libraries": {"runtimepack." + PACKAGE: {"type": "runtimepack"}}}
        self.write_deps()
        self.values = patch.multiple(AUDIT, WINSDK=set(), KNOWN={PACKAGE},
                                     PACKAGE_FILES={PACKAGE: ["LICENSE.TXT"]}, EXISTING={})
        self.values.start()

    def tearDown(self):
        self.values.stop()
        self.temp.cleanup()

    def write_deps(self):
        (self.build / "IWA.deps.json").write_text(json.dumps(self.deps))

    def collect(self):
        AUDIT.collect(self.build, self.assets, self.root, self.output)

    def test_success_records_hash_and_original(self):
        self.collect()
        manifest = json.loads((self.output / "inventory.json").read_text())
        row = next(x for x in manifest["files"] if x["file"] == "runtime.dll")
        self.assertEqual(row["sources"], [{"package": PACKAGE, "path": "runtime.dll"}])
        self.assertEqual(row["sha256"], hashlib.sha256(b"known binary").hexdigest())
        self.assertEqual((self.output / PACKAGE / "LICENSE.TXT").read_text(), "sample notice")

    def test_unknown_package_rejected(self):
        self.deps["libraries"]["Unexpected/9.9.9"] = {"type": "package"}
        self.write_deps()
        with self.assertRaisesRegex(ValueError, "unrecognized package"):
            self.collect()

    def test_unknown_native_file_rejected(self):
        (self.build / "new.exe").write_bytes(b"unreviewed")
        with self.assertRaisesRegex(ValueError, "Unrecognized publish file"):
            self.collect()

    def test_same_name_different_content_rejected(self):
        (self.build / "runtime.dll").write_bytes(b"other binary")
        with self.assertRaisesRegex(ValueError, "Unrecognized publish file"):
            self.collect()

    def test_missing_original_notice_rejected(self):
        (self.package / "LICENSE.TXT").unlink()
        with self.assertRaisesRegex(ValueError, "Missing required notice"):
            self.collect()

    def test_final_zip_rejects_unregistered_file(self):
        probe = self.root / "unregistered.zip"
        with zipfile.ZipFile(probe, "w") as archive:
            archive.writestr("CardWirth REIWA/App/DistributionLicenses/release-inventory.json", "[]")
            archive.writestr("CardWirth REIWA/App/private-note.txt", "synthetic test")
        with self.assertRaisesRegex(AssertionError, "entry set"):
            verify_zip(probe)


def verify_zip(path):
    root = "CardWirth REIWA/App/"
    license_root = root + "DistributionLicenses/"
    with zipfile.ZipFile(path) as archive:
        assert archive.testzip() is None
        names = archive.namelist()
        assert len(names) == len(set(names))
        release_manifest = license_root + "release-inventory.json"
        full_inventory = json.loads(archive.read(release_manifest))
        expected = {"CardWirth REIWA/" + entry["file"] for entry in full_inventory}
        assert len(expected) == len(full_inventory)
        assert set(names) == expected | {release_manifest}, "ZIP entry set does not match its inventory"
        for entry in full_inventory:
            assert hashlib.sha256(archive.read("CardWirth REIWA/" + entry["file"])).hexdigest() == entry["sha256"], entry["file"]
        inventory = json.loads(archive.read(license_root + "inventory.json"))
        for entry in inventory["files"]:
            binary = archive.read(root + entry["file"])
            assert hashlib.sha256(binary).hexdigest() == entry["sha256"], entry["file"]
        for notices in inventory["packages"].values():
            for entry in notices:
                rel = entry["file"]
                name = root + rel[3:] if rel.startswith("../") else license_root + rel
                assert hashlib.sha256(archive.read(name)).hexdigest() == entry["sha256"], name
        assert license_root + "DistributionTerms.txt" in names
        for name in names:
            p = PurePosixPath(name)
            assert ".." not in p.parts and not p.is_absolute()
            assert p.suffix.lower() not in {".wsm", ".wid", ".wsn", ".wpt", ".wyd", ".wch", ".sf2", ".pdb", ".log"}
            assert not set(p.parts[2:]) & {"Scenario", "Inns", "Yado", "references", "settings.json", "fonts.json"}
        print(f"Verified {len(names)} ZIP files, {len(inventory['files'])} audited publish files, "
              f"{len(inventory['packages'])} package notices")


if __name__ == "__main__":
    if len(sys.argv) == 2 and sys.argv[1].lower().endswith(".zip"):
        verify_zip(sys.argv[1])
    else:
        unittest.main()

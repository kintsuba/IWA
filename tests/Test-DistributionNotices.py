"""Unit checks and optional independent final ZIP check for distribution notices."""
import hashlib
import importlib.util
import json
from pathlib import Path, PurePosixPath
import sys
import shutil
import tempfile
import unittest
from unittest.mock import patch
import zipfile

ROOT = Path(__file__).resolve().parents[1]
SPEC = importlib.util.spec_from_file_location("collect_notices", ROOT / "tools/collect-distribution-notices.py")
AUDIT = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(AUDIT)
PACKAGE = AUDIT.DOTNET
FAIRYTALE_SPEC = importlib.util.spec_from_file_location("fairytale", ROOT / "tools/fetch-fairytale-soundfont.py")
FAIRYTALE = importlib.util.module_from_spec(FAIRYTALE_SPEC)
FAIRYTALE_SPEC.loader.exec_module(FAIRYTALE)


class DistributionAuditTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.build = self.root / "build"
        self.build.mkdir()
        self.pad = self.build / 'Assets/PadPrompts'
        shutil.copytree(ROOT / 'Assets/PadPrompts', self.pad)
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

    def test_pad_prompts_recorded(self):
        self.collect()
        manifest = json.loads((self.output / "inventory.json").read_text())
        rows = {x["file"]: x for x in manifest["files"]}
        for path in self.pad.iterdir():
            row = rows["Assets/PadPrompts/" + path.name]
            self.assertEqual(row["sha256"], hashlib.sha256(path.read_bytes()).hexdigest())
            self.assertIn("CC0-1.0", row["source"])

    def test_changed_pad_prompt_rejected(self):
        (self.pad / "xbox_button_a_outline.svg").write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError, "changed gamepad artwork"):
            self.collect()

    def test_missing_pad_license_rejected(self):
        (self.pad / "LICENSE-Kenney.txt").unlink()
        with self.assertRaisesRegex(ValueError, "changed gamepad artwork"):
            self.collect()

    def test_extra_pad_file_rejected(self):
        (self.pad / "unknown.svg").write_bytes(b"unknown")
        with self.assertRaisesRegex(ValueError, "Unrecognized publish file"):
            self.collect()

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

    def excluded_fixture(self, package="Microsoft.Windows.AI.MachineLearning/2.5.96", **assets):
        # The restore graph can still contain an excluded dependency from Toolkit.
        folder = self.cache / package.lower()
        folder.mkdir(parents=True)
        (folder / "native.dll").write_bytes(b"excluded binary")
        target = {"type": "package", "runtime": {"lib/_._": {}}, **assets}
        self.assets.write_text(json.dumps({"packageFolders": {str(self.cache): {}},
            "targets": {"test/win-x64": {package: target}}, "libraries": {}}))
        return package

    def test_excluded_restore_placeholder_has_no_distribution_notice(self):
        package = self.excluded_fixture()
        self.collect()
        manifest = json.loads((self.output / "inventory.json").read_text())
        self.assertEqual(manifest["excluded_packages"], [package])
        self.assertNotIn(package, manifest["packages"])
        terms = (self.output / "DistributionTerms.txt").read_text(encoding="utf-8-sig")
        self.assertNotIn("Windows ML", terms)

    def test_excluded_restore_asset_rejected(self):
        self.excluded_fixture(native={"native.dll": {}})
        with self.assertRaisesRegex(ValueError, "active restore assets"):
            self.collect()

    def test_excluded_package_new_version_rejected(self):
        self.excluded_fixture("Microsoft.Windows.AI.MachineLearning/9.9.9")
        with self.assertRaisesRegex(ValueError, "excluded package version"):
            self.collect()

    def test_excluded_publish_dependency_rejected(self):
        package = self.excluded_fixture()
        self.deps["libraries"][package] = {"type": "package"}
        self.write_deps()
        with self.assertRaisesRegex(ValueError, "Excluded package appears in publish dependencies"):
            self.collect()

    def test_excluded_native_copy_rejected(self):
        self.excluded_fixture()
        (self.build / "native.dll").write_bytes(b"excluded binary")
        with self.assertRaisesRegex(ValueError, "Excluded package file in publish output"):
            self.collect()

    def test_launcher_icon_rejects_missing_or_wrong_notice(self):
        probe = self.root / "icon.zip"
        root = "CardWirth REIWA/App/"
        with zipfile.ZipFile(probe, "w") as archive:
            archive.writestr(root + "REIWA.ico", b"fixture")
        with zipfile.ZipFile(probe) as archive, self.assertRaisesRegex(AssertionError, "Incomplete icon"):
            verify_launcher_icon(archive)
        with zipfile.ZipFile(probe, "a") as archive:
            archive.writestr(root + "REIWA-ICON-RIGHTS.txt", "Wrong digest")
        with zipfile.ZipFile(probe) as archive, self.assertRaisesRegex(AssertionError, "Wrong icon rights digest"):
            verify_launcher_icon(archive)

    def test_final_zip_rejects_unregistered_file(self):
        probe = self.root / "unregistered.zip"
        with zipfile.ZipFile(probe, "w") as archive:
            archive.writestr("CardWirth REIWA/App/DistributionLicenses/release-inventory.json", "[]")
            archive.writestr("CardWirth REIWA/App/private-note.txt", "synthetic test")
        with self.assertRaisesRegex(AssertionError, "entry set"):
            verify_zip(probe)


def verify_launcher_icon(archive):
    root = "CardWirth REIWA/"
    ico_name = root + "App/REIWA.ico"
    rights_name = root + "App/REIWA-ICON-RIGHTS.txt"
    names = set(archive.namelist())
    assert (ico_name in names) == (rights_name in names), "Incomplete icon and rights notice pair"
    if ico_name not in names:
        return
    digest = hashlib.sha256(archive.read(ico_name)).hexdigest()
    assert digest in archive.read(rights_name).decode("utf-8-sig").lower(), "Wrong icon rights digest"
    assert digest in archive.read(root + "著作権・利用条件.txt").decode("utf-8-sig").lower(), "Missing icon notice"
    # Recheck the actual files in the ZIP, not just the build directory.
    with tempfile.TemporaryDirectory() as folder:
        paths = [Path(archive.extract(name, folder)) for name in
                 (ico_name, root + "CardWirth REIWA.exe", root + "App/IWA.exe")]
        import subprocess
        subprocess.run([sys.executable, "-X", "utf8", ROOT / "tools/verify-application-icon.py", *paths], check=True)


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
        verify_launcher_icon(archive)
        inventory = json.loads(archive.read(license_root + "inventory.json"))
        assert not any(AUDIT.is_excluded_package(p) for p in inventory["packages"])
        assert not any(AUDIT.is_excluded_package(p) for p in
                       json.loads(archive.read(root + "IWA.deps.json"))["libraries"])
        assert all(p in AUDIT.EXCLUDED_PACKAGES for p in inventory["excluded_packages"])
        for entry in inventory["files"]:
            assert not any(AUDIT.is_excluded_package(s["package"]) for s in entry.get("sources", []))
        for entry in inventory["files"]:
            binary = archive.read(root + entry["file"])
            assert hashlib.sha256(binary).hexdigest() == entry["sha256"], entry["file"]
        for notices in inventory["packages"].values():
            for entry in notices:
                rel = entry["file"]
                name = root + rel[3:] if rel.startswith("../") else license_root + rel
                assert hashlib.sha256(archive.read(name)).hexdigest() == entry["sha256"], name
        assert license_root + "DistributionTerms.txt" in names
        audio_root = root + "Audio/"
        assert {name for name in names if name.lower().endswith(".sf2")} == {audio_root + "Aspirin.sf2"}
        receipt = json.loads(archive.read(audio_root + "Fairytale-Release.json"))
        assert receipt["name"] == FAIRYTALE.NAME and receipt["license"] == "CC0-1.0"
        bank = archive.read(audio_root + "Aspirin.sf2")
        assert len(bank) == receipt["size"] and hashlib.sha256(bank).hexdigest() == receipt["sha256"]
        assert FAIRYTALE.validate_bank(bank) == receipt["presets"]
        assert receipt["sha256"] != "b5ef69e50583f059b1e7a65aadb8ebc0acfe3b8d7c62a01a901bc2e598ccb90e"
        assert receipt["documents"] == {local: digest for local, digest in FAIRYTALE.DOCUMENTS.values()}
        for name, digest in receipt["documents"].items():
            assert hashlib.sha256(archive.read(audio_root + name)).hexdigest() == digest
        assert receipt["sha256"] in archive.read(audio_root + "SoundFont.txt").decode("utf-8")
        for name in names:
            p = PurePosixPath(name)
            assert ".." not in p.parts and not p.is_absolute()
            assert p.suffix.lower() not in {".wsm", ".wid", ".wsn", ".wpt", ".wyd", ".wch", ".pdb", ".log"}
            assert not set(p.parts[2:]) & {"Scenario", "Inns", "Yado", "references", "settings.json", "fonts.json"}
        print(f"Verified {len(names)} ZIP files, {len(inventory['files'])} audited publish files, "
              f"{len(inventory['packages'])} package notices")


if __name__ == "__main__":
    if len(sys.argv) == 2 and sys.argv[1].lower().endswith(".zip"):
        verify_zip(sys.argv[1])
    else:
        unittest.main()

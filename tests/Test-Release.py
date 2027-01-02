"""Run the publication path without GitHub writes, git pushes or network access."""
import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
import release as r


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)
        self.version = "0.1.0-alpha.2"
        self.tag = "v" + self.version
        self.files = r.paths(self.folder, self.version)
        self.receipt = self.folder / "candidate.json"
        self.sha = "a" * 40
        self.engine = "b" * 40
        self.remote = self.engine
        self.tags = {}
        self.releases = {}
        self.writes = []
        self.conclusion = "success"
        self.corrupt = False
        with zipfile.ZipFile(self.files[0], "w") as z:
            z.writestr("CardWirth REIWA/App/versions.json", json.dumps({
                "IWA": self.sha, "CardWirthRE": self.engine, "IwaDirty": False, "CardWirthReDirty": False}))
            z.writestr("CardWirth REIWA/はじめに.txt", "Windows " + self.version)
        self.files[1].write_bytes(b"terms")
        self.files[2].write_text("test notes", encoding="utf-8")
        self.digests = r.hashes(self.files)
        self.receipt.write_text(json.dumps({"version": self.version, "sha256": self.digests}))
        for name, fn in dict(api=self.api, run=self.run_command, state=lambda: (self.releases, self.tags),
                             revision=lambda path: self.sha if path == r.ROOT else self.engine).items():
            mock = patch.object(r, name, fn)
            mock.start()
            self.addCleanup(mock.stop)

    def api(self, path):
        if path == r.IWA + "/commits/main":
            return {"sha": self.sha}
        if path == r.RE + "/commits/main":
            return {"sha": self.remote}
        if path.startswith(r.RE + "/actions/workflows/test.yml/runs?"):
            return {"workflow_runs": [{"head_sha": self.remote, "status": "completed",
                                       "conclusion": self.conclusion, "html_url": "mock CI"}]}
        if path == r.IWA + "/releases/123":
            return self.releases[self.tag]
        if path == r.IWA + "/commits/" + self.tag:
            return {"sha": self.tags[self.tag]}
        self.fail(path)

    def run_command(self, *args):
        if args[0] == sys.executable:
            self.assertEqual(args[-1], self.files[0])
        elif args[:3] == ("gh", "release", "create"):
            self.assertIn("--draft", args)
            self.assertIn("--prerelease", args)
            self.assertEqual(args[3:6], (self.tag, *self.files[:2]))
            self.assertEqual(args[args.index("--target") + 1], self.sha)
            self.writes.append("draft")
            self.releases[self.tag] = dict(id=123, tag_name=self.tag, target_commitish=self.sha,
                prerelease=True, draft=True, body="test notes", html_url="mock release",
                assets=[dict(name=p.name, state="uploaded", digest="sha256:" + self.digests[p.name])
                        for p in self.files[:2]])
            if self.corrupt:
                self.releases[self.tag]["assets"][0]["digest"] = "wrong"
        elif args[:2] == ("gh", "api"):
            self.assertIn("PATCH", args)
            self.assertIn("repos/kintsuba/IWA/releases/123", args)
            self.assertIn("draft=false", args)
            self.assertIn("tag_name=" + self.tag, args)
            self.assertIn("target_commitish=" + self.sha, args)
            self.assertIn("make_latest=false", args)
            self.writes.append("publish")
            self.releases[self.tag]["draft"] = False
            self.tags[self.tag] = self.sha
        elif args[0] == "git":
            self.assertEqual(args[-1], self.engine + ":refs/heads/main")
            self.remote = self.engine
            self.writes.append("push")
        else:
            self.fail(args)

    def invoke(self, action="draft", push=False):
        r.publish(self.receipt, self.folder, action, push)

    def test_default_icon_requires_redistribution_notice(self):
        icon = self.folder / "CardWirth-REIWA.ico"
        icon.write_bytes(b"local icon")
        (self.folder / "CardWirth-REIWA-provenance.txt").write_text("local only", encoding="utf-8")
        self.assertEqual(r.approved_launcher_icon(self.folder), (None, None))
        rights = self.folder / "CardWirth-REIWA-rights.txt"
        rights.write_text("test notice", encoding="utf-8")
        self.assertEqual(r.approved_launcher_icon(self.folder), (icon, rights))
        explicit_icon = self.folder / "different.ico"
        self.assertEqual(r.approved_launcher_icon(self.folder, explicit_icon, None), (explicit_icon, None))

    def test_icon_requires_paired_exact_notice(self):
        icon = self.folder / "art.ico"
        rights = self.folder / "rights.txt"
        icon.write_bytes(b"icon fixture")
        rights.write_text("SHA-256: " + hashlib.sha256(icon.read_bytes()).hexdigest(), encoding="utf-8")
        self.assertEqual(r.launcher_icon_args(None, None), [])
        self.assertEqual(r.launcher_icon_args(icon, rights), ["-LauncherIcon", icon, "-LauncherIconRights", rights])
        with self.assertRaisesRegex(ValueError, "Specify both"):
            r.launcher_icon_args(icon, None)
        with self.assertRaisesRegex(ValueError, "Specify both"):
            r.launcher_icon_args(None, rights)
        icon.write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError, "exact ICO"):
            r.launcher_icon_args(icon, rights)

    def test_release_passes_icon_to_prepare(self):
        icon = self.folder / "art.ico"
        rights = self.folder / "rights.txt"
        with patch.object(sys, "argv", ["release.py", "release", "--version", self.version,
                                         "--launcher-icon", str(icon), "--launcher-icon-rights", str(rights)]), \
                patch.object(r, "prepare", return_value=self.receipt) as build:
            r.main()
            self.assertEqual(build.call_args.args[-2:], (icon, rights))
        self.assertEqual(self.writes, ["draft"])

    def test_version(self):
        self.assertEqual(r.next_version([]), "0.1.0-alpha.1")
        self.assertEqual(r.next_version(["v0.1.0-alpha.9", "v0.1.0-alpha.10", "other"]), "0.1.0-alpha.11")

    def test_check_has_no_writes(self):
        self.invoke("check")
        self.assertEqual(self.writes, [])

    def test_draft_resume_then_reject_repeat(self):
        self.invoke("draft")
        self.assertEqual(self.writes, ["draft"])
        self.invoke("publish")
        with self.assertRaisesRegex(ValueError, "Tag already"):
            self.invoke("publish")
        self.assertEqual(self.writes, ["draft", "publish"])

    def test_publish_never_creates_or_pushes(self):
        with self.assertRaisesRegex(ValueError, "No existing draft"):
            self.invoke("publish")
        self.assertEqual(self.writes, [])

    def test_release_stops_at_draft(self):
        self.remote = "old"
        with patch.object(sys, "argv", ["release.py", "release", "--version", self.version]), \
                patch.object(r, "prepare", return_value=self.receipt):
            r.main()
        self.assertEqual(self.writes, ["push", "draft"])

    def test_engine_push_requires_opt_in(self):
        self.remote = "old"
        with self.assertRaisesRegex(ValueError, "Push RE"):
            self.invoke()
        self.assertEqual(self.writes, [])
        self.invoke(push=True)
        self.assertEqual(self.writes, ["push", "draft"])

    def test_failed_ci(self):
        self.conclusion = "failure"
        with self.assertRaisesRegex(ValueError, "CI failed"):
            self.invoke()
        self.assertEqual(self.writes, [])

    def test_local_change(self):
        self.files[1].write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError, "files changed"):
            self.invoke()
        self.assertEqual(self.writes, [])

    def test_upload_mismatch(self):
        self.corrupt = True
        with self.assertRaisesRegex(ValueError, "Asset not verified"):
            self.invoke()
        self.assertEqual(self.writes, ["draft"])

    def test_edited_draft_cannot_be_published(self):
        self.invoke()
        self.releases[self.tag]["body"] = "different notes"
        with self.assertRaisesRegex(ValueError, "notes changed"):
            self.invoke("publish")
        self.assertEqual(self.writes, ["draft"])

    def test_existing_draft_checks_its_pinned_revisions_after_main_advances(self):
        self.invoke()
        with patch.object(r, "revision", return_value="new main"):
            self.invoke("check")
        self.assertEqual(self.writes, ["draft"])

    def test_ci_waits_for_matching_run(self):
        run = dict(head_sha=self.engine, status="completed", conclusion="success", html_url="mock CI")
        with patch.object(r, "api", side_effect=[{"workflow_runs": []}, {"workflow_runs": [run]}]), \
                patch.object(r.time, "sleep") as sleep:
            r.check_ci(self.engine, 100)
            sleep.assert_called_once_with(20)

    def test_release_does_not_skip_existing_draft(self):
        self.invoke()
        with patch.object(sys, "argv", ["release.py", "release"]), patch.object(r, "prepare") as build:
            with self.assertRaisesRegex(ValueError, "Existing alpha draft"):
                r.main()
            build.assert_not_called()


if __name__ == "__main__":
    unittest.main()

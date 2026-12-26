import tempfile
import unittest
from pathlib import Path

import publish_build_size as publish
import render_build_size_comment as comment

SHA = "a" * 40
LATER_SHA = "b" * 40


def api_commit(sha, date):
    return {"sha": sha, "html_url": f"https://github.com/Azure/azclips/commit/{sha}",
            "commit": {"message": "m", "author": {"name": "a", "email": "a@x"},
                       "committer": {"name": "a", "email": "a@x", "date": date}, "tree": {"sha": "c" * 40}},
            "author": {"login": "a"}, "committer": {"login": "a"}}


def report(rid="linux-x64", variant="lean", package=100, disk=300):
    return {"product": "CLI", "rid": rid, "variant": variant, "package_size": package, "disk_size": disk,
            "file_count": 1,
            "components": [{"name": "core", "kind": "core", "disk_size": disk, "file_count": 1}]}


class PublishBuildSizeTests(unittest.TestCase):
    def publish(self, root, reports, sha=SHA, date="2026-12-01T00:00:00Z", date_ms=1):
        commit = publish.commit_entry(api_commit(sha, date))
        return publish.publish(reports, root, commit, date_ms, "https://github.com/Azure/azclips")

    def test_publish_is_idempotent_and_baseline_round_trips(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            reports = [report(), report(variant="full", package=110, disk=320), report("win-x64", package=90, disk=250)]
            self.assertTrue(self.publish(root, reports))
            self.assertFalse(self.publish(root, reports))
            baseline = {(item["rid"], item["variant"]): item for item in publish.load_baseline(root / publish.DATA_PATH)}
            self.assertEqual(3, len(baseline))
            self.assertEqual(110, baseline[("linux-x64", "full")]["package_size"])
            self.assertEqual(250, baseline[("win-x64", "lean")]["disk_size"])

    def test_older_commit_is_not_inserted_and_latest_wins(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.assertTrue(self.publish(root, [report(package=100)], LATER_SHA, "2026-12-02T00:00:00Z", 2))
            self.assertFalse(self.publish(root, [report(package=50)], SHA, "2026-12-01T00:00:00Z", 3))
            self.assertEqual(100, publish.load_baseline(root / publish.DATA_PATH)[0]["package_size"])

    def test_republishing_a_commit_adds_only_the_missing_distributions(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.assertTrue(self.publish(root, [report(package=100)]))
            both = [report(package=999), report("win-x64", package=90, disk=250)]
            self.assertTrue(self.publish(root, both))
            baseline = {(item["rid"], item["variant"]): item for item in publish.load_baseline(root / publish.DATA_PATH)}
            self.assertEqual(100, baseline[("linux-x64", "lean")]["package_size"])
            self.assertEqual(90, baseline[("win-x64", "lean")]["package_size"])

    def test_missing_or_bad_baseline_is_empty(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "data.js"
            self.assertEqual([], publish.load_baseline(path))
            path.write_text("not data", encoding="utf-8")
            self.assertEqual([], publish.load_baseline(path))

    def test_published_baseline_drives_comment_changes(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.publish(root, [report(package=1048576, disk=2097152)])
            text = comment.render_comment([report(package=2097152, disk=2097152)],
                                          publish.load_baseline(root / publish.DATA_PATH), {})
            self.assertIn("+1.00 MiB (+100.00%)", text)


if __name__ == "__main__":
    unittest.main()

import tempfile
import unittest
from pathlib import Path

import publish_build_size_releases as releases

A, B = "a" * 40, "b" * 40


def line(tag, commit, committed="2026-12-01T00:00:00Z"):
    return ('{"tag": "%s", "commit": "%s", "committed_at": "%s", "published_at": "%s", "url": "https://x/%s"}'
            % (tag, commit, committed, committed, tag))


class PublishReleasesTests(unittest.TestCase):
    def test_sorted_by_commit_time_and_deduplicated(self):
        text = "\n".join([line("v2", B, "2026-12-02T00:00:00Z"), "", line("v1", A), line("v2", B, "2026-12-02T00:00:00Z")])
        parsed = releases.parse_releases(text)
        self.assertEqual(["v1", "v2"], [item["tag"] for item in parsed])

    def test_rejects_bad_commit_and_missing_fields(self):
        with self.assertRaises(ValueError):
            releases.parse_releases(line("v1", "main"))
        with self.assertRaises(ValueError):
            releases.parse_releases('{"tag": "v1"}')

    def test_write_only_changes_when_content_differs(self):
        with tempfile.TemporaryDirectory() as tmp:
            parsed = releases.parse_releases(line("v1", A))
            self.assertTrue(releases.write(parsed, Path(tmp)))
            self.assertFalse(releases.write(parsed, Path(tmp)))
            text = (Path(tmp) / releases.RELEASES_PATH).read_text(encoding="utf-8")
            self.assertTrue(text.startswith(releases.PREFIX))


if __name__ == "__main__":
    unittest.main()

#!/usr/bin/env python3

import tempfile
import unittest
from pathlib import Path

import render_build_size_comment as comment


def report(variant, package, disk, rid="linux-x64"):
    return {"product": "CLI", "rid": rid, "variant": variant, "package_size": package,
            "disk_size": disk, "file_count": 1, "components": []}


class RenderCommentTests(unittest.TestCase):
    def test_marker_and_no_baseline(self):
        text = comment.render_comment([report("lean", 1048576, 2097152)], [], {})
        self.assertTrue(text.startswith(comment.MARKER))
        self.assertIn("No baseline", text)
        self.assertIn("| linux-x64 | 1.00 MiB | - | 2.00 MiB | - |", text)

    def test_separate_core_and_full_tables(self):
        reports = [report("lean", 1048576, 2097152, "win-x64"), report("full", 2097152, 3145728, "win-x64"),
                   report("lean", 1048576, 2097152, "linux-x64")]
        text = comment.render_comparison(reports, [])
        core, full = text.split("### Full")
        self.assertIn("### Core", core)
        self.assertEqual(core.count("| win-x64 |"), 1)
        self.assertIn("| linux-x64 |", core)
        self.assertNotIn("| linux-x64 |", full)
        self.assertIn("| win-x64 | 2.00 MiB | - | 3.00 MiB | - |", full)

    def test_deltas_against_baseline(self):
        text = comment.render_comment([report("lean", 1048576, 3145728)],
                                      [report("lean", 1048576, 2097152)], {})
        self.assertIn("| 1.00 MiB | 0 (+0.00%) | 3.00 MiB | +1.00 MiB (+50.00%) |", text)

    def test_empty_and_footer(self):
        build = {"commit": "a" * 40, "buildUrl": "https://dev.azure.com/o/p/_build/results?buildId=1"}
        text = comment.render_comment([], [], build)
        self.assertIn("No distribution archives were measured.", text)
        self.assertIn("`aaaaaaa`", text)

    def test_load_reports_skips_malformed(self):
        with tempfile.TemporaryDirectory() as root:
            folder = Path(root, "CLI", "linux-x64")
            folder.mkdir(parents=True)
            folder.joinpath("lean.json").write_text('{"rid": "linux-x64", "variant": "lean", '
                                                    '"package_size": 1, "disk_size": 2}')
            folder.joinpath("full.json").write_text("not json")
            self.assertEqual(len(comment.load_reports(Path(root))), 1)
            self.assertEqual(comment.load_reports(Path(root, "missing")), [])


if __name__ == "__main__":
    unittest.main()

#!/usr/bin/env python3

from contextlib import redirect_stdout
from io import StringIO
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import Mock, patch
import urllib.error
import urllib.request
import zipfile

import package_sizes as sizes


TARGET = "a" * 40
HEAD = "b" * 40
MERGE = "c" * 40


def report(commit=TARGET):
    return {
        "schemaVersion": 1, "measurementDefinition": sizes.DEFINITION,
        "signingState": "unsigned", "sdkVersion": "10.0.404",
        "source": {"commit": commit},
        "packages": [{"identity": "cli:win-x64:lean", "downloadBytes": 12,
                      "expandedBytes": 3, "files": [{"path": "az", "bytes": 3}]}],
    }


def existing_build(build_id=42, commit=TARGET):
    return {
        "id": build_id, "sourceVersion": commit,
        "definition": {"id": 1311, "name": "alpha"},
        "project": {"name": "public"},
        "repository": {"url": "https://github.com/Azure/azclips"},
    }


def source_build():
    return {
        "id": 42, "pipelineId": 1311, "pipeline": "alpha", "project": "public",
        "repository": "https://github.com/Azure/azclips", "branch": "refs/heads/main",
    }


class PackageSizeCiTests(unittest.TestCase):
    def test_pipeline_installs_pinned_sdk_before_collector_integration_tests(self):
        pipeline = (sizes.REPO / ".azure-pipelines/templates/dist/jobs/test-suite.yml").read_text(encoding="utf-8")
        linux = pipeline.split("- job: UnitTestsLinux\n", 1)[1].split("\n- job:", 1)[0]
        self.assertLess(linux.index("useGlobalJson: true"), linux.index("-p test_package_sizes.py"))

    def test_baseline_requires_exact_unsigned_compatible_measurements(self):
        baseline = report()
        self.assertTrue(sizes.compatible(baseline, TARGET, "10.0.404"))
        for field, value in (("schemaVersion", 2), ("signingState", "signed"),
                             ("measurementDefinition", "other"), ("sdkVersion", "9.0.0")):
            with self.subTest(field=field):
                self.assertFalse(sizes.compatible(dict(baseline, **{field: value}), TARGET, "10.0.404"))
        self.assertFalse(sizes.compatible(baseline, HEAD, "10.0.404"))
        self.assertFalse(sizes.compatible(dict(baseline, packages=[]), TARGET, "10.0.404"))
        self.assertFalse(sizes.compatible(dict(baseline, packages=baseline["packages"] * 2), TARGET, "10.0.404"))
        baseline["packages"][0]["expandedBytes"] = 99
        self.assertFalse(sizes.compatible(baseline, TARGET, "10.0.404"))

    def test_lookup_skips_unrelated_commits_and_expired_artifacts(self):
        api = Mock()
        api.builds.return_value = [existing_build(1, HEAD), existing_build(2), existing_build(3)]
        api.report.side_effect = [urllib.error.URLError("expired"), report()]
        api.artifact.side_effect = urllib.error.URLError("expired")
        self.assertEqual({"report": report()}, sizes.find_baseline(api, "refs/heads/main", TARGET, "10.0.404"))
        self.assertEqual([2, 3], [call.args[0] for call in api.report.call_args_list])

    def test_missing_inventory_reuses_an_existing_unsigned_distribution(self):
        api = Mock()
        api.builds.return_value = [existing_build()]
        api.report.side_effect = urllib.error.URLError("inventory not published")
        self.assertEqual({"build": source_build()}, sizes.find_baseline(api, "refs/heads/main", TARGET, "10.0.404"))
        api.artifact.assert_called_once_with(42, "Final_Build_Distribution")

    def test_compatible_inventory_is_preferred_over_measuring_existing_packages(self):
        api = Mock()
        api.builds.return_value = [existing_build(41), existing_build(42)]
        api.report.side_effect = [urllib.error.URLError("expired"), report()]
        self.assertEqual({"report": report()}, sizes.find_baseline(api, "refs/heads/main", TARGET, "10.0.404"))

    def test_missing_or_expired_distribution_does_not_select_another_commit(self):
        api = Mock()
        api.builds.return_value = [existing_build(1, HEAD), existing_build(2)]
        api.report.side_effect = urllib.error.URLError("expired")
        api.artifact.side_effect = urllib.error.URLError("expired")
        self.assertIsNone(sizes.find_baseline(api, "refs/heads/main", TARGET, "10.0.404"))
        api.artifact.assert_called_once_with(2, "Final_Build_Distribution")

    def test_resolution_uses_validation_merge_first_parent_and_publishes_cache(self):
        env = {
            "BUILD_SOURCEVERSION": MERGE, "BUILD_SOURCEBRANCH": "refs/pull/42/merge",
            "SYSTEM_PULLREQUEST_TARGETBRANCH": "main",
        }
        with tempfile.TemporaryDirectory() as temporary, patch.dict(os.environ, env, clear=True), \
                patch.object(sizes, "run", side_effect=[f"{TARGET} {HEAD}\n", '{"sdk":{"version":"10.0.404"}}']) as run, \
                patch.object(sizes, "BuildApi") as api, \
                patch.object(sizes, "find_baseline", return_value={"report": report()}) as lookup, \
                redirect_stdout(StringIO()) as stdout:
            destination = Path(temporary)
            (destination / "cached").mkdir()
            (destination / "cached/sizes.json").write_text(json.dumps(report(HEAD)))
            sizes.resolve(destination)
            self.assertEqual(TARGET, json.loads((destination / "context.json").read_text())["commit"])
            self.assertEqual(TARGET, json.loads((destination / "cached/sizes.json").read_text())["source"]["commit"])
            lookup.assert_called_once_with(api.return_value, "refs/heads/main", TARGET, "10.0.404")
            self.assertIn("BaselinePackagesAvailable;isOutput=true]false", stdout.getvalue())
            self.assertEqual(f"{TARGET}:global.json", run.call_args_list[1].args[0][-1])

    def test_resolution_selects_existing_build_for_download_without_packaging(self):
        with tempfile.TemporaryDirectory() as temporary, patch.dict(os.environ, {
            "BUILD_SOURCEVERSION": MERGE, "BUILD_SOURCEBRANCH": "refs/pull/42/merge",
            "SYSTEM_PULLREQUEST_TARGETBRANCH": "main",
        }, clear=True), patch.object(sizes, "run", side_effect=[
            f"{TARGET} {HEAD}", '{"sdk":{"version":"10.0.404"}}'
        ]) as run, patch.object(sizes, "BuildApi"), \
                patch.object(sizes, "find_baseline", return_value={"build": source_build()}), \
                redirect_stdout(StringIO()) as stdout:
            destination = Path(temporary)
            sizes.resolve(destination)
            self.assertEqual(source_build(), json.loads((destination / "context.json").read_text())["build"])
            self.assertIn("BaselineBuildId;isOutput=true]42", stdout.getvalue())
            self.assertIn("BaselinePackagesAvailable;isOutput=true]true", stdout.getvalue())
            self.assertEqual(2, run.call_count)
            self.assertTrue(all(call.args[0][0] == "git" for call in run.call_args_list))

    def test_resolution_reports_unavailable_history_without_building_packages(self):
        with tempfile.TemporaryDirectory() as temporary, patch.dict(os.environ, {
            "BUILD_SOURCEVERSION": MERGE, "BUILD_SOURCEBRANCH": "refs/pull/42/merge",
            "SYSTEM_PULLREQUEST_TARGETBRANCH": "refs/heads/main",
        }, clear=True), patch.object(sizes, "run", side_effect=[
            f"{TARGET} {HEAD}", '{"sdk":{"version":"10.0.404"}}'
        ]) as run, patch.object(sizes, "BuildApi", side_effect=urllib.error.URLError("denied")), \
                redirect_stdout(StringIO()) as stdout:
            sizes.resolve(Path(temporary))
            self.assertFalse((Path(temporary) / "cached").exists())
            self.assertIn("BaselinePackagesAvailable;isOutput=true]false", stdout.getvalue())
            self.assertEqual(2, run.call_count)

    def test_resolution_refuses_to_guess_target_for_non_merge_build(self):
        with patch.dict(os.environ, {"BUILD_SOURCEVERSION": MERGE, "BUILD_SOURCEBRANCH": "refs/heads/main"}, clear=True):
            with self.assertRaisesRegex(ValueError, "merge ref"):
                sizes.resolve(Path("unused"))
        with patch.dict(os.environ, {"BUILD_SOURCEVERSION": MERGE, "BUILD_SOURCEBRANCH": "refs/pull/42/merge"}, clear=True), \
                patch.object(sizes, "run", return_value=HEAD):
            with self.assertRaisesRegex(ValueError, "parents"):
                sizes.resolve(Path("unused"))

    def test_measurement_preserves_original_build_identity_and_sdk(self):
        with patch.object(sizes, "run") as run, patch.dict(os.environ, {
            "BUILD_BUILDID": "999", "BUILD_DEFINITIONNAME": "PR",
            "BUILD_SOURCEBRANCH": "refs/pull/42/merge",
        }, clear=True):
            sizes.measure(Path("packages"), Path("report"), commit=TARGET, sdk="9.0.100", build=source_build())
            command = run.call_args.args[0]
            self.assertEqual("collect", command[command.index("--") + 1])
            self.assertEqual(TARGET, command[command.index("--source-commit") + 1])
            self.assertEqual("9.0.100", command[command.index("--sdk-version") + 1])
            self.assertEqual("42", run.call_args.kwargs["env"]["BUILD_BUILDID"])
            self.assertEqual("alpha", run.call_args.kwargs["env"]["BUILD_DEFINITIONNAME"])
            self.assertEqual("refs/heads/main", run.call_args.kwargs["env"]["BUILD_SOURCEBRANCH"])

    def test_missing_baseline_publishes_current_sizes_without_fabricated_deltas(self):
        with tempfile.TemporaryDirectory() as temporary, patch.object(sizes, "run") as run, redirect_stdout(StringIO()):
            root = Path(temporary)
            (root / "context.json").write_text(json.dumps({"commit": TARGET}))
            (root / "current.json").write_text(json.dumps(report(HEAD)))
            sizes.compare(root, root / "current.json", root / "output")
            result = json.loads((root / "output/comparison.json").read_text())
            self.assertEqual("baseline-unavailable", result["status"])
            self.assertEqual(TARGET, result["baselineCommit"])
            self.assertEqual(report(HEAD), result["current"])
            self.assertNotIn("baseline", result)
            self.assertIn("No packages were rebuilt", (root / "output/summary.md").read_text())
            run.assert_not_called()

    def test_unavailable_baseline_ignores_stale_cached_inventory(self):
        with tempfile.TemporaryDirectory() as temporary, patch.object(sizes, "run") as run, redirect_stdout(StringIO()):
            root = Path(temporary)
            (root / "context.json").write_text(json.dumps({"commit": TARGET, "baselineReady": False}))
            (root / "current.json").write_text(json.dumps(report(HEAD)))
            (root / "cached").mkdir()
            (root / "cached/sizes.json").write_text(json.dumps(report()))
            (root / "output").mkdir()
            (root / "output/baseline-sizes.json").write_text(json.dumps(report()))
            sizes.compare(root, root / "current.json", root / "output")
            self.assertEqual("baseline-unavailable", json.loads((root / "output/comparison.json").read_text())["status"])
            self.assertFalse((root / "output/baseline-sizes.json").exists())
            run.assert_not_called()

    def test_real_existing_archive_collection_and_comparison_leave_packages_unchanged(self):
        with tempfile.TemporaryDirectory() as temporary, redirect_stdout(StringIO()):
            root = Path(temporary)
            packages = root / "packages"
            packages.mkdir()
            archive = packages / "azcli-lean-1.0-win-x64.zip"
            with zipfile.ZipFile(archive, "w") as package:
                package.writestr("az.exe", b"existing payload")
            original = archive.read_bytes()
            context = root / "context"
            context.mkdir()
            (context / "context.json").write_text(json.dumps({
                "commit": TARGET, "sdkVersion": sizes.sdk_version(sizes.REPO), "build": source_build(),
            }))
            sizes.collect_baseline(context, packages)
            sizes.measure(packages, root / "current", commit=HEAD)
            sizes.compare(context, root / "current/sizes.json", root / "comparison")
            baseline = json.loads((root / "comparison/baseline-sizes.json").read_text())
            self.assertEqual("42", baseline["source"]["buildId"])
            self.assertEqual(TARGET, baseline["source"]["commit"])
            self.assertEqual("refs/heads/main", baseline["source"]["branch"])
            self.assertEqual(len(b"existing payload"), baseline["packages"][0]["expandedBytes"])
            self.assertEqual(original, archive.read_bytes())
            self.assertTrue((root / "comparison/summary.md").is_file())

    def test_product_subprocesses_do_not_receive_lookup_credentials(self):
        with patch.dict(os.environ, {
            "SYSTEM_ACCESSTOKEN": "not-a-real-token", "GH_TOKEN": "not-a-real-token",
            "ENDPOINT_AUTH_SYSTEMVSSCONNECTION": "not-a-real-token", "NORMAL": "value",
        }, clear=True), patch.object(sizes.subprocess, "run") as run:
            sizes.run(["dotnet", "run"])
            self.assertEqual({"NORMAL": "value"}, run.call_args.kwargs["env"])

    def test_artifact_redirect_does_not_forward_authorization(self):
        request = urllib.request.Request("https://dev.azure.com/org/artifacts", headers={"Authorization": "Bearer placeholder"})
        redirected = sizes.SafeRedirect().redirect_request(request, None, 302, "", {}, "https://example.blob.core.windows.net/report")
        self.assertFalse(redirected.has_header("Authorization"))
        with self.assertRaises(ValueError):
            sizes.SafeRedirect().redirect_request(request, None, 302, "", {}, "http://dev.azure.com/report")


if __name__ == "__main__":
    unittest.main()

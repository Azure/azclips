#!/usr/bin/env python3

from contextlib import redirect_stdout
from io import StringIO
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
from unittest.mock import Mock, patch
import urllib.error
import urllib.request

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


class PackageSizeCiTests(unittest.TestCase):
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
        api.builds.return_value = [
            {"id": 1, "sourceVersion": HEAD},
            {"id": 2, "sourceVersion": TARGET},
            {"id": 3, "sourceVersion": TARGET},
        ]
        api.report.side_effect = [urllib.error.URLError("expired"), report()]
        self.assertEqual(TARGET, sizes.find_baseline(api, "refs/heads/main", TARGET, "10.0.404")["source"]["commit"])
        self.assertEqual([2, 3], [call.args[0] for call in api.report.call_args_list])

    def test_resolution_uses_validation_merge_first_parent_and_publishes_cache(self):
        env = {
            "BUILD_SOURCEVERSION": MERGE, "BUILD_SOURCEBRANCH": "refs/pull/42/merge",
            "SYSTEM_PULLREQUEST_TARGETBRANCH": "main",
        }
        with tempfile.TemporaryDirectory() as temporary, patch.dict(os.environ, env, clear=True), \
                patch.object(sizes, "run", side_effect=[f"{TARGET} {HEAD}\n", '{"sdk":{"version":"10.0.404"}}']) as run, \
                patch.object(sizes, "BuildApi") as api, patch.object(sizes, "find_baseline", return_value=report()) as lookup, \
                redirect_stdout(StringIO()) as stdout:
            destination = Path(temporary)
            sizes.resolve(destination)
            self.assertEqual(TARGET, json.loads((destination / "context.json").read_text())["commit"])
            self.assertTrue((destination / "cached/sizes.json").is_file())
            lookup.assert_called_once_with(api.return_value, "refs/heads/main", TARGET, "10.0.404")
            self.assertIn("BaselineReady;isOutput=true]true", stdout.getvalue())
            self.assertEqual(f"{TARGET}:global.json", run.call_args_list[1].args[0][-1])

    def test_resolution_falls_back_to_native_build_on_unavailable_history(self):
        with tempfile.TemporaryDirectory() as temporary, patch.dict(os.environ, {
            "BUILD_SOURCEVERSION": MERGE, "BUILD_SOURCEBRANCH": "refs/pull/42/merge",
            "SYSTEM_PULLREQUEST_TARGETBRANCH": "refs/heads/main",
        }, clear=True), patch.object(sizes, "run", side_effect=[
            f"{TARGET} {HEAD}", '{"sdk":{"version":"10.0.404"}}'
        ]), patch.object(sizes, "BuildApi", side_effect=urllib.error.URLError("denied")), redirect_stdout(StringIO()) as stdout:
            sizes.resolve(Path(temporary))
            self.assertFalse((Path(temporary) / "cached").exists())
            self.assertIn("BaselineReady;isOutput=true]false", stdout.getvalue())

    def test_resolution_refuses_to_guess_target_for_non_merge_build(self):
        with patch.dict(os.environ, {"BUILD_SOURCEVERSION": MERGE, "BUILD_SOURCEBRANCH": "refs/heads/main"}, clear=True):
            with self.assertRaisesRegex(ValueError, "merge ref"):
                sizes.resolve(Path("unused"))
        with patch.dict(os.environ, {"BUILD_SOURCEVERSION": MERGE, "BUILD_SOURCEBRANCH": "refs/pull/42/merge"}, clear=True), \
                patch.object(sizes, "run", return_value=HEAD):
            with self.assertRaisesRegex(ValueError, "parents"):
                sizes.resolve(Path("unused"))

    def test_native_fallback_builds_both_profiles_using_target_scripts(self):
        for rid, script in (("win-arm64", "windows"), ("osx-x64", "macos"), ("linux-musl-arm64", "linux")):
            with self.subTest(rid=rid), patch.object(sizes, "run") as run, patch.object(sizes, "measure") as measure, \
                    patch.dict(os.environ, {"PACKAGE_SIZE_ARTIFACT_VERSION": "1.0-pr.42"}):
                source, output, common = Path("target"), Path("output"), Path("common")
                sizes.build_native(source, output, common, TARGET, rid)
                self.assertEqual(2, run.call_count)
                self.assertEqual(["lean", "full"], [call.kwargs["env"]["PACKAGE_PROFILE"] for call in run.call_args_list])
                self.assertTrue(all(call.kwargs["cwd"] == source for call in run.call_args_list))
                self.assertIn(script, str(run.call_args.args[0]))
                measure.assert_called_once_with(output, output / "report", source=source, commit=TARGET)

    def test_product_subprocesses_do_not_receive_lookup_credentials(self):
        with patch.dict(os.environ, {
            "SYSTEM_ACCESSTOKEN": "not-a-real-token", "GH_TOKEN": "not-a-real-token",
            "ENDPOINT_AUTH_SYSTEMVSSCONNECTION": "not-a-real-token", "NORMAL": "value",
        }, clear=True), patch.object(sizes.subprocess, "run") as run:
            sizes.run(["dotnet", "build"])
            self.assertEqual({"NORMAL": "value"}, run.call_args.kwargs["env"])

    def test_artifact_redirect_does_not_forward_authorization(self):
        request = urllib.request.Request("https://dev.azure.com/org/artifacts", headers={"Authorization": "Bearer placeholder"})
        redirected = sizes.SafeRedirect().redirect_request(request, None, 302, "", {}, "https://example.blob.core.windows.net/report")
        self.assertFalse(redirected.has_header("Authorization"))
        with self.assertRaises(ValueError):
            sizes.SafeRedirect().redirect_request(request, None, 302, "", {}, "http://dev.azure.com/report")

    def test_baseline_worktree_rejects_non_sha_and_existing_paths(self):
        with self.assertRaises(ValueError):
            sizes.prepare(Path("unused"), "main; unexpected")
        with tempfile.TemporaryDirectory() as temporary:
            with self.assertRaisesRegex(ValueError, "new directory"):
                sizes.prepare(Path(temporary), TARGET)

    def test_prepare_unregisters_only_its_missing_worktree_and_cleanup_requires_ownership(self):
        with tempfile.TemporaryDirectory() as temporary:
            source = Path(temporary) / "baseline"

            def git(command, **kwargs):
                if command[1:3] == ["worktree", "list"]:
                    return f"worktree {source.resolve()}\n\nworktree unrelated\n"
                if command[1:3] == ["worktree", "add"]:
                    source.mkdir()

            with patch.object(sizes, "run", side_effect=git) as run:
                sizes.prepare(source, TARGET)
                self.assertIn(unittest.mock.call(["git", "worktree", "remove", source]), run.call_args_list)
                sizes.cleanup(source)
                self.assertEqual(["git", "worktree", "remove", "--force", source], run.call_args.args[0])
            with self.assertRaisesRegex(ValueError, "not owned"):
                sizes.cleanup(source)

    def test_real_git_worktree_round_trip_and_missing_agent_directory_recovery(self):
        with tempfile.TemporaryDirectory() as temporary:
            repository = Path(temporary) / "repository"
            worktree = Path(temporary) / "baseline"
            subprocess.run(["git", "init", str(repository)], check=True, capture_output=True)
            subprocess.run([
                "git", "-C", str(repository), "-c", "user.name=Fixture",
                "-c", "user.email=fixture@example.invalid", "-c", "commit.gpgsign=false",
                "-c", "core.hooksPath=unused-hooks", "commit", "--allow-empty", "-m", "fixture",
            ], check=True, capture_output=True)
            commit = subprocess.run(["git", "-C", str(repository), "rev-parse", "HEAD"],
                                    check=True, capture_output=True, text=True).stdout.strip()

            def execute(command, **kwargs):
                result = subprocess.run([str(value) for value in command], cwd=repository,
                                        check=True, capture_output=True, text=True)
                return result.stdout

            with patch.object(sizes, "REPO", repository), patch.object(sizes, "run", side_effect=execute):
                sizes.prepare(worktree, commit)
                self.assertTrue((worktree / ".git").is_file())
                status = subprocess.run(["git", "status", "--porcelain"], cwd=worktree,
                                        check=True, capture_output=True, text=True).stdout
                self.assertEqual("", status)
                sizes.cleanup(worktree)
                self.assertFalse(worktree.exists())
                sizes.prepare(worktree, commit)
                shutil.rmtree(worktree)
                sizes.prepare(worktree, commit)
                sizes.cleanup(worktree)
                self.assertFalse(worktree.exists())


if __name__ == "__main__":
    unittest.main()

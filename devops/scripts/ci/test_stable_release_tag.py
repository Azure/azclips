#!/usr/bin/env python3

import os
from datetime import datetime, timedelta, timezone
from pathlib import Path
import shutil
import subprocess
import tempfile
import textwrap
import unittest
from zoneinfo import ZoneInfo


class StableReleaseScheduleTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.bash = shutil.which("bash")
        if not cls.bash:
            raise RuntimeError("Bash is required to test stable-release scheduling.")
        pipeline_path = Path(__file__).resolve().parents[3] / ".azure-pipelines/azclips-trigger-stable-release.yml"
        pipeline = pipeline_path.read_text(encoding="utf-8")
        end = pipeline.index("      displayName: Evaluate Sydney Release Schedule")
        marker = "    - bash: |\n"
        start = pipeline.rindex(marker, 0, end) + len(marker)
        cls.schedule_script = textwrap.dedent(pipeline[start:end])

    def run_schedule(self, timestamp, schedule, reason="Schedule"):
        # Freeze only the clock read; calendar/timezone conversions use real date.
        clock = """
date() {
  if [[ "$*" == "-u +%Y-%m-%dT%H:%M:%SZ" ]]; then
    printf '%s\\n' "$FIXTURE_NOW"
  else
    command date "$@"
  fi
}
"""
        return subprocess.run(
            [self.bash, "--noprofile", "--norc", "-s"],
            input=clock + self.schedule_script,
            env={
                **os.environ,
                "FIXTURE_NOW": timestamp,
                "BUILD_REASON": reason,
                "CRON_SCHEDULE": schedule,
            },
            capture_output=True,
            text=True,
            timeout=10,
        )

    def test_fortnightly_schedule_across_year_and_dst_boundaries(self):
        anchor = datetime(2026, 12, 14).date()
        sunday = datetime(2026, 12, 6, tzinfo=timezone.utc)
        for week in range(60):
            for hour, offset_name in ((21, "AEDT"), (22, "AEST")):
                now = sunday + timedelta(weeks=week, hours=hour)
                local = now.astimezone(ZoneInfo("Australia/Sydney"))
                days = (local.date() - anchor).days
                expected = days >= 0 and days % 14 == 0 and local.hour == 8
                with self.subTest(timestamp=now.isoformat()):
                    result = self.run_schedule(
                        now.strftime("%Y-%m-%dT%H:%M:%SZ"),
                        f"Stable release Monday 08:00 {offset_name}",
                    )
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                    self.assertIn(
                        f"##vso[task.setvariable variable=RunRelease;isOutput=true]{str(expected).lower()}",
                        result.stdout,
                    )

    def test_non_scheduled_runs_and_unknown_schedule(self):
        for reason in ("Manual", "IndividualCI", "BatchedCI"):
            with self.subTest(reason=reason):
                result = self.run_schedule("2026-12-13T21:00:00Z", "", reason)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertIn("RunRelease;isOutput=true]false", result.stdout)
        result = self.run_schedule("2026-12-13T21:00:00Z", "unknown")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("ERROR: Unrecognized stable release schedule.", result.stdout)


class StableReleasePrTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.bash = shutil.which("bash")
        if not cls.bash:
            raise RuntimeError("Bash is required to test stable-release PR creation.")
        pipeline_path = Path(__file__).resolve().parents[3] / ".azure-pipelines/azclips-trigger-stable-release.yml"
        pipeline = pipeline_path.read_text(encoding="utf-8")
        end = pipeline.index("      name: CreateStableReleasePr")
        marker = "    - bash: |\n"
        start = pipeline.rindex(marker, 0, end) + len(marker)
        cls.pr_script = (
            textwrap.dedent(pipeline[start:end])
            .replace("$(StableVersion)", "1.2.4")
            .replace("$(StableTargetBranch)", "main")
            .replace("$(StableVersionBranch)", "release/trigger-stable-release-1.2.4")
            .replace("$(StableTag)", "")
            .replace("$(GitHubTargetRepo)", "fixture/release")
        )

    def run_pr_step(self, create_exit=0, merge_exit=0):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            bin_directory = root / "bin"
            bin_directory.mkdir()
            (bin_directory / "git").write_text("#!/bin/bash\nexit 0\n", encoding="utf-8")
            (bin_directory / "gh").write_text(
                '#!/bin/bash\nprintf "%s\\n" "$*" >> "$GH_CALLS"\n'
                'if [[ "$1 $2" == "pr create" ]]; then\n'
                '  [[ "$CREATE_EXIT" == 0 ]] && echo https://github.com/fixture/release/pull/7\n'
                '  exit "$CREATE_EXIT"\nfi\n'
                'exit "$MERGE_EXIT"\n',
                encoding="utf-8",
            )
            for tool in bin_directory.iterdir():
                tool.chmod(0o755)
            calls = root / "gh-calls"
            result = subprocess.run(
                [self.bash, "--noprofile", "--norc", "-s"],
                input=self.pr_script,
                cwd=root,
                env={
                    "PATH": f"{bin_directory}{os.pathsep}{os.defpath}",
                    "GH_TOKEN": "fixture-token",
                    "GH_CALLS": str(calls),
                    "CREATE_EXIT": str(create_exit),
                    "MERGE_EXIT": str(merge_exit),
                },
                capture_output=True,
                text=True,
                timeout=30,
            )
            gh_calls = calls.read_text(encoding="utf-8").splitlines() if calls.exists() else []
            return result, gh_calls

    def test_enables_squash_auto_merge_on_created_pr(self):
        result, calls = self.run_pr_step()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(
            calls[-1], "pr merge https://github.com/fixture/release/pull/7 --repo fixture/release --auto --squash"
        )
        self.assertNotIn("task.complete", result.stdout)
        self.assertIn("StableVersion;isOutput=true]1.2.4", result.stdout)

    def test_auto_merge_failure_warns_without_failing(self):
        result, _ = self.run_pr_step(merge_exit=1)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("##vso[task.logissue type=warning]Could not enable auto-merge", result.stdout)
        self.assertIn("##vso[task.complete result=SucceededWithIssues;]", result.stdout)

    def test_pr_creation_failure_fails_before_auto_merge(self):
        result, calls = self.run_pr_step(create_exit=1)
        self.assertNotEqual(result.returncode, 0)
        self.assertFalse(any(call.startswith("pr merge") for call in calls), calls)


class StableReleaseTagTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if os.name == "nt":
            cls.bash = str(Path(os.environ.get("ProgramFiles", r"C:\Program Files")) / "Git/bin/bash.exe")
            if not Path(cls.bash).is_file():
                raise RuntimeError("Git Bash is required to test stable-release tagging on Windows.")
        else:
            cls.bash = shutil.which("bash")
            if not cls.bash:
                raise RuntimeError("Bash is required to test stable-release tagging.")

        pipeline_path = Path(__file__).resolve().parents[3] / ".azure-pipelines/azclips-trigger-stable-release.yml"
        pipeline = pipeline_path.read_text(encoding="utf-8")
        end = pipeline.index("      displayName: Validate And Create Stable Tag")
        marker = "    - bash: |\n"
        start = pipeline.rindex(marker, 0, end) + len(marker)
        cls.tag_script = textwrap.dedent(pipeline[start:end])

    def run_command(self, *args, input_text=None):
        result = subprocess.run(
            args, input=input_text, cwd=self.work, env=self.environment, capture_output=True, text=True, timeout=30
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        return result.stdout.strip()

    def test_tagging_release_commits_with_notice(self):
        scenarios = (
            ("version and root NOTICE", True, None, True),
            ("NOTICE without a version bump", False, None, False),
            ("version, NOTICE, and product code", True, "src/CLI/Program.cs", False),
            ("version, NOTICE, and nested NOTICE", True, "docs/NOTICE", False),
        )
        for name, bump_version, extra_path, expect_tag in scenarios:
            with self.subTest(name=name), tempfile.TemporaryDirectory() as directory:
                root = Path(directory).resolve()
                self.work = root / "work"
                self.work.mkdir()
                origin = root / "origin.git"
                self.environment = {
                    **os.environ,
                    "GIT_CONFIG_NOSYSTEM": "1",
                    "GIT_CONFIG_GLOBAL": os.devnull,
                    "GIT_TERMINAL_PROMPT": "0",
                    "GH_TOKEN": "fixture-token",
                }
                self.run_command("git", "init", "--bare", str(origin))
                self.run_command("git", "init", "-b", "main")
                self.run_command("git", "config", "user.name", "Release test")
                self.run_command("git", "config", "user.email", "release-test@example.invalid")
                self.run_command("git", "remote", "add", "origin", origin.as_uri())
                # Route the production script's GitHub push to the local fixture.
                self.run_command(
                    "git", "config", f"url.{origin.as_uri()}.insteadOf", "https://github.com/fixture/release.git"
                )
                project = self.work / "src/CLI/Core.Cli.csproj"
                project.parent.mkdir(parents=True)
                project.write_text(
                    "<Project>\n<PropertyGroup>\n<Version>0.1.0</Version>\n</PropertyGroup>\n</Project>\n",
                    encoding="utf-8",
                )
                notice = self.work / "NOTICE"
                notice.write_text("Previous attribution\n", encoding="utf-8")
                self.run_command("git", "add", ".")
                self.run_command("git", "commit", "-m", "Initial fixture")

                notice.write_text("Updated official attribution\n", encoding="utf-8")
                if bump_version:
                    project.write_text(
                        project.read_text(encoding="utf-8").replace("0.1.0", "0.1.1"), encoding="utf-8"
                    )
                if extra_path:
                    extra_file = self.work / extra_path
                    extra_file.parent.mkdir(parents=True, exist_ok=True)
                    extra_file.write_text("Unrelated change\n", encoding="utf-8")
                self.run_command("git", "add", ".")
                self.run_command("git", "commit", "-m", "Prepare release fixture")
                self.run_command("git", "push", "origin", "main")
                commit = self.run_command("git", "rev-parse", "HEAD")
                script = (
                    self.tag_script.replace("$(Build.SourceVersion)", commit)
                    .replace("$(Build.SourceBranch)", "refs/heads/main")
                    .replace("$(GitHubTargetRepo)", "fixture/release")
                )

                output = self.run_command(self.bash, "--noprofile", "--norc", "-s", input_text=script)

                tags = self.run_command("git", "--git-dir", str(origin), "tag", "--list").splitlines()
                if expect_tag:
                    self.assertEqual(len(tags), 1, output)
                    self.assertRegex(tags[0], r"^v0\.1\.1\.\d{8}T\d{6}Z$")
                    tagged_commit = self.run_command(
                        "git", "--git-dir", str(origin), "rev-parse", f"{tags[0]}^{{commit}}"
                    )
                    self.assertEqual(tagged_commit, commit)
                    self.assertIn("Created and pushed", output)
                else:
                    self.assertEqual(tags, [], output)
                    self.assertIn("Skipping stable tag creation", output)


if __name__ == "__main__":
    unittest.main()

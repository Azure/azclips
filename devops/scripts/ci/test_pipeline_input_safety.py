#!/usr/bin/env python3

import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import textwrap
import unittest
from unittest.mock import patch

if __package__:
    from . import verify_beta_build
else:
    import verify_beta_build


_expression_token = re.compile(r"\s*(?:(?P<string>'(?:[^']|'')*')|(?P<name>[A-Za-z_][\w.]*)|(?P<punct>[(),\[\]]))")


def evaluate_condition(expression, variables, job_status="Succeeded", parameters=None):
    """Evaluates the subset of Azure Pipelines expressions used by the pipeline fixtures."""
    tokens = []
    position = 0
    expression = expression.strip()
    while position < len(expression):
        match = _expression_token.match(expression, position)
        if not match or match.end() == position:
            raise ValueError(f"Unsupported expression: {expression}")
        tokens.append(match)
        position = match.end()
    tokens.reverse()

    def expect(value):
        token = tokens.pop()
        if token.group("punct") != value:
            raise ValueError(f"Expected '{value}' in: {expression}")

    def parse():
        token = tokens.pop()
        if token.group("string") is not None:
            return token.group("string")[1:-1].replace("''", "'")
        name = token.group("name")
        if name == "variables":
            expect("[")
            key = parse()
            expect("]")
            return variables.get(key, "")
        if name.startswith("parameters."):
            return (parameters or {})[name.split(".", 1)[1]]
        if name.startswith("dependencies.") and name.endswith(".result"):
            return variables.get(name, "")
        if name in ("true", "false"):
            return name == "true"
        expect("(")
        arguments = []
        while tokens[-1].group("punct") != ")":
            arguments.append(parse())
            if tokens[-1].group("punct") == ",":
                tokens.pop()
        tokens.pop()
        functions = {
            "and": lambda *values: all(values),
            "or": lambda *values: any(values),
            "not": lambda value: not value,
            "eq": lambda left, right: str(left).lower() == str(right).lower(),
            "ne": lambda left, right: str(left).lower() != str(right).lower(),
            "always": lambda: True,
            "succeeded": lambda: job_status in ("Succeeded", "SucceededWithIssues"),
            "succeededOrFailed": lambda: job_status != "Canceled",
            "failed": lambda: job_status == "Failed",
            "canceled": lambda: job_status == "Canceled",
        }
        return functions[name](*arguments)

    result = parse()
    if tokens:
        raise ValueError(f"Unexpected trailing tokens in: {expression}")
    return result


def expand_publish_template(template, parameters):
    """Expands publish-artifact.yml's top-level ${{ if }} blocks into the steps that would run."""
    steps = []
    for block in re.finditer(r"(?m)^- \$\{\{ if (?P<test>.+) \}\}:\n(?P<body>(?:  .*\n|\n)*)", template):
        if not evaluate_condition(block.group("test"), {}, parameters=parameters):
            continue
        for step in re.finditer(r"(?m)^  - (?P<kind>bash|task): ?.*\n(?P<body>(?:    .*\n|\n)*)", block.group("body")):
            body = re.sub(r"\$\{\{ parameters\.(\w+) \}\}", lambda match: parameters[match.group(1)], step.group("body"))
            artifact = re.search(r"(?m)^      (?:artifact|ArtifactName): (.+)$", body)
            steps.append(
                {
                    "kind": step.group("kind"),
                    "condition": re.search(r"(?m)^    condition: (.+)$", body).group(1),
                    "artifact": artifact.group(1) if artifact else None,
                }
            )
    return steps


class PipelineStepTestCase(unittest.TestCase):
    """Shared Bash-step harness; all commands run against local stubs."""

    payloads = (
        "bad'; printf INJECTION_EXECUTED >&2; #",
        'bad"; printf INJECTION_EXECUTED >&2; #',
        "$(printf INJECTION_EXECUTED >&2)",
        "`printf INJECTION_EXECUTED >&2`",
        "bad\nprintf INJECTION_EXECUTED >&2",
    )
    logging_payloads = (
        "##vso[task.complete result=Failed;]forced-failure",
        "prefix ##vso[task.setvariable variable=Injected]yes",
        "safe\n##vso[build.addbuildtag]injected",
        "##vso##vso[[task.complete result=Failed;]nested",
    )

    def assert_logging_commands(self, stdout, expected=()):
        commands = [line for line in stdout.splitlines() if "##vso[" in line]
        self.assertEqual(commands, list(expected), stdout)

    @classmethod
    def setUpClass(cls):
        cls.bash = shutil.which("bash")
        if not cls.bash:
            raise RuntimeError("Bash is required to test pipeline input safety.")
        cls.pipeline_root = Path(__file__).resolve().parents[3] / ".azure-pipelines"

    def load_step(self, filename, display_name, replacements):
        # YAML permits an unterminated final line; the extraction regex expects
        # line delimiters, including for the last task's environment mapping.
        pipeline = (self.pipeline_root / filename).read_text(encoding="utf-8").rstrip("\n") + "\n"
        # Steps sit at least four columns in, so a job with the same display name is not matched.
        end = re.search(rf"(?m)^ {{4,}}displayName: {re.escape(display_name)}\n", pipeline).start()
        end = pipeline.index(f"displayName: {display_name}\n", end)
        marker = "- bash: |\n"
        start = pipeline.rindex(marker, 0, end) + len(marker)
        script_end = pipeline.rfind("\n", start, end)
        script = textwrap.dedent(pipeline[start:script_end])
        env_match = re.match(
            r"(?: *(?:condition|retryCountOnTaskFailure): [^\n]+\n)* *env:\n(?P<entries>(?: +(?:#[^\n]*|[A-Z][A-Z0-9_]*: [^\n]+)\n)+)",
            pipeline[end + len(f"displayName: {display_name}\n"):],
        )
        self.assertIsNotNone(env_match, f"Missing task environment for {display_name}")
        environment = {}
        for entry in textwrap.dedent(env_match.group("entries")).splitlines():
            if entry.startswith("#"):
                continue
            name, value = entry.split(": ", 1)
            self.assertIn(value, replacements, f"Unexpected environment mapping: {entry}")
            environment[name] = replacements[value]
        # Model Azure substitution in script source too, so restoring an unsafe
        # inline expression causes the execution assertions below to fail.
        for expression, value in replacements.items():
            script = script.replace(expression, value)
        return script, environment

    def run_step(self, script, environment, directory):
        # Git Bash's Windows launcher prepends its real tools to PATH. Restore
        # fixture precedence inside Bash so git/curl resolve to stubs, not the host.
        if os.name == "nt" and "PATH" in environment:
            environment = {**environment, "PIPELINE_TEST_PATH": environment["PATH"]}
            script = 'export PATH="$(cygpath -up "$PIPELINE_TEST_PATH"):$PATH"\n' + script
        result = subprocess.run(
            [self.bash, "--noprofile", "--norc", "-s"],
            input=script,
            cwd=directory,
            env={"PATH": os.defpath, "HOME": str(directory), "LANG": "C.UTF-8", **environment},
            capture_output=True,
            text=True,
            timeout=30,
        )
        self.assertNotIn("INJECTION_EXECUTED", result.stderr)
        return result

    def write_stub(self, path, script):
        """Bash shebangs need LF endings, including when tests run on Windows."""
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(script, encoding="utf-8", newline="\n")
        path.chmod(0o755)


class PipelineInputSafetyTests(PipelineStepTestCase):
    def prepare_release(self, bump="patch", custom="x.y.z", branch="main"):
        script, environment = self.load_step(
            "azclips-trigger-stable-release.yml",
            "Prepare Stable Release Branch",
            {
                "${{ parameters.bump_type }}": bump,
                "${{ parameters.custom_version }}": custom,
                "${{ parameters.target_branch }}": branch,
            },
        )
        self.assertNotIn("GH_TOKEN", environment)
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            project = root / "src/CLI/Core.Cli.csproj"
            project.parent.mkdir(parents=True)
            original = (
                "<Project>\n<PropertyGroup>\n<Version>1.2.3</Version>\n"
                "<AssemblyVersion>1.2.3.0</AssemblyVersion>\n"
                "<InformationalVersion>1.2.3-beta</InformationalVersion>\n"
                "<FileVersion>1.2.3.0</FileVersion>\n</PropertyGroup>\n</Project>\n"
            )
            project.write_text(original, encoding="utf-8")
            bin_directory = root / "bin"
            bin_directory.mkdir()
            git = bin_directory / "git"
            self.write_stub(
                git,
                '#!/bin/bash\nprintf "%s\\n" "$@" >> git-calls\n'
                'if [[ "$1" == "ls-remote" ]]; then exit 2; fi\n',
            )
            gh = bin_directory / "gh"
            self.write_stub(gh, "#!/bin/bash\nexit 0\n")
            environment["PATH"] = f"{bin_directory}{os.pathsep}{os.defpath}"
            result = self.run_step(script, environment, root)
            calls = root / "git-calls"
            return result, project.read_text(encoding="utf-8"), calls.exists(), original

    def test_normal_version_bumps(self):
        for bump, custom, expected in (
            ("patch", "x.y.z", "1.2.4"),
            ("minor", "x.y.z", "1.3.0"),
            ("major", "x.y.z", "2.0.0"),
            ("custom", " 2.3.4 ", "2.3.4"),
        ):
            with self.subTest(bump=bump):
                result, project, calls, _ = self.prepare_release(bump, custom)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertTrue(calls)
                self.assertIn(f"<Version>{expected}</Version>", project)
                self.assertIn(f"<AssemblyVersion>{expected}.0</AssemblyVersion>", project)
                self.assertIn(f"<InformationalVersion>{expected}-beta</InformationalVersion>", project)
                self.assertIn(f"<FileVersion>{expected}.0</FileVersion>", project)
                self.assertIn("variable=StableTargetBranch]main", result.stdout)

    def test_custom_version_remains_inert_for_every_bump_type(self):
        for bump in ("patch", "minor", "major", "custom"):
            for payload in self.payloads:
                with self.subTest(bump=bump, payload=payload):
                    result, project, _, original = self.prepare_release(bump, payload)
                    if bump == "custom":
                        self.assertNotEqual(result.returncode, 0)
                        self.assertEqual(project, original)
                    else:
                        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_invalid_target_branch_is_rejected_before_git(self):
        for payload in self.payloads:
            with self.subTest(payload=payload):
                result, project, calls, original = self.prepare_release(branch=payload)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn("ERROR: target_branch contains unsupported characters", result.stdout)
                self.assertFalse(calls)
                self.assertEqual(project, original)

    def test_rejected_release_inputs_cannot_emit_logging_commands(self):
        for payload in self.logging_payloads:
            with self.subTest(input="custom_version", payload=payload):
                result, project, _, original = self.prepare_release("custom", payload)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn("ERROR: custom_version must be stable SemVer", result.stdout)
                self.assertEqual(project, original)
                self.assert_logging_commands(result.stdout)
            with self.subTest(input="target_branch", payload=payload):
                result, project, calls, original = self.prepare_release(branch=payload)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn("ERROR: target_branch contains unsupported characters", result.stdout)
                self.assertFalse(calls)
                self.assertEqual(project, original)
                self.assert_logging_commands(result.stdout)

    def run_beta_tag(self, branch="refs/heads/main", project="public"):
        script, environment = self.load_step(
            "azclips-beta-build.yml",
            "Add sign-beta tag for release-project signing trigger",
            {
                "$(Build.SourceBranch)": branch,
                "$(System.TeamProject)": project,
            },
        )
        with tempfile.TemporaryDirectory() as directory:
            return self.run_step(script, environment, Path(directory))

    def test_beta_tag_requires_explicit_request_and_trusted_build(self):
        pipeline = (self.pipeline_root / "azclips-beta-build.yml").read_text(encoding="utf-8")
        self.assertNotIn("allowed_signing_source_branch", pipeline)
        request = re.search(r"- \$\{\{ if (.+) \}\}:\n  - stage: MarkBetaForSigning", pipeline)[1]
        for requested in (False, True):
            self.assertEqual(evaluate_condition(request, {}, parameters={"sign_beta": requested}), requested)

        stage = pipeline.split("  - stage: MarkBetaForSigning\n", 1)[1]
        condition = stage.split("    condition: >-\n", 1)[1].split("\n    jobs:", 1)[0]
        condition = condition.replace("${{ variables.public_project }}", "public")
        condition = condition.replace("${{ variables.github_target_repo }}", "Azure/azclips")
        build = {
            "dependencies.Finalize.result": "Succeeded",
            "Build.Reason": "Manual",
            "System.TeamProject": "public",
            "Build.Repository.Name": "Azure/azclips",
            "Build.SourceBranch": "refs/heads/main",
        }
        self.assertTrue(evaluate_condition(condition, build))
        for key, value in (
            ("dependencies.Finalize.result", "Skipped"),
            ("Build.Reason", "BatchedCI"),
            ("System.TeamProject", "release"),
            ("Build.Repository.Name", "other/azclips"),
            ("Build.SourceBranch", "refs/heads/release-test"),
        ):
            with self.subTest(key=key):
                self.assertFalse(evaluate_condition(condition, {**build, key: value}))
        for status in ("Failed", "Canceled"):
            self.assertFalse(evaluate_condition(condition, build, job_status=status))

    def test_beta_tag_input_is_inert(self):
        for payload in self.payloads:
            with self.subTest(payload=payload):
                result = self.run_beta_tag(branch=payload)
                self.assertNotEqual(result.returncode, 0)
                self.assert_logging_commands(result.stdout)

    def test_beta_tag_source_guards(self):
        for branch, project, succeeds in (
            ("refs/heads/main", "public", True),
            ("refs/heads/release-test", "public", False),
            ("refs/heads/Main", "public", False),
            ("refs/tags/main", "public", False),
            ("refs/heads/main", "release", False),
        ):
            with self.subTest(branch=branch, project=project):
                result = self.run_beta_tag(branch, project)
                self.assertEqual(result.returncode == 0, succeeds, result.stdout + result.stderr)
                self.assert_logging_commands(result.stdout, ["##vso[build.addbuildtag]sign-beta"] if succeeds else [])

    def test_beta_tag_errors_cannot_emit_logging_commands(self):
        for payload in self.logging_payloads:
            for name, overrides in (
                ("source branch", {"branch": payload}),
                ("project", {"project": payload}),
            ):
                with self.subTest(input=name, payload=payload):
                    result = self.run_beta_tag(**overrides)
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn("ERROR: sign_beta", result.stdout)
                    self.assert_logging_commands(result.stdout)

    def run_beta_preflight(self, **overrides):
        replacements = {
            "$(Build.Reason)": "ResourceTrigger",
            "$(resources.pipeline.betaBuild.runID)": "123",
            "$(resources.pipeline.betaBuild.sourceBranch)": "refs/heads/main",
            "$(Build.SourceBranch)": "refs/heads/main",
            "$(SourceProject)": "public",
            "$(SourcePipelineName)": "azclips-beta-build",
            "$(resources.pipeline.betaBuild.runName)": "azclips-beta-build-main-20261103.1",
            "$(resources.pipeline.betaBuild.sourceCommit)": "a" * 40,
            "$(SourceArtifactName)": "Final_Build_Distribution",
            **overrides,
        }
        script, environment = self.load_step(
            "azclips-beta-sign.yml", "Validate Beta Build Source", replacements
        )
        with tempfile.TemporaryDirectory() as directory:
            return self.run_step(script, environment, Path(directory))

    def test_upstream_metadata_remains_inert(self):
        for expression in (
            "$(resources.pipeline.betaBuild.runName)",
            "$(resources.pipeline.betaBuild.sourceCommit)",
            "$(SourcePipelineName)",
            "$(SourceArtifactName)",
        ):
            for payload in self.payloads:
                with self.subTest(expression=expression, payload=payload):
                    result = self.run_beta_preflight(**{expression: payload})
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                    self.assertIn(payload, result.stdout)

    def test_upstream_metadata_cannot_emit_logging_commands(self):
        for expression in (
            "$(resources.pipeline.betaBuild.runName)",
            "$(resources.pipeline.betaBuild.sourceCommit)",
            "$(SourceProject)",
            "$(SourcePipelineName)",
            "$(SourceArtifactName)",
        ):
            for payload in self.logging_payloads:
                with self.subTest(expression=expression, payload=payload):
                    result = self.run_beta_preflight(**{expression: payload})
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                    self.assert_logging_commands(result.stdout)
                    self.assertIn("##vso_[", result.stdout)

        for payload in self.logging_payloads:
            for overrides in (
                {"$(resources.pipeline.betaBuild.runID)": payload},
                {"$(resources.pipeline.betaBuild.sourceBranch)": payload},
                {
                    "$(resources.pipeline.betaBuild.sourceBranch)": "refs/heads/other",
                    "$(Build.SourceBranch)": payload,
                },
            ):
                with self.subTest(overrides=overrides):
                    result = self.run_beta_preflight(**overrides)
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn("ERROR:", result.stdout)
                    self.assert_logging_commands(result.stdout)

    def test_beta_preflight_source_guards(self):
        for build_id, branch, pipeline_branch, succeeds in (
            ("123", "refs/heads/main", "refs/heads/main", True),
            ("123", "refs/heads/test", "refs/heads/test", False),
            ("123", "refs/heads/main", "refs/heads/test", False),
            ("123", "refs/heads/other", "refs/heads/main", False),
            ("0", "refs/heads/main", "refs/heads/main", False),
            ("", "refs/heads/main", "refs/heads/main", False),
            ("not-a-number", "refs/heads/main", "refs/heads/main", False),
            (self.payloads[0], "refs/heads/main", "refs/heads/main", False),
        ):
            with self.subTest(build_id=build_id, branch=branch):
                result = self.run_beta_preflight(**{
                    "$(resources.pipeline.betaBuild.runID)": build_id,
                    "$(resources.pipeline.betaBuild.sourceBranch)": branch,
                    "$(Build.SourceBranch)": pipeline_branch,
                })
                self.assertEqual(result.returncode == 0, succeeds, result.stdout + result.stderr)

    def test_manual_beta_selection_uses_main_signer(self):
        for reason, signer, allowed in (
            ("Manual", "main", True), ("Manual", "feature", False),
            ("ResourceTrigger", "main", False), ("Schedule", "main", False),
        ):
            with self.subTest(reason=reason, signer=signer):
                result = self.run_beta_preflight(**{
                    "$(Build.Reason)": reason,
                    "$(Build.SourceBranch)": f"refs/heads/{signer}",
                    "$(resources.pipeline.betaBuild.sourceBranch)": "refs/heads/feature",
                })
                self.assertEqual(result.returncode == 0, allowed, result.stdout + result.stderr)

    def test_beta_commit_ancestry(self):
        with tempfile.TemporaryDirectory() as directory:
            def git(*args):
                return subprocess.check_output(["git", *args], cwd=directory, text=True).strip()

            git("init", "-q", "-b", "main")
            git("config", "user.name", "Test")
            git("config", "user.email", "test@example.org")
            git("commit", "--no-gpg-sign", "--allow-empty", "-qm", "main")
            main = git("rev-parse", "HEAD")
            git("update-ref", "refs/remotes/origin/main", main)
            git("commit", "--no-gpg-sign", "--allow-empty", "-qm", "other")
            other = git("rev-parse", "HEAD")
            for signer, source, branch, allowed in (
                (other, main, "main", False), (main, other, "main", False),
                (main, "main", "main", False), (main, main, "main", True),
                (main, other, "feature", True), (other, other, "feature", False),
            ):
                with self.subTest(signer=signer, source=source, branch=branch):
                    git("switch", "--detach", "-q", signer)
                    script, env = self.load_step(
                        "azclips-beta-sign.yml", "Verify Beta Commit Ancestry",
                        {"$(resources.pipeline.betaBuild.sourceCommit)": source,
                         "$(resources.pipeline.betaBuild.sourceBranch)": f"refs/heads/{branch}"},
                    )
                    result = self.run_step(script, env, Path(directory))
                    self.assertEqual(result.returncode == 0, allowed, result.stderr)

    def test_beta_sign_has_no_queue_parameters(self):
        pipeline = (self.pipeline_root / "azclips-beta-sign.yml").read_text(encoding="utf-8")
        self.assertIsNone(re.search(r"(?m)^parameters:", pipeline))
        self.assertIn("- name: SignedArtifactName\n  value: Final_Signed_Beta_Distribution\n", pipeline)
        self.assertEqual(pipeline.count("signed_artifact_name: ${{ variables.SignedArtifactName }}"), 4)

    def run_musl_validation(self, artifact_name, include_variable=True):
        replacements = {
            "${{ parameters.signed_artifact_name }}": artifact_name,
            "$(Rid)": "linux-musl-x64",
            "$(CliArchiveRelativePath)": "azcli-linux-musl-x64.tar.gz",
            "$(Build.SourcesDirectory)": "/sources",
            "${{ parameters.PackagingLinuxOutRoot }}": "/out-linux",
            "${{ parameters.PackagingCommonOutRoot }}": "/out-common",
            "$(ArtifactVersion)": "1.2.3",
            "$(BuildProfile)": "full",
        }
        script, environment = self.load_step(
            "templates/dist/jobs/validate-build-linux.yml",
            "Validate CLI Linux musl Tarball in Alpine",
            replacements,
        )
        if not include_variable:
            environment.pop("SIGNED_ARTIFACT_NAME")
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            bin_directory = root / "bin"
            bin_directory.mkdir()
            docker = bin_directory / "docker"
            self.write_stub(docker, '#!/bin/bash\nprintf "%s\\n" "$@" > docker-args\n')
            environment["PATH"] = f"{bin_directory}{os.pathsep}{os.defpath}"
            result = self.run_step(script, environment, root)
            arguments = (root / "docker-args").read_text(encoding="utf-8").splitlines()
            return result, arguments

    def test_signed_artifact_name_is_inert(self):
        archive_option = "CLI_TAR_PATH=/out/linux/azcli-linux-musl-x64.tar.gz"
        for payload in ("Final_Signed_Beta_Distribution", *self.payloads):
            with self.subTest(payload=payload):
                result, arguments = self.run_musl_validation(payload)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertIn(archive_option, arguments)
                self.assertNotIn(payload, "\n".join(arguments))

        for include_variable in (True, False):
            with self.subTest(empty=True, include_variable=include_variable):
                result, arguments = self.run_musl_validation("", include_variable)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertNotIn(archive_option, arguments)

    def run_existing_artifact_check(self, artifact_name, status, curl_exit=0, attempt=2):
        script, environment = self.load_step(
            "templates/dist/steps/publish-artifact.yml",
            "${{ parameters.display_name }} (Check Earlier Attempt)",
            {"${{ parameters.artifact_name }}": artifact_name, "$(System.AccessToken)": "token"},
        )
        environment.update(
            SYSTEM_COLLECTIONURI="https://dev.azure.com/org/",
            SYSTEM_TEAMPROJECTID="project",
            BUILD_BUILDID="42",
            STUB_STATUS=status,
            STUB_EXIT=str(curl_exit),
            SYSTEM_JOBATTEMPT=str(attempt),
        )
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            bin_directory = root / "bin"
            bin_directory.mkdir()
            curl = bin_directory / "curl"
            self.write_stub(
                curl,
                '#!/bin/bash\nprintf "%s\\n" "$@" > curl-args\nprintf "%s" "$STUB_STATUS"\nexit "$STUB_EXIT"\n',
            )
            environment["PATH"] = f"{bin_directory}{os.pathsep}{os.defpath}"
            result = self.run_step(script, environment, root)
            arguments_file = root / "curl-args"
            arguments = arguments_file.read_text(encoding="utf-8") if arguments_file.exists() else ""
            return result, arguments

    def test_retry_reuses_only_existing_artifacts(self):
        name = "Docker_Verification_CLI_AzureLinux3_Lean_Amd64"
        flag = "##vso[task.setvariable variable=PublishArtifactAlreadyExists]"
        reset = f"{flag}unknown"
        for status, commands in (("200", [reset, f"{flag}true"]), ("404", [reset, f"{flag}false"])):
            with self.subTest(status=status):
                result, arguments = self.run_existing_artifact_check(name, status)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertIn(
                    f"https://dev.azure.com/org/project/_apis/build/builds/42/artifacts?artifactName={name}&api-version=7.1",
                    arguments,
                )
                self.assertIn("Authorization: Bearer token", arguments)
                for option in ("--connect-timeout", "--max-time", "--retry-max-time"):
                    self.assertIn(option, arguments.splitlines())
                self.assert_logging_commands(result.stdout, commands)

        # HTTP errors, connection failures, and curl errors after a 200/404 status line (for
        # example a --max-time cutoff) are all unconfirmed results.
        for status, curl_exit in (("500", 0), ("000", 28), ("200", 28), ("404", 56)):
            with self.subTest(status=status, curl_exit=curl_exit):
                detail = f"exists (HTTP {status}, curl exit {curl_exit})"
                result, _ = self.run_existing_artifact_check(name, status, curl_exit)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn(f"##[error]Could not check whether artifact '{name}' {detail}", result.stdout)
                self.assert_logging_commands(result.stdout, [reset])

                # Attempt 1 cannot collide with an earlier attempt, so access problems only warn.
                result, _ = self.run_existing_artifact_check(name, status, curl_exit, attempt=1)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertIn(f"##[warning]Could not check whether artifact '{name}' {detail}", result.stdout)
                self.assert_logging_commands(result.stdout, [reset, f"{flag}false"])

    def test_retry_artifact_check_rejects_unsafe_names(self):
        for payload in (*self.payloads, *self.logging_payloads, "name with spaces", "a&b=c"):
            with self.subTest(payload=payload):
                result, arguments = self.run_existing_artifact_check(payload, "200")
                self.assertNotEqual(result.returncode, 0)
                self.assertEqual(arguments, "")
                self.assert_logging_commands(
                    result.stdout, ["##vso[task.setvariable variable=PublishArtifactAlreadyExists]unknown"]
                )

    def run_publish_template(self, calls, attempt, job_status="Succeeded", statuses=None):
        """Runs consecutive template calls the way the agent would: each expanded step's
        condition is evaluated against shared job variables and status, and enabled
        existence checks execute against the stubbed artifacts API."""
        template = (self.pipeline_root / "templates/dist/steps/publish-artifact.yml").read_text(encoding="utf-8")
        variables = {"System.JobAttempt": str(attempt)}
        published = []
        for parameters in calls:
            parameters = {
                "display_name": "Publish",
                "condition": "succeeded()",
                "retry_mode": "suffix",
                "target_path": "/staging",
                **parameters,
            }
            for step in expand_publish_template(template, parameters):
                if not evaluate_condition(step["condition"], variables, job_status):
                    continue
                if step["kind"] == "bash":
                    status = (statuses or {}).get(parameters["artifact_name"], "404")
                    result, _ = self.run_existing_artifact_check(parameters["artifact_name"], status, attempt=attempt)
                    for name, value in re.findall(r"##vso\[task\.setvariable variable=(\w+)\](\S*)", result.stdout):
                        variables[name] = value
                    if result.returncode != 0:
                        job_status = "Failed"
                else:
                    published.append(step["artifact"].replace("$(System.JobAttempt)", str(attempt)))
        return published

    def test_suffix_mode_publishes_each_attempt_under_its_own_name(self):
        call = {"artifact_name": "Diag", "condition": "always()"}
        self.assertEqual(self.run_publish_template([call], 1, "Failed"), ["Diag"])
        self.assertEqual(self.run_publish_template([call], 2, "Failed"), ["Diag_attempt2"])
        self.assertEqual(self.run_publish_template([call], 3), ["Diag_attempt3"])
        self.assertEqual(self.run_publish_template([{**call, "condition": "succeeded()"}], 2, "Failed"), [])

    def test_reuse_mode_publishes_only_missing_artifacts_across_calls(self):
        calls = [{"artifact_name": name, "retry_mode": "reuse"} for name in ("ImageA", "ImageB", "ImageC")]
        self.assertEqual(self.run_publish_template(calls, 1, statuses={"ImageA": "500"}), ["ImageA", "ImageB", "ImageC"])
        for existing, expected in (
            ((), ["ImageA", "ImageB", "ImageC"]),
            (("ImageA",), ["ImageB", "ImageC"]),
            (("ImageA", "ImageC"), ["ImageB"]),
            (("ImageB",), ["ImageA", "ImageC"]),
            (("ImageA", "ImageB", "ImageC"), []),
        ):
            with self.subTest(existing=existing):
                statuses = {name: "200" for name in existing}
                self.assertEqual(self.run_publish_template(calls, 2, statuses=statuses), expected)

        # A failed existence check fails the job instead of risking a collision or a skipped artifact.
        self.assertEqual(self.run_publish_template(calls, 2, statuses={"ImageA": "200", "ImageB": "500"}), [])

        # Publishing requires this call's own successful check. Under always(), a failed check on a
        # retry must neither publish (risking a collision) nor reuse an earlier call's result.
        always_calls = [{**call, "condition": "always()"} for call in calls[:2]]
        for statuses, expected in (
            ({"ImageA": "200", "ImageB": "500"}, []),
            ({"ImageB": "500"}, ["ImageA"]),
        ):
            with self.subTest(always=statuses):
                self.assertEqual(self.run_publish_template(always_calls, 2, statuses=statuses), expected)


class BetaBuildProvenanceTests(unittest.TestCase):
    def setUp(self):
        self.commit = "a" * 40
        self.build = {
            "id": 123, "definition": {"id": 1312, "name": "azclips-beta-build"},
            "repository": {"type": "GitHub", "url": "https://github.com:443/Azure/azclips"},
            "sourceVersion": self.commit, "sourceBranch": "refs/heads/main",
            "status": "completed", "result": "succeeded", "reason": "manual", "tags": [],
        }
        self.stage = {"type": "Stage", "identifier": "MarkBetaForSigning",
                      "state": "completed", "result": "succeeded"}
        self.artifact = {"name": "Final_Build_Distribution", "resource": {"type": "PipelineArtifact"}}
        responses = {"": self.build, "/timeline": {"records": [self.stage]}, "/artifacts": {"value": [self.artifact]}}

        def read(build_id, suffix=""):
            self.assertEqual(build_id, "123")
            return responses[suffix]

        mock = patch.object(verify_beta_build, "read_build", side_effect=read)
        self.read = mock.start()
        self.addCleanup(mock.stop)

    def test_untagged_scheduled_and_manual_selection(self):
        self.build["reason"] = "batchedCI"
        for reason in ("Schedule", "Manual"):
            verify_beta_build.verify("123", self.commit, reason, "refs/heads/main")
        self.assertEqual([call.args for call in self.read.call_args_list], [("123",), ("123", "/artifacts")] * 2)

    @patch.object(verify_beta_build, "read_json")
    def test_manual_pr_requires_exact_open_same_repo_head(self, lookup):
        branch = "refs/heads/team/feature"
        self.build["sourceBranch"] = branch
        head = {"repo": {"full_name": "Azure/azclips"}, "ref": "team/feature", "sha": self.commit}
        pull = {"number": 42, "state": "open", "base": {"ref": "main"}, "head": head}
        lookup.return_value = [pull]
        verify_beta_build.verify("123", self.commit, "Manual", branch)
        self.assertIn("head=Azure%3Ateam%2Ffeature", lookup.call_args.args[1])
        self.read.assert_called_with("123", "/artifacts")
        for pulls in (
            [], [dict(pull, state="closed")], [dict(pull, base={"ref": "other"})],
            [dict(pull, head=dict(head, repo={"full_name": "fork/azclips"}))],
            [dict(pull, head=dict(head, sha="b" * 40))], [dict(pull, head=dict(head, ref="other"))],
        ):
            with self.subTest(pulls=pulls), self.assertRaises(ValueError):
                lookup.return_value = pulls
                verify_beta_build.verify("123", self.commit, "Manual", branch)

    @patch.object(verify_beta_build, "read_json")
    def test_pr_build_needs_two_manual_runs_and_a_branch_ref(self, lookup):
        for reason, producer, branch in (
            ("ResourceTrigger", "manual", "refs/heads/feature"), ("Schedule", "manual", "refs/heads/feature"),
            ("Manual", "pullRequest", "refs/heads/feature"), ("Manual", "manual", "refs/pull/42/merge"),
            ("Manual", "manual", "refs/tags/v1"),
        ):
            self.build.update(sourceBranch=branch, reason=producer, tags=["sign-beta"])
            with self.subTest(reason=reason, producer=producer, branch=branch), self.assertRaises(ValueError):
                verify_beta_build.verify("123", self.commit, reason, branch)
        lookup.assert_not_called()

    def test_trigger_needs_tag_and_successful_stage(self):
        with self.assertRaises(ValueError):
            verify_beta_build.verify("123", self.commit, "ResourceTrigger", "refs/heads/main")
        self.build["tags"] = ["sign-beta"]
        verify_beta_build.verify("123", self.commit, "ResourceTrigger", "refs/heads/main")
        for change in ({"result": "skipped"}, {"identifier": "OtherStage"}, {"type": "Job"}):
            with self.subTest(change=change), patch.dict(self.stage, change), self.assertRaises(ValueError):
                verify_beta_build.verify("123", self.commit, "ResourceTrigger", "refs/heads/main")

    def test_reject_unverified_build_or_artifact(self):
        for change in (
            {"id": 456}, {"status": "inProgress"}, {"result": "partiallySucceeded"},
            {"sourceVersion": "b" * 40}, {"sourceBranch": "refs/heads/test"},
            {"definition": {"id": 999, "name": "azclips-beta-build"}},
            {"repository": {"type": "GitHub", "url": "https://github.com/other/azclips"}},
        ):
            with self.subTest(change=change), patch.dict(self.build, change), self.assertRaises(ValueError):
                verify_beta_build.verify("123", self.commit, "Manual", "refs/heads/main")
        self.artifact["name"] = "Other"
        with self.assertRaises(ValueError):
            verify_beta_build.verify("123", self.commit, "Manual", "refs/heads/main")

    def test_unknown_trigger_fails_before_lookup(self):
        with self.assertRaises(ValueError):
            verify_beta_build.verify("123", self.commit, "PullRequest", "refs/heads/main")
        self.read.assert_not_called()


class RecordingRefreshPipelineTests(PipelineStepTestCase):
    """Exercise live-health wiring offline; never run the real reporter or sign-in."""

    pipeline_name = "azclips-refresh-recordings.yml"
    safe_outputs = {
        "live-results.json": '{"schemaVersion":2,"reportType":"live-test-health","mode":"live"}\n',
        "summary.md": "# Synthetic live-test health\n",
    }

    def read_pipeline(self):
        return (self.pipeline_root / self.pipeline_name).read_text(encoding="utf-8")

    def expanded_pipeline(self, project="internal"):
        """Expand this pipeline's conditional blocks without contacting Azure DevOps."""
        conditional = re.compile(
            r"(?m)^(?P<indent> *)- \$\{\{ if (?P<condition>.+) \}\}:\n"
            r"(?P<body>(?:(?P=indent)  [^\n]*\n|\n)*)"
        )

        def include(match):
            enabled = evaluate_condition(
                match["condition"],
                {"System.TeamProject": project},
            )
            if not enabled:
                return ""
            return textwrap.indent(textwrap.dedent(match["body"]), match["indent"])

        return conditional.sub(include, self.read_pipeline())

    def validate_refresh_inputs(self, scenario_filter=" ", branch="refs/heads/main"):
        script, environment = self.load_step(
            self.pipeline_name,
            "Validate Refresh Inputs",
            {
                "${{ parameters.scenario_filter }}": scenario_filter,
                "$(Build.SourceBranch)": branch,
            },
        )
        with tempfile.TemporaryDirectory() as directory:
            return self.run_step(script, environment, Path(directory))

    def test_refresh_filter_is_trimmed_and_passed_on(self):
        for scenario_filter, expected in (
            (" ", ""),
            ("", ""),
            ("GroupCreate", "GroupCreate"),
            ("  Resources.GroupDelete_1 ", "Resources.GroupDelete_1"),
        ):
            with self.subTest(scenario_filter=scenario_filter):
                result = self.validate_refresh_inputs(scenario_filter)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assert_logging_commands(
                    result.stdout, [f"##vso[task.setvariable variable=ScenarioFilter]{expected}"])

    def test_refresh_filter_is_rejected_as_data(self):
        for payload in (*self.payloads, *self.logging_payloads, "a b", "Group*", "a|b", "$(ScenarioFilter)"):
            with self.subTest(payload=payload):
                result = self.validate_refresh_inputs(payload)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn("ERROR: scenario_filter may contain only", result.stdout)
                self.assert_logging_commands(result.stdout)

    def test_refresh_runs_only_from_main(self):
        for branch in ("refs/heads/other", "refs/pull/1/merge", "refs/heads/main2", *self.logging_payloads):
            with self.subTest(branch=branch):
                result = self.validate_refresh_inputs(branch=branch)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn("ERROR: Live tests run only from refs/heads/main", result.stdout)
                self.assert_logging_commands(result.stdout)

    def test_refresh_pipeline_runs_in_internal_on_a_weekly_schedule(self):
        pipeline = self.read_pipeline()
        self.assertIn("trigger: none\npr: none\n", pipeline)
        self.assertRegex(
            pipeline,
            r"- cron: '0 6 \* \* 1'\n(?:  [^\n]*\n)*?  branches:\n"
            r"    include:\n    - main\n(?:  #[^\n]*\n)*  always: true\n",
        )
        guard = "  - template: templates/dist/steps/validate-internal-project.yml\n"
        self.assertIn(guard, pipeline)
        self.assertNotIn("validate-release-project.yml", pipeline)
        self.assertLess(pipeline.index(guard), pipeline.index("displayName: Validate Refresh Inputs"))
        parameters = pipeline.split("\nparameters:\n", 1)[1].split("\nvariables:\n", 1)[0]
        self.assertEqual(re.findall(r"(?m)^- name: (.+)$", parameters), ["scenario_filter"])

    def test_internal_project_guard_accepts_only_internal_without_interpolating_inputs(self):
        template = (self.pipeline_root / "templates/dist/steps/validate-internal-project.yml").read_text(encoding="utf-8")
        match = re.search(r"(?m)^- bash: \|\n(?P<script>(?:    [^\n]*\n|\n)*)", template)
        self.assertIsNotNone(match)
        script = textwrap.dedent(match["script"])
        self.assertIn("set -euo pipefail", script)
        self.assertIn("  env:\n    ADO_TEAM_PROJECT: $(System.TeamProject)", template)
        self.assertNotIn("$(System.TeamProject)", script)
        self.assertNotIn("${{", script)
        with tempfile.TemporaryDirectory() as directory:
            for project in ("internal", "release", "public", "Internal", "internal-other", "",
                            "$(System.TeamProject)", *self.payloads, *self.logging_payloads):
                with self.subTest(project=project):
                    result = self.run_step(script, {"ADO_TEAM_PROJECT": project}, Path(directory))
                    self.assertEqual(result.returncode, 0 if project == "internal" else 1,
                                     result.stdout + result.stderr)
                    if project != "internal":
                        self.assertIn("must run in the 'internal' project", result.stdout)
                        if project:
                            self.assertNotIn(project, result.stdout + result.stderr)
                    self.assert_logging_commands(result.stdout)

    def test_live_configuration_does_not_require_a_library_variable_group(self):
        for project in ("internal", "release", "public", "internal-other", ""):
            with self.subTest(project=project):
                pipeline = self.expanded_pipeline(project=project)
                self.assertNotRegex(pipeline, r"(?m)^\s*- group:")
                self.assertIn("azureSubscription: $(LiveTestServiceConnectionName)", pipeline)
                self.assertIn("LIVE_TEST_KEY_VAULT: $(LiveTestServicePrincipalKeyVaultName)", pipeline)
                self.assertIn("LIVE_TEST_SECRET_KEY: $(LiveTestServicePrincipalSecretName)", pipeline)

    def test_legacy_github_recording_refresh_workflow_is_retired(self):
        root = self.pipeline_root.parent
        self.assertFalse((root / ".github/workflows/refresh-recordings.yml").exists())
        # Retiring scheduled automation does not remove owner maintenance tooling.
        self.assertTrue((root / "devops/scripts/live/refresh_recordings.py").is_file())

    def test_scheduled_reporting_uses_live_auth_without_github_or_repair(self):
        report = self.expanded_pipeline()
        for text in (
            "  - task: AzurePowerShell@5\n",
            "    displayName: Get Live Test Secret From Key Vault\n",
            "    displayName: Sign In To The Live Test Subscription\n",
            "azureSubscription: $(LiveTestServiceConnectionName)",
            "LIVE_TEST_KEY_VAULT: $(LiveTestServicePrincipalKeyVaultName)",
            "LIVE_TEST_SECRET_KEY: $(LiveTestServicePrincipalSecretName)",
        ):
            with self.subTest(step=text):
                self.assertIn(text, report)
        for project in ("public", "release"):
            self.assertNotRegex(self.expanded_pipeline(project=project), r"(?m)^\s*- group:")
        # Ignore comments describing the retired flow; executable YAML must not
        # carry repair switches, GitHub credentials, or Git/PR mutation commands.
        executable = "\n".join(line for line in report.splitlines() if not line.lstrip().startswith("#"))
        for text in (
            "open_pr", "get-github-pat-token", "GH_TOKEN", "GITHUB_TOKEN",
            "refresh_recordings.py", "--playback-only", "--record", "Build.Reason",
        ):
            with self.subTest(forbidden=text):
                self.assertNotIn(text, executable)
        self.assertNotRegex(executable, r"\b(?:git|gh)\s+(?:push|commit|checkout|switch|branch|pr)\b")
        self.assertEqual(re.findall(r"(?m)^    condition: (.+)$", report), ["always()"])

    def test_python_and_foundation_preflight_precede_build_and_credentials(self):
        pipeline = self.read_pipeline()
        self.assertRegex(
            pipeline,
            r"  - task: UsePythonVersion@0\n    displayName: Python 3\.12\n"
            r"    inputs:\n      versionSpec: '3\.12'\n      architecture: x64\n",
        )
        preflight = re.search(
            r"  - bash: \|\n(?P<script>(?:      [^\n]*\n|\n)*)"
            r"    displayName: Validate Live Reporting Foundation\n",
            pipeline,
        )
        self.assertIsNotNone(preflight)
        script = textwrap.dedent(preflight["script"])
        self.assertIn("set -euo pipefail", script)
        self.assertIn("sys.version_info >= (3, 12)", script)
        self.assertIn("devops/scripts/live/report_live_tests.py devops/scripts/live/live_test_process.py", script)
        self.assertIn('if [[ ! -f "$file" ]]', script)
        self.assertIn("exit 1", script)
        self.assertEqual(
            [line for line in script.splitlines() if line.startswith("python3 devops/")],
            ["python3 devops/scripts/live/report_live_tests.py"],
        )
        ordered = (
            "displayName: Validate Refresh Inputs", "task: UsePythonVersion@0",
            "displayName: Validate Live Reporting Foundation", "task: UseDotNet@2",
            "displayName: Build\n", "displayName: Get Live Test Secret From Key Vault",
            "displayName: Sign In To The Live Test Subscription", "displayName: Run Live Test Health Report",
        )
        positions = [pipeline.index(text) for text in ordered]
        self.assertEqual(positions, sorted(positions))

    def live_publish_parameters(self):
        match = re.search(
            r"(?m)^  - template: templates/dist/steps/publish-artifact.yml\n"
            r"    parameters:\n(?P<entries>(?:      [^\n]+\n)+)",
            self.read_pipeline(),
        )
        self.assertIsNotNone(match)
        return dict(line.strip().split(": ", 1) for line in match["entries"].splitlines())

    def live_artifacts(self, variables, job_status, attempt=1):
        template = (self.pipeline_root / "templates/dist/steps/publish-artifact.yml").read_text(encoding="utf-8")
        default = re.search(r"- name: retry_mode\n  type: string\n  default: (\w+)\n", template)
        self.assertIsNotNone(default)
        steps = expand_publish_template(template, {"retry_mode": default[1], **self.live_publish_parameters()})
        return [
            step["artifact"].replace("$(System.JobAttempt)", str(attempt))
            for step in steps
            if evaluate_condition(step["condition"], {**variables, "System.JobAttempt": str(attempt)}, job_status)
        ]

    def test_live_artifact_stages_only_safe_results_and_handles_failure_cancellation_and_retries(self):
        parameters = self.live_publish_parameters()
        self.assertEqual(parameters["display_name"], "Publish Live Test Results")
        self.assertEqual(parameters["artifact_name"], "LiveTestResults")
        self.assertEqual(parameters["target_path"], "$(Agent.TempDirectory)/azclips-live-report-publish")
        self.assertEqual(parameters["condition"], "and(not(canceled()), eq(variables['LiveResultsWritten'], 'true'))")
        self.assertIn("- name: LiveResultsWritten\n  value: 'false'\n", self.read_pipeline())
        for status in ("Succeeded", "SucceededWithIssues", "Failed", "Canceled"):
            for written in ("true", "false", ""):
                for attempt in (1, 2, 3):
                    with self.subTest(status=status, written=written, attempt=attempt):
                        name = "LiveTestResults" if attempt == 1 else f"LiveTestResults_attempt{attempt}"
                        expected = [name] if written == "true" and status != "Canceled" else []
                        self.assertEqual(self.live_artifacts({"LiveResultsWritten": written}, status, attempt), expected)

    def run_live_report(self, exit_code, new_outputs=("live-results.json", "summary.md"),
                        old_outputs=("live-results.json", "summary.md"), marker_time_outputs=(),
                        storage_key="synthetic-storage-key-for-offline-tests", scenario_filter=""):
        """Run only the YAML Bash, with python3 replaced by a no-network Bash fixture."""
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory).resolve()
            report_dir = root / "artifacts/live-report"
            publish_dir = root / "agent-temp/azclips-live-report-publish"
            temporary = root / "tmp"
            for path in (report_dir, publish_dir, temporary):
                path.mkdir(parents=True)
            for name in old_outputs:
                path = report_dir / name
                path.write_text(f"old {name}\n", encoding="utf-8")
                os.utime(path, (946684800, 946684800))  # 2000-01-01, never fresh.
            protected = {
                "artifacts/live-report.lock": "runner-owned lock\n",
                "artifacts/live-report/private.log": "unpublishable report-adjacent log\n",
                "artifacts/live-report/nested/output.trx": "unpublishable nested TRX\n",
                "artifacts/live-test-results/test-output.log": "unpublishable raw log\n",
            }
            for name, content in protected.items():
                path = root / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(content, encoding="utf-8")
            (publish_dir / "previous.json").write_text("stale staged result\n", encoding="utf-8")
            (publish_dir / "raw.log").write_text("stale staged log\n", encoding="utf-8")
            bin_directory = root / "bin"
            bin_directory.mkdir()
            self.write_stub(
                bin_directory / "python3",
                '#!/usr/bin/env bash\n'
                'set -euo pipefail\n'
                'printf "call\\n" >> runner-calls\n'
                'printf "%s\\n" "$@" >> runner-arguments\n'
                'if [[ -v AZCLIPS_TEST_STORAGE_ACCOUNT_KEY ]]; then\n'
                '  printf "set\\n" > storage-key-state\n'
                '  if [[ "$AZCLIPS_TEST_STORAGE_ACCOUNT_KEY" == "$STUB_EXPECTED_STORAGE_KEY" ]]; then\n'
                '    printf "matched\\n" >> storage-key-state\n'
                '  fi\n'
                'else\n'
                '  printf "unset\\n" > storage-key-state\n'
                'fi\n'
                '[[ -z "${DBUS_SESSION_BUS_ADDRESS+x}${XDG_RUNTIME_DIR+x}" ]] || exit 91\n'
                '[[ "$AZCLIPS_HOME" == "$STUB_EXPECTED_HOME" && "$AZCLIPS_TEST_RUN_ID" == 42 ]] || exit 92\n'
                'for name in $STUB_NEW_OUTPUTS; do\n'
                '  case "$name" in\n'
                '    live-results.json) printf "%s\\n" \'{"schemaVersion":2,"reportType":"live-test-health","mode":"live"}\' > "artifacts/live-report/$name" ;;\n'
                '    summary.md) printf "# Synthetic live-test health\\n" > "artifacts/live-report/$name" ;;\n'
                '  esac\n'
                # Guarantee strict freshness on coarse-resolution filesystems; no sleeps.
                '  touch -t 203701010000 "artifacts/live-report/$name"\n'
                'done\n'
                'for name in $STUB_MARKER_TIME_OUTPUTS; do\n'
                '  touch -r "$TMPDIR"/tmp.* "artifacts/live-report/$name"\n'
                'done\n'
                'exit "$STUB_EXIT"\n',
            )
            script, environment = self.load_step(
                self.pipeline_name,
                "Run Live Test Health Report",
                {
                    "$(Agent.TempDirectory)/azclips-home": (root / "agent-temp/azclips-home").as_posix(),
                    "$(ScenarioFilter)": scenario_filter,
                    "$(Agent.TempDirectory)/azclips-live-report-publish": publish_dir.as_posix(),
                    "$(Build.BuildId)": "42",
                    "$(LiveTestStorageAccountKey)": storage_key,
                },
            )
            environment.update(
                PATH=os.pathsep.join((str(bin_directory), os.defpath)),
                TMPDIR=temporary.as_posix(),
                STUB_EXIT=str(exit_code),
                STUB_NEW_OUTPUTS=" ".join(new_outputs),
                STUB_MARKER_TIME_OUTPUTS=" ".join(marker_time_outputs),
                STUB_EXPECTED_STORAGE_KEY=storage_key,
                STUB_EXPECTED_HOME=(root / "agent-temp/azclips-home").as_posix(),
                DBUS_SESSION_BUS_ADDRESS="synthetic-session-bus",
                XDG_RUNTIME_DIR="synthetic-runtime-directory",
            )
            result = self.run_step(script, environment, root)
            self.assertFalse(bool(storage_key) and storage_key in result.stdout + result.stderr,
                             "Storage key leaked to the console")

            def captured(name):
                path = root / name
                return path.read_text(encoding="utf-8").splitlines() if path.exists() else []

            return {
                "result": result,
                "arguments": captured("runner-arguments"),
                "calls": captured("runner-calls"),
                "storage_key": captured("storage-key-state"),
                "publish_dir": publish_dir.as_posix(),
                "published": {path.relative_to(publish_dir).as_posix(): path.read_text(encoding="utf-8")
                              for path in publish_dir.rglob("*") if path.is_file()},
                "source": {name: (report_dir / name).read_text(encoding="utf-8")
                           for name in self.safe_outputs if (report_dir / name).exists()},
                "protected": {name: (root / name).is_file() and (root / name).read_text(encoding="utf-8") == content
                              for name, content in protected.items()},
                "markers": list(temporary.iterdir()),
                "variables": {"LiveResultsWritten": "false", **dict(re.findall(
                    r"##vso\[task\.setvariable variable=(\w+)\](\S*)", result.stdout))},
            }

    def test_reporting_executes_once_stages_only_safe_outputs_and_preserves_failures(self):
        for scenario_filter in ("", "Resources.GroupCreate_1"):
            for exit_code in (0, 2, 3):
                with self.subTest(exit_code=exit_code, scenario_filter=scenario_filter):
                    fixture = self.run_live_report(exit_code, scenario_filter=scenario_filter)
                    result = fixture["result"]
                    self.assertEqual(result.returncode, exit_code, result.stdout + result.stderr)
                    self.assertEqual(fixture["calls"], ["call"])
                    self.assertEqual(fixture["arguments"], [
                        "devops/scripts/live/report_live_tests.py", "--execute", "--filter", scenario_filter,
                        "--timeout-seconds", "18000",
                    ])
                    self.assertEqual(fixture["published"], self.safe_outputs)
                    self.assertEqual(fixture["source"], self.safe_outputs)
                    self.assertTrue(all(fixture["protected"].values()), fixture["protected"])
                    self.assertEqual(fixture["markers"], [])
                    self.assert_logging_commands(result.stdout, [
                        "##vso[task.setvariable variable=LiveResultsWritten]true",
                        f"##vso[task.uploadsummary]{fixture['publish_dir']}/summary.md",
                        f"##vso[task.setvariable variable=LiveTestExitCode]{exit_code}",
                    ])
                    self.assertEqual(fixture["variables"]["LiveTestExitCode"], str(exit_code))
                    self.assertEqual(self.live_artifacts(fixture["variables"], "Failed"), ["LiveTestResults"])

    def assert_no_live_report_published(self, fixture, exit_code):
        result = fixture["result"]
        self.assertEqual(result.returncode, exit_code, result.stdout + result.stderr)
        self.assertEqual(fixture["calls"], ["call"])
        self.assertEqual(fixture["published"], {})
        self.assertTrue(all(fixture["protected"].values()), fixture["protected"])
        self.assertEqual(fixture["markers"], [])
        self.assert_logging_commands(result.stdout, [
            "##vso[task.logissue type=error]No fresh live-test report was produced; previous results will not be published.",
            f"##vso[task.setvariable variable=LiveTestExitCode]{exit_code}",
        ])
        self.assertEqual(fixture["variables"]["LiveTestExitCode"], str(exit_code))
        self.assertEqual(self.live_artifacts(fixture["variables"], "Failed"), [])

    def test_reporting_never_publishes_stale_or_partially_refreshed_outputs(self):
        for new_outputs in ((), ("live-results.json",), ("summary.md",)):
            for exit_code in (0, 1, 2, 3):
                with self.subTest(new_outputs=new_outputs, exit_code=exit_code):
                    fixture = self.run_live_report(exit_code, new_outputs=new_outputs)
                    self.assert_no_live_report_published(fixture, exit_code or 2)
                    for name in self.safe_outputs:
                        expected = self.safe_outputs[name] if name in new_outputs else f"old {name}\n"
                        self.assertEqual(fixture["source"][name], expected)

    def test_reporting_requires_both_outputs_even_after_a_zero_exit(self):
        for new_outputs in ((), ("live-results.json",), ("summary.md",)):
            for exit_code in (0, 2, 3):
                with self.subTest(new_outputs=new_outputs, exit_code=exit_code):
                    fixture = self.run_live_report(exit_code, new_outputs=new_outputs, old_outputs=())
                    self.assert_no_live_report_published(fixture, exit_code or 2)
                    self.assertEqual(set(fixture["source"]), set(new_outputs))

    def test_reporting_requires_each_output_strictly_newer_than_the_marker(self):
        for names in (("live-results.json",), ("summary.md",), tuple(self.safe_outputs)):
            with self.subTest(marker_time_outputs=names):
                fixture = self.run_live_report(0, marker_time_outputs=names)
                self.assert_no_live_report_published(fixture, 2)

    def test_reporting_rejects_an_unresolved_filter_before_invoking_the_runner(self):
        fixture = self.run_live_report(0, scenario_filter="$(ScenarioFilter)")
        result = fixture["result"]
        self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
        self.assertIn("The validated scenario filter was not set", result.stdout)
        self.assertEqual(fixture["calls"], [])
        self.assert_logging_commands(result.stdout)
        self.assertEqual(self.live_artifacts(fixture["variables"], "Failed"), [])

    def test_optional_storage_key_is_unset_with_a_warning_when_absent_or_unresolved(self):
        for storage_key in ("", "$(LiveTestStorageAccountKey)"):
            with self.subTest(kind="empty" if not storage_key else "unresolved"):
                fixture = self.run_live_report(3, storage_key=storage_key)
                result = fixture["result"]
                self.assertEqual(result.returncode, 3, result.stdout + result.stderr)
                self.assertEqual(fixture["storage_key"], ["unset"])
                self.assertEqual(fixture["published"], self.safe_outputs)
                self.assert_logging_commands(result.stdout, [
                    "##vso[task.logissue type=warning]Storage data-plane tests require an approved account-key secret; missing setup will remain visible as test failures.",
                    "##vso[task.setvariable variable=LiveResultsWritten]true",
                    f"##vso[task.uploadsummary]{fixture['publish_dir']}/summary.md",
                    "##vso[task.setvariable variable=LiveTestExitCode]3",
                ])

    def test_supplied_synthetic_storage_key_reaches_only_the_child_environment(self):
        fixture = self.run_live_report(0)
        result = fixture["result"]
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(fixture["storage_key"], ["set", "matched"])
        self.assertNotIn("type=warning", result.stdout + result.stderr)

    def sign_in_live(self, **overrides):
        values = {
            "$(LiveTestServicePrincipalId)": "11111111-1111-1111-1111-111111111111",
            "$(LiveTestServicePrincipalSecret)": "not-a-real-secret",
            "$(LiveTestTenantId)": "22222222-2222-2222-2222-222222222222",
            "$(LiveTestSubscriptionId)": "33333333-3333-3333-3333-333333333333",
            **overrides,
        }
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            values["$(Agent.TempDirectory)/azclips-home"] = str(root / "azclips-home")
            script, environment = self.load_step(
                self.pipeline_name, "Sign In To The Live Test Subscription", values)
            cli = root / "artifacts/Debug/Core.Cli/az"
            self.write_stub(cli, '#!/usr/bin/env bash\nprintf "%s\\n" "$@" > "$AZCLIPS_HOME.args"\n')
            result = self.run_step(script, environment, root)
            arguments_file = root / "azclips-home.args"
            arguments = arguments_file.read_text(encoding="utf-8").splitlines() if arguments_file.exists() else None
            return script, result, arguments

    def test_live_sign_in_passes_values_as_data(self):
        for payload in self.payloads:
            if "\n" in payload:
                continue
            with self.subTest(payload=payload):
                script, result, arguments = self.sign_in_live(**{"$(LiveTestServicePrincipalSecret)": payload})
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertEqual(arguments, [
                    "login", "--service-principal",
                    "--client-id", "11111111-1111-1111-1111-111111111111",
                    "--client-secret", payload,
                    "--tenant-id", "22222222-2222-2222-2222-222222222222",
                    "--subscription-id", "33333333-3333-3333-3333-333333333333",
                ])
                self.assertNotIn(payload, script)
                self.assertNotIn(payload, result.stdout + result.stderr)

    def test_live_sign_in_rejects_a_secret_azclips_would_misparse(self):
        _, result, arguments = self.sign_in_live(**{"$(LiveTestServicePrincipalSecret)": "-starts-with-dash"})
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("starts with '-'", result.stdout)
        self.assertNotIn("-starts-with-dash", result.stdout + result.stderr)
        self.assertIsNone(arguments)

    def test_live_sign_in_requires_configured_pipeline_variables(self):
        for macro in ("$(LiveTestServicePrincipalId)", "$(LiveTestServicePrincipalSecret)",
                      "$(LiveTestTenantId)", "$(LiveTestSubscriptionId)"):
            for value in (macro, ""):
                with self.subTest(macro=macro, value=value):
                    _, result, arguments = self.sign_in_live(**{macro: value})
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn("Configure the live test variables on this pipeline", result.stdout)
                    self.assertIsNone(arguments)

    def test_live_sign_in_is_removed_after_every_run(self):
        pipeline = self.read_pipeline()
        # Every step that touches the azclips profile uses the job's temp directory.
        self.assertEqual(pipeline.count("AZCLIPS_HOME: $(Agent.TempDirectory)/azclips-home"), 3)
        cleanup = pipeline[pipeline.index("displayName: Remove The Live Test Sign-In"):]
        self.assertIn("condition: always()", cleanup)
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory).resolve()
            home = root / "agent-temp/azclips-home"
            script, environment = self.load_step(
                self.pipeline_name, "Remove The Live Test Sign-In",
                {"$(Agent.TempDirectory)/azclips-home": home.as_posix()},
            )
            files = (
                home / "profile", root / "artifacts/live-test-results/test-output.log",
                root / "artifacts/live-report/live-results.json", root / "artifacts/live-report.lock",
                root / "agent-temp/azclips-live-report-publish/summary.md",
            )
            for path in files:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text("synthetic fixture\n", encoding="utf-8")
            result = self.run_step(script, environment, root)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertFalse(home.exists())
            self.assertFalse((root / "artifacts/live-test-results").exists())
            for path in files[2:]:
                self.assertTrue(path.is_file())
        # The secret reaches a script only through an environment mapping.
        self.assertEqual(pipeline.count("$(LiveTestServicePrincipalSecret)"), 1)
        self.assertIn("issecret=true;isreadonly=true", pipeline)


class PipelineArtifactRetryTests(unittest.TestCase):
    # Pipeline artifact names are immutable within a build, so "Rerun failed jobs" fails with
    # "Artifact ... already exists" when a failed attempt had already published the same name.
    # That happens when a publish also runs after failures, or when a later step in the same job
    # fails after the publish. (Container artifacts merge instead, so PublishBuildArtifacts and
    # PublishSecurityAnalysisLogs are not checked.)
    publish_step = re.compile(
        r"(?m)^(?P<indent> *)- (?:task: PublishPipelineArtifact@\d+|publish: [^\n]*)\n"
        r"(?P<body>(?:(?P=indent)  [^\n]*\n|[ \t]*\n)*)"
    )
    risky_condition = re.compile(r"\b(?:always|succeededOrFailed|failed|canceled)\(\)|\$\{\{")

    def find_unsafe_publishes(self, text):
        text = text if text.endswith("\n") else text + "\n"
        offenders = []
        for match in self.publish_step.finditer(text):
            step = match.group(0).splitlines()[0].strip()
            condition = re.search(r"(?m)^ *condition: (.+)$", match.group("body"))
            if condition and self.risky_condition.search(condition.group(1)):
                offenders.append(f"{step} (runs after failures: {condition.group(1)})")
            following = [
                line for line in text[match.end():].splitlines() if line.strip() and not line.strip().startswith("#")
            ]
            if following and len(following[0]) - len(following[0].lstrip()) >= len(match.group("indent")):
                offenders.append(f"{step} (not the last step of its job)")
        return offenders

    def test_unsafe_publishes_use_retry_safe_template(self):
        pipeline_root = Path(__file__).resolve().parents[3] / ".azure-pipelines"
        template = pipeline_root / "templates/dist/steps/publish-artifact.yml"
        offenders = [
            f"{path.relative_to(pipeline_root)}: {offender}"
            for path in sorted(pipeline_root.rglob("*.yml"))
            if path != template
            for offender in self.find_unsafe_publishes(path.read_text(encoding="utf-8"))
        ]
        self.assertEqual(
            offenders,
            [],
            "Pipeline artifacts published after failures, or before later steps in the same job, must use "
            "templates/dist/steps/publish-artifact.yml so job reruns do not collide.",
        )

    def test_unsafe_publish_detection(self):
        def publish(name, condition=None, indent="  "):
            lines = [f"{indent}- task: PublishPipelineArtifact@1", f"{indent}  inputs:", f"{indent}    artifact: {name}"]
            if condition:
                lines.insert(1, f"{indent}  condition: {condition}")
            return "\n".join(lines) + "\n"

        job = "jobs:\n- job: A\n  steps:\n"
        self.assertEqual(self.find_unsafe_publishes(job + "  - bash: build\n" + publish("Out")), [])
        self.assertEqual(self.find_unsafe_publishes(job + publish("Out") + "- job: B\n"), [])
        for condition in ("always()", "succeededOrFailed()", "failed()", "not(canceled())", "${{ parameters.when }}"):
            with self.subTest(condition=condition):
                self.assertEqual(len(self.find_unsafe_publishes(job + publish("Out", condition))), 1)
        # The original Docker verification layout: several publishes, then more steps.
        self.assertEqual(len(self.find_unsafe_publishes(job + publish("A") + publish("B"))), 1)
        self.assertEqual(len(self.find_unsafe_publishes(job + "  - publish: out\n    artifact: A\n  - bash: test\n")), 1)


class ShellPipelineSafetyTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.bash = shutil.which("bash")
        if not cls.bash:
            raise RuntimeError("Bash is required to test shell pipeline safety.")
        cls.repo_root = Path(__file__).resolve().parents[3]

    def run_bash(self, script, **environment):
        return subprocess.run(
            [self.bash, "--noprofile", "--norc", "-c", "set -euo pipefail\n" + script],
            env={"PATH": os.defpath, **environment},
            capture_output=True,
            text=True,
            timeout=30,
        )

    def test_extensions_help_preserves_output_and_producer_status(self):
        validator = (
            self.repo_root / "devops/scripts/packaging/common/validate_cli_download.sh"
        ).read_text(encoding="utf-8").splitlines()
        start = next(
            index for index, line in enumerate(validator)
            if "bash -s -- --help" in line and "azcli-extensions-download.sh" in line
        )
        fragment = "\n".join(validator[start:start + 3])
        with tempfile.TemporaryDirectory() as directory:
            install = Path(directory) / "install"
            install.mkdir()
            (install / "azcli-extensions-download.sh").write_text(
                'if [[ "$HELP_CASE" != missing ]]; then printf "Usage: fixture\\n"; fi\n'
                'printf "%1048576s\\n" ""\n'
                'if [[ "$HELP_CASE" == failure ]]; then exit 37; fi\n',
                encoding="utf-8",
            )
            for scenario, expected in (("valid", 0), ("missing", 1), ("failure", 37)):
                with self.subTest(scenario=scenario):
                    result = self.run_bash(fragment, repo_root=directory, HELP_CASE=scenario)
                    self.assertEqual(result.returncode, expected, result.stderr)

    def test_signing_checks_handle_large_output_and_missing_fields(self):
        for filename in ("sign-macos.yml", "validate-sign-macos.yml"):
            source = (
                self.repo_root / ".azure-pipelines/templates/dist/jobs" / filename
            ).read_text(encoding="utf-8")
            checks = re.findall(
                r"if ! ((?:printf|grep)[^\n]*(?:signature_details|entitlements)[^\n]*); then",
                source,
            )
            self.assertTrue(checks, filename)
            for check in checks:
                for present in (True, False):
                    with self.subTest(filename=filename, check=check, present=present):
                        header = (
                            "TeamIdentifier=UBF8T346G9\nflags=runtime\nTimestamp=now\n"
                            "com.apple.security.cs.allow-jit"
                        ) if present else "unrelated output"
                        result = self.run_bash(
                            'printf -v signature_details "%s\\n%1048576s\\n" "$HEADER" ""\n'
                            'entitlements="$signature_details"\n'
                            'entitlement=com.apple.security.cs.allow-jit\n' + check,
                            HEADER=header,
                        )
                        self.assertEqual(result.returncode, 0 if present else 1, result.stderr)

    def test_first_assembly_selection_drains_large_input(self):
        source = (
            self.repo_root / "devops/scripts/packaging/common/build_common.sh"
        ).read_text(encoding="utf-8").splitlines()
        assignment = next(line for line in source if "ext_assembly_name=$(" in line)
        with tempfile.TemporaryDirectory() as directory:
            project = Path(directory) / "extension.csproj"
            for content, expected in (
                ("<AssemblyName>First</AssemblyName>\n" * 32768, "First"),
                ("<Project />\n", ""),
            ):
                with self.subTest(expected=expected):
                    project.write_text(content, encoding="utf-8")
                    result = self.run_bash(
                        assignment + '\nprintf "%s" "$ext_assembly_name"', ext=str(project)
                    )
                    self.assertEqual(result.returncode, 0, result.stderr)
                    self.assertEqual(result.stdout, expected)


if __name__ == "__main__":
    unittest.main()

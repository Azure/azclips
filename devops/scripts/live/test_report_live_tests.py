#!/usr/bin/env python3
"""Offline live-report contract tests: subprocesses are always mocked."""

import contextlib
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest import mock
import xml.etree.ElementTree as ET

sys.path.insert(0, str(Path(__file__).resolve().parent))
import report_live_tests as runner  # noqa: E402


NS = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"
CANARY = 'SYNTHETIC_SECRET https://example.invalid/?token=SYNTHETIC_VALUE'
COMMIT = "a" * 40


def trx(rows=None, *, summary="Completed", execution_result=None, counters=None):
    """Rows: (full class identity, method identifier, outcome); never live data."""
    if rows is None:
        rows = [("Scenario.Tests.AlphaTests", "Runs", "Passed")]
    root = ET.Element("TestRun", xmlns=NS)
    definitions = ET.SubElement(root, "TestDefinitions")
    results = ET.SubElement(root, "Results")
    for index, (class_name, method, outcome) in enumerate(rows):
        # Intentionally poison ALL display fields, not just theory arguments.
        unit = ET.SubElement(definitions, "UnitTest", id=f"test-{index}", name=CANARY)
        ET.SubElement(unit, "TestMethod", className=class_name, name=method, codeBase=CANARY)
        result = ET.SubElement(results, "UnitTestResult", testId=f"test-{index}",
                               executionId=f"execution-{index}", outcome=outcome,
                               testName=f"{class_name}.{method}(argument: {CANARY})")
        output = ET.SubElement(result, "Output")
        ET.SubElement(output, "StdOut").text = CANARY
        error = ET.SubElement(output, "ErrorInfo")
        ET.SubElement(error, "Message").text = CANARY
        ET.SubElement(error, "StackTrace").text = CANARY
    result_summary = ET.SubElement(root, "ResultSummary", outcome=summary)
    if execution_result is not None:
        result_summary.set("executionResult", execution_result)
    values = {"total": str(len(rows)),
              "executed": str(sum(row[2] != "NotExecuted" for row in rows))}
    values.update({name: str(sum(row[2] == outcome for row in rows))
                   for outcome, name in runner.OUTCOMES.items()})
    values.update(counters or {})
    ET.SubElement(result_summary, "Counters", values)
    return ET.tostring(root, encoding="utf-8", xml_declaration=True)


class LiveReportTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name).resolve()
        self.source("Resources/AlphaTests.cs", "AlphaTests")
        self.source("Storage/BetaTests.cs", "BetaTests")
        self.recording = self.root / runner.SCENARIOS / "Resources/Records/AlphaTests/Runs.json"
        self.recording.parent.mkdir(parents=True)
        self.recording.write_text(CANARY, encoding="utf-8")
        self.environment = mock.patch.dict(os.environ, {
            "BUILD_SOURCEVERSION": COMMIT, "BUILD_BUILDID": "42",
            "AZURE_TEST_MODE": "Record", "AZCLIPS_TEST_RUN_ID": "ignored",
        }, clear=True)
        self.environment.start()
        self.addCleanup(self.environment.stop)
        self.child = mock.patch.object(runner, "run_process_tree")
        self.process = self.child.start()
        self.addCleanup(self.child.stop)

    def source(self, relative, name, namespace="Scenario.Tests"):
        path = self.root / runner.SCENARIOS / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(f'namespace {namespace};\npublic class {name} {{ }}\n', encoding="utf-8")
        return path

    def execute(self, payload=None, *, code=0, arguments=None, side_effect=None):
        if payload is None:
            payload = trx()

        def fake_child(command, **kwargs):
            kwargs["stdout"].write(CANARY.encode())
            (self.root / runner.RAW_DIR / "live.trx").write_bytes(payload)
            if side_effect:
                side_effect()
            return subprocess.CompletedProcess(command, code)

        self.process.side_effect = fake_child
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            exit_code = runner.main(["--execute", *(arguments or [])], repo_root=self.root)
        safe_dir = self.root / runner.REPORT_DIR
        result_text = (safe_dir / "live-results.json").read_text(encoding="utf-8")
        summary = (safe_dir / "summary.md").read_text(encoding="utf-8")
        for safe in (result_text, summary, output.getvalue()):
            self.assertNotIn("SYNTHETIC_SECRET", safe)
            self.assertNotIn("SYNTHETIC_VALUE", safe)
            self.assertNotIn("https://", safe)
        result = json.loads(result_text)
        self.assertEqual(exit_code, result["exitCode"])
        self.assertEqual(set(path.name for path in safe_dir.iterdir()), {"live-results.json", "summary.md"})
        return exit_code, result

    def test_pass_contract_and_single_no_build_live_invocation(self):
        before = runner.recording_hashes(self.root)
        code, result = self.execute(arguments=["--timeout-seconds", "71", "--filter", "AlphaTests.Runs"])
        self.assertEqual(code, 0)
        self.assertEqual(set(result), {
            "schemaVersion", "reportType", "mode", "status", "startedAt", "finishedAt", "commit",
            "runId", "filter", "exitCode", "execution", "counts", "tests", "classes",
        })
        self.assertEqual((result["schemaVersion"], result["reportType"], result["mode"]), (2, "live-test-health", "live"))
        self.assertEqual(result["status"], "passed")
        self.assertEqual(result["commit"], COMMIT)
        self.assertEqual(result["runId"], 42)
        self.assertEqual(result["filter"], "AlphaTests.Runs")
        self.assertTrue(result["startedAt"].endswith("Z"))
        self.assertTrue(result["finishedAt"].endswith("Z"))
        self.assertEqual(result["execution"], {"status": "completed", "reason": None})
        self.assertEqual(result["counts"], {"passed": 1, "failed": 0, "skipped": 0})
        self.assertEqual(result["tests"], {"total": 1, "passed": 1, "failed": 0, "skipped": 0})
        self.assertEqual(result["classes"], [{
            "name": "AlphaTests", "fullName": "Scenario.Tests.AlphaTests", "module": "Resources",
            "status": "passed", "tests": 1, "passedTests": 1, "skippedTests": 0, "failedTests": [],
        }])
        self.process.assert_called_once()
        command = self.process.call_args.args[0]
        self.assertEqual(command[:4], ["dotnet", "test", str(runner.SCENARIOS / "Scenario.Tests.csproj"), "--no-build"])
        self.assertEqual(command[command.index("--filter") + 1], "Category=Live&FullyQualifiedName~AlphaTests.Runs")
        kwargs = self.process.call_args.kwargs
        self.assertEqual(kwargs["env"]["AZURE_TEST_MODE"], "Live")
        self.assertEqual(os.environ["AZURE_TEST_MODE"], "Record")
        self.assertFalse(any(value == "Record" for value in kwargs["env"].values()))
        self.assertEqual(kwargs["timeout"], 71)
        self.assertEqual(kwargs["cwd"], self.root)
        self.assertEqual(runner.recording_hashes(self.root), before)
        self.assertEqual((self.root / runner.RAW_DIR / "test-output.log").read_text(), CANARY)

    def test_default_is_read_only_plan_no_subprocess_inventory_or_environment(self):
        with (mock.patch.object(runner, "prepare_outputs") as prepare,
              mock.patch.object(runner, "source_modules") as sources,
              mock.patch.object(runner, "recording_hashes") as hashes,
              mock.patch.object(runner.os, "environ", {}) as _environment,
              mock.patch.object(runner, "commit_sha") as commit,
              contextlib.redirect_stdout(io.StringIO()) as output):
            self.assertEqual(runner.main([], repo_root=self.root), 0)
        self.process.assert_not_called()
        for operation in (prepare, sources, hashes, commit):
            operation.assert_not_called()
        self.assertIn("PLAN ONLY", output.getvalue())
        self.assertFalse((self.root / "artifacts").exists())

    def test_failure_first_class_counts_and_theory_display_names_ignored(self):
        rows = [("Scenario.Tests.AlphaTests", "Runs", "Passed"),
                ("Scenario.Tests.BetaTests", "Theory", "Failed"),
                ("Scenario.Tests.BetaTests", "Theory", "Passed"),
                ("Scenario.Tests.BetaTests", "Theory", "Failed")]
        code, report = self.execute(trx(rows, summary="Failed"), code=1)
        self.assertEqual(code, 3)
        self.assertEqual(report["status"], "failed")
        self.assertEqual(report["counts"], {"passed": 1, "failed": 1, "skipped": 0})
        self.assertEqual(report["tests"], {"total": 4, "passed": 2, "failed": 2, "skipped": 0})
        self.assertEqual(report["classes"][0]["failedTests"], ["Theory"])
        self.assertEqual(report["classes"][0]["module"], "Storage")

    def test_all_skipped_never_green(self):
        code, report = self.execute(trx([("Scenario.Tests.AlphaTests", "Runs", "NotExecuted")]))
        self.assertEqual((code, report["status"]), (2, "skipped"))
        self.assertEqual(report["execution"], {"status": "completed", "reason": None})
        self.assertEqual(report["counts"]["skipped"], 1)
        self.assertEqual(report["tests"]["skipped"], 1)
        self.assertEqual(report["classes"][0]["status"], "skipped")

    def test_mixed_pass_skip_class_is_failed(self):
        code, report = self.execute(trx([
            ("Scenario.Tests.AlphaTests", "Runs", "Passed"),
            ("Scenario.Tests.AlphaTests", "Other", "NotExecuted")]))
        self.assertEqual((code, report["status"]), (3, "failed"))
        self.assertEqual(report["classes"][0]["status"], "failed")
        self.assertEqual(report["classes"][0]["skippedTests"], 1)

    def test_separate_pass_and_skipped_classes_still_fail_run(self):
        code, report = self.execute(trx([
            ("Scenario.Tests.AlphaTests", "Runs", "Passed"),
            ("Scenario.Tests.BetaTests", "Other", "NotExecuted")]))
        self.assertEqual((code, report["status"]), (3, "failed"))
        self.assertEqual(report["counts"], {"passed": 1, "failed": 0, "skipped": 1})

    def test_non_success_outcomes_fail_or_error(self):
        for outcome in set(runner.OUTCOMES) - {"Passed", "NotExecuted"}:
            with self.subTest(outcome=outcome):
                code, report = self.execute(trx([("Scenario.Tests.AlphaTests", "Runs", outcome)]), code=1)
                self.assertIn(code, (2, 3))
                self.assertNotEqual(report["status"], "passed")
                self.assertEqual(report["tests"]["failed"], 1)
                self.assertEqual(report["classes"][0]["failedTests"], ["Runs"])

    def test_no_tests_is_error(self):
        code, report = self.execute(trx([]))
        self.assertEqual(code, 2)
        self.assertEqual(report["execution"], {"status": "error", "reason": "no-tests"})

    def test_incomplete_counters_and_aborted_summary_retain_safe_evidence(self):
        payloads = [trx(counters={"total": "2"}), trx(counters={"executed": "2"}),
                    trx(counters={"passed": "0"}), trx(counters={"aborted": "1"}),
                    trx(summary="Aborted"), trx(execution_result="Aborted"),
                    trx(counters={"total": "SYNTHETIC_SECRET"})]
        for payload in payloads:
            with self.subTest(payload_index=payloads.index(payload)):
                code, report = self.execute(payload)
                self.assertEqual((code, report["status"]), (2, "error"))
                self.assertEqual(report["execution"]["reason"], "incomplete-trx")
                self.assertEqual(report["classes"][0]["name"], "AlphaTests")

    def test_summary_host_error_is_error(self):
        document = ET.fromstring(trx())
        summary = document.find(f"{{{NS}}}ResultSummary")
        output = ET.SubElement(summary, f"{{{NS}}}Output")
        ET.SubElement(output, f"{{{NS}}}ErrorInfo").text = CANARY
        code, report = self.execute(ET.tostring(document))
        self.assertEqual(code, 2)
        self.assertEqual(report["execution"]["reason"], "incomplete-trx")

    def test_xunit_failed_test_notification_is_not_a_host_error(self):
        document = ET.fromstring(trx([("Scenario.Tests.AlphaTests", "Runs", "Failed")], summary="Failed"))
        summary = document.find(f"{{{NS}}}ResultSummary")
        infos = ET.SubElement(summary, f"{{{NS}}}RunInfos")
        info = ET.SubElement(infos, f"{{{NS}}}RunInfo", outcome="Error")
        ET.SubElement(info, f"{{{NS}}}Text").text = (
            "[xUnit.net 00:00:00.72]     Scenario.Tests.AlphaTests.Runs [FAIL]"
        )
        code, report = self.execute(ET.tostring(document), code=1)
        self.assertEqual((code, report["status"]), (3, "failed"))
        self.assertEqual(report["execution"], {"status": "completed", "reason": None})
        self.assertEqual(report["tests"], {"total": 1, "passed": 0, "failed": 1, "skipped": 0})
        self.assertEqual(report["classes"][0]["failedTests"], ["Runs"])

    def test_unmatched_or_extra_runinfo_diagnostics_still_fail_closed(self):
        for notification in (
            CANARY,
            "[xUnit.net 00:00:00.72]     Scenario.Tests.AlphaTests.Other [FAIL]",
            "[xUnit.net 00:00:00.72]     Scenario.Tests.Other.AlphaTests.Runs [FAIL]",
            "[xUnit.net 00:00:00.72]     Scenario.Tests.AlphaTests.Runs(value) [FAIL]",
            "[xUnit.net 00:00:00.72]     Scenario.Tests.AlphaTests.Runs [FAIL]\n" + CANARY,
        ):
            with self.subTest(notification_index=notification == CANARY):
                document = ET.fromstring(trx([("Scenario.Tests.AlphaTests", "Runs", "Failed")], summary="Failed"))
                summary = document.find(f"{{{NS}}}ResultSummary")
                infos = ET.SubElement(summary, f"{{{NS}}}RunInfos")
                info = ET.SubElement(infos, f"{{{NS}}}RunInfo", outcome="Error")
                ET.SubElement(info, f"{{{NS}}}Text").text = notification
                code, report = self.execute(ET.tostring(document), code=1)
                self.assertEqual((code, report["status"]), (2, "error"))
                self.assertEqual(report["execution"]["reason"], "incomplete-trx")

    def test_xunit_notification_cannot_claim_a_passing_test_failed(self):
        document = ET.fromstring(trx())
        summary = document.find(f"{{{NS}}}ResultSummary")
        infos = ET.SubElement(summary, f"{{{NS}}}RunInfos")
        info = ET.SubElement(infos, f"{{{NS}}}RunInfo", outcome="Error")
        ET.SubElement(info, f"{{{NS}}}Text").text = (
            "[xUnit.net 00:00:00.72]     Scenario.Tests.AlphaTests.Runs [FAIL]"
        )
        code, report = self.execute(ET.tostring(document))
        self.assertEqual(code, 2)
        self.assertEqual(report["execution"]["reason"], "incomplete-trx")

    def test_reported_mixed_counts_with_xunit_notifications_are_completed_failures(self):
        # Match the reported aggregate counts, without importing live diagnostics.
        rows = [("Scenario.Tests.AlphaTests", f"Pass{index}", "Passed") for index in range(8)]
        rows += [("Scenario.Tests.BetaTests", f"Fail{index}", "Failed") for index in range(15)]
        document = ET.fromstring(trx(rows, summary="Failed"))
        summary = document.find(f"{{{NS}}}ResultSummary")
        infos = ET.SubElement(summary, f"{{{NS}}}RunInfos")
        for index in range(15):
            info = ET.SubElement(infos, f"{{{NS}}}RunInfo", outcome="Error")
            ET.SubElement(info, f"{{{NS}}}Text").text = (
                f"[xUnit.net 00:01:02.34]     Scenario.Tests.BetaTests.Fail{index} [FAIL]"
            )
        code, report = self.execute(ET.tostring(document), code=1)
        self.assertEqual((code, report["status"]), (3, "failed"))
        self.assertEqual(report["execution"], {"status": "completed", "reason": None})
        self.assertEqual(report["tests"], {"total": 23, "passed": 8, "failed": 15, "skipped": 0})

    def test_recognized_notification_does_not_hide_other_host_evidence(self):
        for evidence in ("sibling-error", "nested-error", "leading-text", "trailing-text",
                         "summary-error", "aborted-summary", "bad-counter"):
            with self.subTest(evidence=evidence):
                document = ET.fromstring(trx([("Scenario.Tests.AlphaTests", "Runs", "Failed")], summary="Failed"))
                summary = document.find(f"{{{NS}}}ResultSummary")
                infos = ET.SubElement(summary, f"{{{NS}}}RunInfos")
                info = ET.SubElement(infos, f"{{{NS}}}RunInfo", outcome="Error")
                text = ET.SubElement(info, f"{{{NS}}}Text")
                text.text = "[xUnit.net 00:00:00.72]     Scenario.Tests.AlphaTests.Runs [FAIL]"
                if evidence == "sibling-error":
                    extra = ET.SubElement(infos, f"{{{NS}}}RunInfo", outcome="Error")
                    ET.SubElement(extra, f"{{{NS}}}Text").text = CANARY
                elif evidence == "nested-error":
                    ET.SubElement(info, f"{{{NS}}}ErrorInfo").text = CANARY
                elif evidence == "leading-text":
                    info.text = CANARY
                elif evidence == "trailing-text":
                    text.tail = CANARY
                elif evidence == "summary-error":
                    output = ET.SubElement(summary, f"{{{NS}}}Output")
                    ET.SubElement(output, f"{{{NS}}}ErrorInfo").text = CANARY
                elif evidence == "aborted-summary":
                    summary.set("outcome", "Aborted")
                else:
                    summary.find(f"{{{NS}}}Counters").set("total", "2")
                code, report = self.execute(ET.tostring(document), code=1)
                self.assertEqual((code, report["status"]), (2, "error"))
                self.assertEqual(report["execution"]["reason"], "incomplete-trx")

    def test_unverified_nonfailure_outcomes_are_not_explained_by_failure_notification(self):
        # Only the observed xUnit Failed case is allowlisted. A failure-shaped
        # message does not establish that an Error, abort or timeout completed.
        for outcome in ("Error", "Timeout", "Aborted", "NotExecuted"):
            with self.subTest(outcome=outcome):
                document = ET.fromstring(trx([("Scenario.Tests.AlphaTests", "Runs", outcome)], summary="Failed"))
                summary = document.find(f"{{{NS}}}ResultSummary")
                infos = ET.SubElement(summary, f"{{{NS}}}RunInfos")
                info = ET.SubElement(infos, f"{{{NS}}}RunInfo", outcome="Error")
                ET.SubElement(info, f"{{{NS}}}Text").text = (
                    "[xUnit.net 00:00:00.72]     Scenario.Tests.AlphaTests.Runs [FAIL]"
                )
                code, report = self.execute(ET.tostring(document), code=1)
                self.assertEqual((code, report["status"]), (2, "error"))
                self.assertEqual(report["execution"]["reason"], "incomplete-trx")

    def test_partial_notification_coverage_does_not_drop_other_failed_results(self):
        document = ET.fromstring(trx([
            ("Scenario.Tests.AlphaTests", "Runs", "Failed"),
            ("Scenario.Tests.AlphaTests", "Other", "Failed"),
        ], summary="Failed"))
        summary = document.find(f"{{{NS}}}ResultSummary")
        infos = ET.SubElement(summary, f"{{{NS}}}RunInfos")
        info = ET.SubElement(infos, f"{{{NS}}}RunInfo", outcome="Error")
        ET.SubElement(info, f"{{{NS}}}Text").text = (
            "[xUnit.net 00:00:00.72]     Scenario.Tests.AlphaTests.Runs [FAIL]"
        )
        code, report = self.execute(ET.tostring(document), code=1)
        self.assertEqual((code, report["status"]), (3, "failed"))
        self.assertEqual(report["tests"]["failed"], 2)
        self.assertEqual(report["classes"][0]["failedTests"], ["Other", "Runs"])

    def test_console_execution_reason_uses_safe_constant_not_diagnostic_text(self):
        self.process.side_effect = OSError(CANARY)
        with contextlib.redirect_stdout(io.StringIO()) as output:
            self.assertEqual(runner.main(["--execute"], repo_root=self.root), 2)
        self.assertIn("reason=execution-failed; exit=2", output.getvalue())
        self.assertNotIn("SYNTHETIC", output.getvalue())

    def test_unreported_definition_and_aborted_execution_result_are_error(self):
        for mutation in ("unreported-test", "aborted-execution"):
            with self.subTest(mutation=mutation):
                document = ET.fromstring(trx())
                if mutation == "unreported-test":
                    definitions = document.find(f"{{{NS}}}TestDefinitions")
                    unit = ET.SubElement(definitions, f"{{{NS}}}UnitTest", id="not-run")
                    ET.SubElement(unit, f"{{{NS}}}TestMethod", className="Scenario.Tests.AlphaTests", name="NeverRan")
                else:
                    document.find(f"{{{NS}}}Results")[0].set("executionResult", "Aborted")
                code, report = self.execute(ET.tostring(document))
                self.assertEqual(code, 2)
                self.assertEqual(report["execution"]["reason"], "incomplete-trx")

    def test_invalid_missing_and_extra_trx_are_error(self):
        for payload in (b"truncated <", b"<!DOCTYPE x><x />"):
            code, report = self.execute(payload)
            self.assertEqual(code, 2)
            self.assertEqual(report["execution"]["reason"], "invalid-trx")
        code, report = self.execute(side_effect=lambda: (self.root / runner.RAW_DIR / "live.trx").unlink())
        self.assertEqual(code, 2)
        self.assertEqual(report["execution"]["reason"], "missing-trx")
        code, report = self.execute(side_effect=lambda: (self.root / runner.RAW_DIR / "other.trx").write_bytes(trx()))
        self.assertEqual(code, 2)
        self.assertEqual(report["execution"]["reason"], "unexpected-trx")

    def test_missing_definitions_unknown_ids_and_duplicate_executions_fail_closed(self):
        for mutation in ("definitions", "unknown-id", "duplicate-execution", "unknown-outcome"):
            with self.subTest(mutation=mutation):
                document = ET.fromstring(trx([
                    ("Scenario.Tests.AlphaTests", "Runs", "Passed"),
                    ("Scenario.Tests.BetaTests", "Other", "Passed")]))
                results = document.find(f"{{{NS}}}Results")
                if mutation == "definitions":
                    document.remove(document.find(f"{{{NS}}}TestDefinitions"))
                elif mutation == "unknown-id":
                    results[1].set("testId", CANARY)
                elif mutation == "unknown-outcome":
                    results[1].set("outcome", CANARY)
                else:
                    results[1].set("executionId", results[0].get("executionId"))
                code, report = self.execute(ET.tostring(document))
                self.assertEqual(code, 2)
                self.assertEqual(report["execution"]["reason"], "invalid-trx")

    def test_unsafe_class_or_method_identifiers_fail_closed(self):
        for class_name, method in ((CANARY, "Runs"), ("Scenario.Tests.AlphaTests", CANARY),
                                   ("Scenario.Tests.AlphaTests", "Runs(value)")):
            with self.subTest(case=method == "Runs"):
                code, report = self.execute(trx([(class_name, method, "Failed")]), code=1)
                self.assertEqual(code, 2)
                self.assertEqual(report["classes"], [])
                self.assertEqual(report["execution"]["reason"], "invalid-trx")

    def test_process_nonzero_without_failures_is_execution_error(self):
        code, report = self.execute(code=1)
        self.assertEqual((code, report["status"]), (2, "error"))
        self.assertEqual(report["execution"]["reason"], "process-failed")

    def test_startup_error_and_timeout_are_reported_without_echoing_exception(self):
        for error, reason in ((OSError(CANARY), "execution-failed"),
                              (subprocess.TimeoutExpired([CANARY], 1, output=CANARY), "test-timeout")):
            with self.subTest(reason=reason):
                self.process.side_effect = error
                with contextlib.redirect_stdout(io.StringIO()) as output, contextlib.redirect_stderr(output):
                    self.assertEqual(runner.main(["--execute"], repo_root=self.root), 2)
                report = json.loads((self.root / runner.REPORT_DIR / "live-results.json").read_text())
                self.assertEqual(report["execution"]["reason"], reason)
                self.assertNotIn("SYNTHETIC", output.getvalue())

    def test_old_output_is_removed_before_startup_failure(self):
        for relative in (runner.REPORT_DIR / "old-secret.json", runner.RAW_DIR / "live.trx"):
            path = self.root / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(trx())
        self.process.side_effect = OSError(CANARY)
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(runner.main(["--execute"], repo_root=self.root), 2)
        self.assertFalse((self.root / runner.REPORT_DIR / "old-secret.json").exists())
        self.assertFalse((self.root / runner.RAW_DIR / "live.trx").exists())
        report = json.loads((self.root / runner.REPORT_DIR / "live-results.json").read_text())
        self.assertEqual(report["classes"], [])

    def test_module_mapping_without_recording_and_root_federated_credential(self):
        self.source("FederatedCredentialLifecycleScenarioTests.cs", "FederatedCredentialLifecycleScenarioTests")
        self.source("Network/NoRecordingTests.cs", "NoRecordingTests")
        rows = [("Scenario.Tests.NoRecordingTests", "Runs", "Failed"),
                ("Scenario.Tests.FederatedCredentialLifecycleScenarioTests", "Runs", "Passed"),
                ("Other.Namespace.MissingTests", "Runs", "Passed")]
        _, report = self.execute(trx(rows), code=1)
        modules = {item["fullName"]: item["module"] for item in report["classes"]}
        self.assertEqual(modules["Scenario.Tests.NoRecordingTests"], "Network")
        self.assertEqual(modules["Scenario.Tests.FederatedCredentialLifecycleScenarioTests"], "ManagedServiceIdentity")
        self.assertEqual(modules["Other.Namespace.MissingTests"], "Unmapped")

    def test_ambiguous_source_mapping_is_unmapped(self):
        self.source("Compute/AlphaTests.cs", "AlphaTests")
        _, report = self.execute()
        self.assertEqual(report["classes"][0]["module"], "Unmapped")

    def test_same_short_class_names_do_not_merge(self):
        self.source("Network/OtherAlpha.cs", "AlphaTests", "Scenario.Tests.Other")
        _, report = self.execute(trx([
            ("Scenario.Tests.AlphaTests", "Runs", "Passed"),
            ("Scenario.Tests.Other.AlphaTests", "Runs", "Failed")]), code=1)
        self.assertEqual(len(report["classes"]), 2)
        self.assertEqual(report["counts"], {"passed": 1, "failed": 1, "skipped": 0})
        self.assertEqual({row["module"] for row in report["classes"]}, {"Resources", "Network"})

    def test_source_comments_literals_and_multiple_declarations_are_conservative(self):
        path = self.source("Compute/SafeTests.cs", "SafeTests")
        path.write_text('namespace Scenario.Tests; // class Impostor {}\n'
                        'public class SafeTests { string x = "class Secret {}"; }', encoding="utf-8")
        nested = self.source("Network/NestedTests.cs", "OuterTests")
        nested.write_text('namespace Scenario.Tests; class OuterTests { class InnerTests {} }', encoding="utf-8")
        modules = runner.source_modules(self.root)
        self.assertEqual(modules["Scenario.Tests.SafeTests"], "Compute")
        self.assertNotIn("Scenario.Tests.Impostor", modules)
        self.assertEqual(modules["Scenario.Tests.OuterTests"], "Network")
        self.assertNotIn("Scenario.Tests.InnerTests", modules)

    def test_module_mapping_ignores_nested_helpers_and_raw_string_braces(self):
        path = self.source("Resources/LifecycleTests.cs", "LifecycleTests")
        path.write_text('namespace Scenario.Tests;\n'
                        'public class LifecycleTests {\n'
                        ' const string Template = """ { class NotAType {} } """;\n'
                        ' private class Helper {}\n}\n', encoding="utf-8")
        block = self.source("Compute/BlockTests.cs", "BlockTests")
        block.write_text('namespace Scenario.Tests { public class BlockTests { class Helper {} } }', encoding="utf-8")
        modules = runner.source_modules(self.root)
        self.assertEqual(modules["Scenario.Tests.LifecycleTests"], "Resources")
        self.assertEqual(modules["Scenario.Tests.BlockTests"], "Compute")
        self.assertNotIn("Scenario.Tests.Helper", modules)
        self.assertNotIn("Scenario.Tests.NotAType", modules)

    def test_same_test_id_supports_multiple_theory_executions(self):
        document = ET.fromstring(trx([
            ("Scenario.Tests.AlphaTests", "Theory", "Passed"),
            ("Scenario.Tests.AlphaTests", "Theory", "Failed")]))
        definitions = document.find(f"{{{NS}}}TestDefinitions")
        definitions.remove(definitions[1])
        document.find(f"{{{NS}}}Results")[1].set("testId", "test-0")
        code, report = self.execute(ET.tostring(document), code=1)
        self.assertEqual(code, 3)
        self.assertEqual(report["tests"], {"total": 2, "passed": 1, "failed": 1, "skipped": 0})
        self.assertEqual(report["classes"][0]["failedTests"], ["Theory"])

    def test_concurrent_execution_cannot_clear_current_outputs(self):
        self.execute()
        report = self.root / runner.REPORT_DIR / "live-results.json"
        before = report.read_bytes()
        self.process.reset_mock()
        with runner.execution_lock(self.root), contextlib.redirect_stdout(io.StringIO()) as output:
            self.assertEqual(runner.main(["--execute"], repo_root=self.root), 2)
        self.assertIn("execution lock unavailable", output.getvalue())
        self.assertEqual(report.read_bytes(), before)
        self.process.assert_not_called()

    def test_execution_lock_is_released_after_exception(self):
        with self.assertRaises(RuntimeError):
            with runner.execution_lock(self.root):
                raise RuntimeError("synthetic failure")
        with runner.execution_lock(self.root):
            pass

    def test_filter_injection_and_invalid_timeouts_never_launch_or_echo_input(self):
        arguments = [["--filter", value] for value in ("X|Y", "X&Y", "X(value)", " X ", "$(x)", CANARY)]
        arguments += [["--timeout-seconds", value] for value in ("nan", "inf", "0", "-1", "86401", CANARY)]
        for args in arguments:
            with self.subTest(argument_kind=args[0]):
                code, report = self.execute(arguments=args)
                self.assertEqual(code, 2)
                self.assertEqual(report["status"], "error")
        self.process.assert_not_called()

    def test_argument_parser_does_not_echo_untrusted_arguments(self):
        with contextlib.redirect_stderr(io.StringIO()) as output, self.assertRaises(SystemExit) as caught:
            runner.main(["--unknown", CANARY], repo_root=self.root)
        self.assertEqual(caught.exception.code, 2)
        self.assertNotIn("SYNTHETIC", output.getvalue())
        self.process.assert_not_called()

    def test_hash_inventory_ignores_json_outside_records(self):
        hashes = runner.recording_hashes(self.root)
        unrelated = self.root / runner.SCENARIOS / "Resources/Other.json"
        unrelated.write_text(CANARY, encoding="utf-8")
        self.assertEqual(runner.recording_hashes(self.root), hashes)

    def test_output_setup_and_report_write_errors_are_safe(self):
        for operation in ("prepare_outputs", "write_text"):
            with self.subTest(operation=operation):
                patch = (mock.patch.object(runner, "prepare_outputs", side_effect=OSError(CANARY))
                         if operation == "prepare_outputs" else
                         mock.patch.object(Path, "write_text", side_effect=OSError(CANARY)))
                # Invalid filter avoids any child invocation, including the write-error case.
                with patch, contextlib.redirect_stdout(io.StringIO()) as output, contextlib.redirect_stderr(output):
                    code = runner.main(["--execute", "--filter", "unsafe|filter"], repo_root=self.root)
                self.assertEqual(code, 2)
                self.assertNotIn("SYNTHETIC", output.getvalue())
        self.process.assert_not_called()

    def test_recording_modifications_additions_and_deletions_are_error_never_restored(self):
        for mutation in ("modify", "add", "delete"):
            with self.subTest(mutation=mutation):
                def change():
                    if mutation == "modify":
                        self.recording.write_text("owner modification", encoding="utf-8")
                    elif mutation == "add":
                        self.recording.with_name("OwnerAdded.json").write_text("owner addition", encoding="utf-8")
                    else:
                        self.recording.unlink()
                code, report = self.execute(side_effect=change)
                self.assertEqual(code, 2)
                self.assertEqual(report["execution"]["reason"], "recordings-changed")
                if mutation == "modify":
                    self.assertEqual(self.recording.read_text(), "owner modification")
                elif mutation == "add":
                    self.assertTrue(self.recording.with_name("OwnerAdded.json").exists())
                else:
                    self.assertFalse(self.recording.exists())

    def test_recording_guard_also_runs_after_timeout(self):
        def timeout(*args, **kwargs):
            self.recording.write_text("owner modification", encoding="utf-8")
            raise subprocess.TimeoutExpired([CANARY], 1)
        self.process.side_effect = timeout
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(runner.main(["--execute"], repo_root=self.root), 2)
        report = json.loads((self.root / runner.REPORT_DIR / "live-results.json").read_text())
        self.assertEqual(report["execution"]["reason"], "recordings-changed")
        self.assertEqual(self.recording.read_text(), "owner modification")

    def test_timeout_cleanup_precedes_integrity_check_report_and_lock_release(self):
        events = []
        hashes = runner.recording_hashes
        write_report = runner.write_report

        def inventory(root):
            events.append("integrity-check")
            return hashes(root)

        def timeout(*args, **kwargs):
            with self.assertRaises(OSError):
                with runner.execution_lock(self.root):
                    self.fail("Checkout lock released while test descendants still run.")
            events.append("descendants-stopped")
            raise subprocess.TimeoutExpired(["synthetic command"], 1)

        def report(*args, **kwargs):
            with self.assertRaises(OSError):
                with runner.execution_lock(self.root):
                    self.fail("Checkout lock released before the timeout report.")
            events.append("report")
            return write_report(*args, **kwargs)

        self.process.side_effect = timeout
        with (mock.patch.object(runner, "recording_hashes", side_effect=inventory),
              mock.patch.object(runner, "write_report", side_effect=report),
              contextlib.redirect_stdout(io.StringIO())):
            self.assertEqual(runner.main(["--execute"], repo_root=self.root), 2)
        self.assertEqual(events, ["integrity-check", "descendants-stopped", "integrity-check", "report"])
        with runner.execution_lock(self.root):
            pass

    def test_metadata_is_allowlisted_and_local_sha_needs_no_git_command(self):
        with mock.patch.dict(os.environ, {"BUILD_SOURCEVERSION": CANARY, "BUILD_BUILDID": CANARY}):
            git = self.root / ".git"
            (git / "refs/heads").mkdir(parents=True)
            (git / "HEAD").write_text("ref: refs/heads/main\n", encoding="utf-8")
            (git / "refs/heads/main").write_text(COMMIT, encoding="utf-8")
            _, report = self.execute()
        self.assertEqual(report["commit"], COMMIT)
        self.assertIsNone(report["runId"])
        self.process.assert_called_once()

    def test_no_repair_scan_git_or_publish_automation(self):
        # Every subprocess entry point except the single mocked dotnet call is a trap.
        original = Path.write_text
        destinations = []

        def write(path, *args, **kwargs):
            destinations.append(path)
            return original(path, *args, **kwargs)

        with (mock.patch.object(runner.subprocess, "Popen", side_effect=AssertionError("unexpected subprocess")),
              mock.patch.object(runner.os, "system", side_effect=AssertionError("unexpected shell")),
              mock.patch.object(Path, "write_text", write)):
            self.execute()
        self.process.assert_called_once()
        self.assertEqual({path.name for path in destinations}, {"live-results.json.tmp", "summary.md"})
        self.assertTrue(all(path.parent == self.root / runner.REPORT_DIR for path in destinations))
        command = self.process.call_args.args[0]
        self.assertEqual(command[0:2], ["dotnet", "test"])
        self.assertNotIn("Record", command)


if __name__ == "__main__":
    unittest.main()
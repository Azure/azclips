#!/usr/bin/env python3
"""Opt-in, one-shot live health reporting. No recording repair or publication."""

from __future__ import annotations

import argparse
from contextlib import contextmanager
import hashlib
import json
import math
import os
from pathlib import Path
import re
import shutil
import subprocess
from dataclasses import asdict, dataclass, field
from datetime import datetime, timezone
import xml.etree.ElementTree as ET

from live_test_process import run_process_tree


REPORT_DIR = Path("artifacts/live-report")
RAW_DIR = Path("artifacts/live-test-results")
SCENARIOS = Path("tests/Scenario.Tests")
IDENTIFIER = r"[A-Za-z_][A-Za-z0-9_]*"
FULL_NAME = rf"{IDENTIFIER}(?:\.{IDENTIFIER})*"
SHA = r"(?:[0-9a-fA-F]{40}|[0-9a-fA-F]{64})"
SKIPPED = "NotExecuted"
# TRX counter names, not display names or exception text.
OUTCOMES = {
    "Passed": "passed", "Failed": "failed", "Error": "error",
    "Timeout": "timeout", "Aborted": "aborted", "Inconclusive": "inconclusive",
    "NotRunnable": "notRunnable", "Disconnected": "disconnected",
    "Warning": "warning", "NotExecuted": "notExecuted",
    "Pending": "pending", "InProgress": "inProgress",
}


class SafeArgumentParser(argparse.ArgumentParser):
    def error(self, message: str) -> None:
        # argparse's default error can echo arbitrary command-line values.
        self.exit(2, "Invalid runner arguments.\n")


@dataclass
class ClassResult:
    name: str
    fullName: str
    module: str
    status: str = "passed"
    tests: int = 0
    passedTests: int = 0
    skippedTests: int = 0
    failedTests: list[str] = field(default_factory=list)


@dataclass
class ParsedResults:
    classes: list[ClassResult] = field(default_factory=list)
    reason: str | None = None

    def totals(self) -> dict[str, int]:
        total = sum(item.tests for item in self.classes)
        passed = sum(item.passedTests for item in self.classes)
        skipped = sum(item.skippedTests for item in self.classes)
        return {"total": total, "passed": passed,
                "failed": total - passed - skipped, "skipped": skipped}


def utc_now() -> str:
    return datetime.now(timezone.utc).isoformat().replace("+00:00", "Z")


def source_modules(root: Path) -> dict[str, str]:
    """Index top-level classes in the suite's single-namespace source files.

    Nested helper types do not make their enclosing scenario ambiguous. Duplicate
    declarations and unsupported namespace layouts remain unmapped. This index
    attributes results; Category=Live, not source scanning, selects test methods.
    """
    candidates: dict[str, list[str]] = {}
    for path in sorted((root / SCENARIOS).rglob("*.cs")):
        relative = path.relative_to(root / SCENARIOS)
        if any(part in {"obj", "bin", "Records"} for part in relative.parts):
            continue
        text = path.read_text(encoding="utf-8-sig")
        # Remove comments and literals so examples cannot claim class ownership.
        text = re.sub(r'//[^\n]*|/\*.*?\*/|(?P<raw>"{3,}).*?(?P=raw)|@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'',
                      " ", text, flags=re.DOTALL)
        namespaces = list(re.finditer(rf"\bnamespace\s+({FULL_NAME})\s*(?P<style>[;{{])", text))
        names = list(re.finditer(rf"\bclass\s+({IDENTIFIER})\b", text))
        for namespace in namespaces:
            for name in names:
                module = "Unmapped"
                if len(namespaces) == 1:
                    depth = text.count("{", 0, name.start()) - text.count("}", 0, name.start())
                    expected_depth = 0 if namespace["style"] == ";" else 1
                    if name.start() < namespace.end() or depth != expected_depth:
                        continue
                    if len(relative.parts) > 1:
                        folder = relative.parts[0]
                        if folder not in {"Infrastructure", "Recording", "Parity"} and re.fullmatch(IDENTIFIER, folder):
                            module = folder
                    elif name[1].startswith("FederatedCredential"):
                        module = "ManagedServiceIdentity"
                candidates.setdefault(f"{namespace[1]}.{name[1]}", []).append(module)
    return {name: modules[0] if len(modules) == 1 else "Unmapped"
            for name, modules in candidates.items()}


def recording_hashes(root: Path) -> dict[Path, str]:
    """Inventory only Records JSON; hashes and paths never enter the report."""
    hashes = {}
    for path in (root / SCENARIOS).glob("**/Records/**/*.json"):
        with path.open("rb") as stream:
            hashes[path.relative_to(root)] = hashlib.file_digest(stream, "sha256").hexdigest()
    return hashes


def parse_trx(path: Path, modules: dict[str, str]) -> ParsedResults:
    parsed = ParsedResults()
    try:
        content = path.read_bytes()
        if b"<!DOCTYPE" in content.upper() or b"<!ENTITY" in content.upper():
            raise ValueError
        document = ET.fromstring(content)
        namespace = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
        if document.tag != namespace + "TestRun":
            raise ValueError

        def findall(element: ET.Element, query: str) -> list[ET.Element]:
            return element.findall("/".join(namespace + part for part in query.split("/")))

        definitions: dict[str, tuple[str, str]] = {}
        for definition in findall(document, "TestDefinitions/UnitTest"):
            methods = findall(definition, "TestMethod")
            test_id = definition.get("id")
            if not test_id or test_id in definitions or len(methods) != 1:
                raise ValueError
            class_name = methods[0].get("className", "")
            method_name = methods[0].get("name", "")
            if not re.fullmatch(FULL_NAME, class_name) or not re.fullmatch(IDENTIFIER, method_name):
                raise ValueError
            definitions[test_id] = (class_name, method_name)

        by_class: dict[str, ClassResult] = {}
        outcomes = dict.fromkeys(OUTCOMES, 0)
        execution_ids: set[str] = set()
        referenced_ids: set[str] = set()
        failed_methods: set[str] = set()
        containers = findall(document, "Results")
        results = findall(document, "Results/UnitTestResult")
        if len(containers) != 1 or len(containers[0]) != len(results):
            raise ValueError
        for result in results:
            identity = definitions.get(result.get("testId", ""))
            execution_id = result.get("executionId")
            outcome = result.get("outcome", "")
            if identity is None or not execution_id or execution_id in execution_ids or outcome not in OUTCOMES:
                raise ValueError
            execution_ids.add(execution_id)
            referenced_ids.add(result.get("testId", ""))
            outcomes[outcome] += 1
            class_name, method_name = identity
            item = by_class.setdefault(class_name, ClassResult(
                name=class_name.rsplit(".", 1)[-1], fullName=class_name,
                module=modules.get(class_name, "Unmapped")))
            item.tests += 1
            if outcome == "Passed":
                item.passedTests += 1
            elif outcome == SKIPPED:
                item.skippedTests += 1
            elif method_name not in item.failedTests:
                item.failedTests.append(method_name)
            if outcome == "Failed":
                failed_methods.add(f"{class_name}.{method_name}")
            # Keep valid evidence even if a later row or the summary is invalid.
            parsed.classes = list(by_class.values())

        summaries = findall(document, "ResultSummary")
        counters = findall(document, "ResultSummary/Counters")
        if len(summaries) != 1 or len(counters) != 1:
            parsed.reason = "incomplete-trx"
            return parsed
        counter = counters[0]
        expected = {"total": len(results), "executed": len(results) - outcomes[SKIPPED]}
        expected.update({counter_name: outcomes[outcome] for outcome, counter_name in OUTCOMES.items()})
        for name, value in expected.items():
            raw = counter.get(name, "0" if name not in {"total", "executed", "passed", "failed"} else "")
            if not re.fullmatch(r"[0-9]+", raw) or int(raw) != value:
                parsed.reason = "incomplete-trx"
                return parsed
        # Unknown nonzero counters or an aborted host must not look complete.
        if any(name not in expected and value != "0" for name, value in counter.attrib.items()):
            parsed.reason = "incomplete-trx"
        if referenced_ids != set(definitions):
            parsed.reason = "incomplete-trx"
        summary = summaries[0]
        failures = parsed.totals()["failed"]
        allowed = {"Completed", "Passed"} | ({"Failed"} if failures else set())

        def explained_test_failure(info: ET.Element) -> bool:
            # VSTest records xUnit's ordinary failed-method notification as a
            # RunInfo Error too. Accept only the fixed adapter envelope referring
            # to an already-failed result; never copy this diagnostic into reports.
            if info.get("outcome") != "Error" or len(info) != 1 or info[0].tag != namespace + "Text":
                return False
            if len(info[0]) or (info.text or "").strip() or (info[0].tail or "").strip():
                return False
            notification = re.fullmatch(
                rf"\[xUnit\.net [0-9]+:[0-9]{{2}}:[0-9]{{2}}\.[0-9]+\][ \t]+"
                rf"(?P<method>{FULL_NAME})[ \t]+\[FAIL\]",
                (info[0].text or "").strip(),
            )
            return notification is not None and notification["method"] in failed_methods

        if (summary.get("outcome") not in allowed
                or (summary.get("outcome") == "Passed" and (failures or outcomes[SKIPPED]))
                or any(element.get("executionResult", "Completed") not in allowed
                      for element in (document, summary, *results))
                or outcomes["Pending"] or outcomes["InProgress"]
                or findall(summary, "Output/ErrorInfo")
                or any(info.get("outcome") not in {"Passed", "Completed"} and not explained_test_failure(info)
                       for info in findall(summary, "RunInfos/RunInfo"))):
            parsed.reason = "incomplete-trx"
        if not results and parsed.reason is None:
            parsed.reason = "no-tests"
    except (OSError, ValueError, ET.ParseError):
        parsed.reason = "invalid-trx"
    finally:
        # Also finalize rows retained before an invalid later row.
        for item in parsed.classes:
            item.failedTests.sort()
            item.status = ("skipped" if item.skippedTests == item.tests else
                           "passed" if item.passedTests == item.tests else "failed")
        parsed.classes.sort(key=lambda item: ({"failed": 0, "skipped": 1, "passed": 2}[item.status], item.fullName))
    return parsed


def commit_sha(root: Path) -> str | None:
    """Read local Git metadata only; never invoke Git or echo metadata errors."""
    supplied = os.environ.get("BUILD_SOURCEVERSION", "")
    if re.fullmatch(SHA, supplied):
        return supplied.lower()
    try:
        git_dir = root / ".git"
        if git_dir.is_file():
            pointer = git_dir.read_text(encoding="utf-8").strip()
            if not pointer.startswith("gitdir: "):
                return None
            git_dir = (root / pointer[8:]).resolve()
        head = (git_dir / "HEAD").read_text(encoding="utf-8").strip()
        if re.fullmatch(SHA, head):
            return head.lower()
        if not head.startswith("ref: refs/") or ".." in head or "\\" in head:
            return None
        reference = head[5:]
        common_dir = git_dir
        if (git_dir / "commondir").is_file():
            common_dir = (git_dir / (git_dir / "commondir").read_text(encoding="utf-8").strip()).resolve()
        loose = common_dir / reference
        if loose.is_file():
            value = loose.read_text(encoding="utf-8").strip()
            return value.lower() if re.fullmatch(SHA, value) else None
        for line in (common_dir / "packed-refs").read_text(encoding="utf-8").splitlines():
            pieces = line.split(" ")
            if len(pieces) == 2 and pieces[1] == reference and re.fullmatch(SHA, pieces[0]):
                return pieces[0].lower()
    except (OSError, UnicodeError):
        pass
    return None


def prepare_outputs(root: Path) -> None:
    # These are dedicated, fixed output roots, never arbitrary caller paths.
    for relative in (REPORT_DIR, RAW_DIR):
        directory = root / relative
        if any(path.is_symlink() or path.is_junction() for path in (root / "artifacts", directory)):
            raise OSError
        if directory.exists():
            shutil.rmtree(directory)
        directory.mkdir(parents=True)


@contextmanager
def execution_lock(root: Path):
    """Hold an OS file lock before replacing outputs; crashes release the lock.

    The marker may remain on disk. Do not remove it on release: another process
    could already be waiting on that inode. Neither marker nor lock is a report.
    """
    directory = root / "artifacts"
    directory.mkdir(parents=True, exist_ok=True)
    if directory.is_symlink() or directory.is_junction():
        raise OSError
    marker = directory / "live-report.lock"
    if marker.is_symlink() or marker.is_junction():
        raise OSError
    with marker.open("a+b") as stream:
        if os.name == "nt":
            import msvcrt
            stream.seek(0, os.SEEK_END)
            if stream.tell() == 0:
                stream.write(b"\0")
                stream.flush()
            stream.seek(0)
            msvcrt.locking(stream.fileno(), msvcrt.LK_NBLCK, 1)
        else:
            import fcntl
            fcntl.flock(stream, fcntl.LOCK_EX | fcntl.LOCK_NB)
        try:
            yield
        finally:
            if os.name == "nt":
                stream.seek(0)
                msvcrt.locking(stream.fileno(), msvcrt.LK_UNLCK, 1)
            else:
                fcntl.flock(stream, fcntl.LOCK_UN)


def write_report(root: Path, parsed: ParsedResults, started: str, scenario_filter: str) -> int:
    tests = parsed.totals()
    if parsed.reason:
        status, code = "error", 2
    elif tests["total"] == tests["skipped"]:
        status, code = "skipped", 2
    elif tests["failed"] or tests["skipped"]:
        status, code = "failed", 3
    else:
        status, code = "passed", 0
    raw_run_id = os.environ.get("BUILD_BUILDID", os.environ.get("AZCLIPS_TEST_RUN_ID", ""))
    run_id = int(raw_run_id) if re.fullmatch(r"[0-9]{1,18}", raw_run_id) else None
    report = {
        "schemaVersion": 2, "reportType": "live-test-health", "mode": "live",
        "status": status, "startedAt": started, "finishedAt": utc_now(),
        "commit": commit_sha(root), "runId": run_id, "filter": scenario_filter,
        "exitCode": code,
        "execution": {"status": "error" if parsed.reason else "completed", "reason": parsed.reason},
        "counts": {state: sum(item.status == state for item in parsed.classes)
                   for state in ("passed", "failed", "skipped")},
        "tests": tests, "classes": [asdict(item) for item in parsed.classes],
    }
    lines = ["# Live test health", "", f"Result: {status}; exit code: {code}.",
             f"Execution: {report['execution']['status']}; reason: {parsed.reason or 'none'}.",
             f"Tests: {tests['total']}; passed: {tests['passed']}; failed: {tests['failed']}; skipped: {tests['skipped']}.",
             "", "| Class | Module | Status | Tests | Passed | Skipped | Failed methods |",
             "| --- | --- | --- | ---: | ---: | ---: | --- |"]
    for item in parsed.classes:
        lines.append(f"| {item.fullName} | {item.module} | {item.status} | {item.tests} | "
                     f"{item.passedTests} | {item.skippedTests} | {', '.join(item.failedTests)} |")
    directory = root / REPORT_DIR
    try:
        (directory / "summary.md").write_text("\n".join(lines) + "\n", encoding="utf-8")
        # Publish one complete JSON document; readers must never see a partial write.
        pending = directory / "live-results.json.tmp"
        pending.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
        pending.replace(directory / "live-results.json")
    except OSError:
        print("Live test health: error; report write failed; exit=2.")
        return 2
    print(f"Live test health: {status}; tests={tests['total']}, passed={tests['passed']}, "
            f"failed={tests['failed']}, skipped={tests['skipped']}; "
            f"reason={parsed.reason or 'none'}; exit={code}.")
    return code


def main(argv: list[str] | None = None, *, repo_root: Path | None = None) -> int:
    parser = SafeArgumentParser(description=__doc__)
    parser.add_argument("--execute", action="store_true", help="Authorize one credentialed live test invocation.")
    parser.add_argument("--filter", default="", help="Optional FullyQualifiedName substring: letters, digits, dot, underscore.")
    parser.add_argument("--timeout-seconds", default="1800", help="Finite process timeout, 1..86400 seconds (default: 1800).")
    args = parser.parse_args(argv)
    reason = None
    scenario_filter = args.filter
    if scenario_filter and not re.fullmatch(r"[A-Za-z0-9_.]+", scenario_filter):
        reason, scenario_filter = "invalid-filter", ""
    try:
        timeout = float(args.timeout_seconds)
    except ValueError:
        timeout = math.nan
    if not math.isfinite(timeout) or not 1 <= timeout <= 86400:
        reason = "invalid-timeout"
    if not args.execute:
        if reason:
            print("Invalid runner arguments.")
            return 2
        print("PLAN ONLY: one prebuilt Scenario.Tests invocation; Category=Live"
              + (f"&FullyQualifiedName~{scenario_filter}" if scenario_filter else "")
              + ". No build, tests, credentials, or output changes. Requires --execute.")
        return 0

    root = repo_root if repo_root is not None else Path(__file__).resolve().parents[3]
    try:
        with execution_lock(root):
            return execute(root, scenario_filter, timeout, reason)
    except OSError:
        print("Live test health: error; execution lock unavailable; exit=2.")
        return 2


def execute(root: Path, scenario_filter: str, timeout: float, reason: str | None) -> int:
    """Run once under the checkout lock; only safe report fields reach the console."""
    started = utc_now()
    parsed = ParsedResults(reason=reason)
    try:
        prepare_outputs(root)
    except OSError:
        print("Live test health: error; output setup failed; exit=2.")
        return 2
    if reason:
        return write_report(root, parsed, started, scenario_filter)

    before: dict[Path, str] | None = None
    try:
        modules = source_modules(root)
        before = recording_hashes(root)
        child_env = {key: value for key, value in os.environ.items() if key.upper() != "AZURE_TEST_MODE"}
        child_env["AZURE_TEST_MODE"] = "Live"
        test_filter = "Category=Live" + (f"&FullyQualifiedName~{scenario_filter}" if scenario_filter else "")
        command = ["dotnet", "test", str(SCENARIOS / "Scenario.Tests.csproj"), "--no-build",
                   "--filter", test_filter, "--logger", "trx;LogFileName=live.trx",
                   "--results-directory", str(root / RAW_DIR)]
        with (root / RAW_DIR / "test-output.log").open("wb") as log:
            process = run_process_tree(command, cwd=root, env=child_env,
                                       stdout=log, timeout=timeout)
        trx_files = list((root / RAW_DIR).rglob("*.trx"))
        if len(trx_files) != 1:
            parsed.reason = "missing-trx" if not trx_files else "unexpected-trx"
        else:
            parsed = parse_trx(trx_files[0], modules)
            if process.returncode != 0 and not parsed.totals()["failed"]:
                parsed.reason = parsed.reason or "process-failed"
    except subprocess.TimeoutExpired:
        parsed.reason = "test-timeout"
    except OSError:
        parsed.reason = "execution-failed"
    except (ValueError, UnicodeError):
        parsed.reason = "invalid-source"
    finally:
        if before is not None:
            try:
                if recording_hashes(root) != before:
                    parsed.reason = "recordings-changed"
            except OSError:
                parsed.reason = "recording-check-failed"
    return write_report(root, parsed, started, scenario_filter)


if __name__ == "__main__":
    raise SystemExit(main())
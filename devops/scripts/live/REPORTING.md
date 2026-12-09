# Report-only live health — issue #838

[report_live_tests.py](report_live_tests.py) is the standalone, opt-in foundation
for live-test health reporting. Its schema-2 contract is independent of the legacy
schema-1 recording-refresh report. No pipeline, dashboard, scheduling, sign-in, or
publication wiring is included. Legacy playback and repair documentation remains in
[README.md](README.md).

## Plan and authorized execution

The runner requires **Python 3.12 or later**, the repository's pinned .NET SDK, and a
separate, current build containing the reviewed live-method traits.

- Without `--execute`, it prints a plan only: no build, test discovery/execution,
  credential inspection, output cleanup, lock creation, or artifact writes.
- With explicitly authorized `--execute` and valid inputs, it invokes exactly one
  prebuilt `dotnet test` run of `tests/Scenario.Tests/Scenario.Tests.csproj` with
  `--no-build`, child `AZURE_TEST_MODE=Live`, and `--filter Category=Live`.
  An inherited Record mode is replaced only in the child; the parent is unchanged.
- Optional `--filter X` accepts only `[A-Za-z0-9_.]+` and becomes
  `Category=Live&FullyQualifiedName~X`. Whitespace and filter expressions are rejected,
  not normalized. `--timeout-seconds` must be finite, from 1 through 86400 seconds;
  its default is 1800.
- The timeout stops execution of the contained process tree, not just the `dotnet`
  launcher. Windows uses a Job Object assigned before the launcher can start tests;
  POSIX uses a private session/process group. Teardown runs on timeout, interruption,
  and early launcher exit, and finishes before integrity checks and lock release.
  If the OS cannot confirm teardown, the runner retains its lock rather than allow
  another invocation to delete outputs still being written. The execution deadline
  does not impose a separate deadline on that safety wait.
- The helper must run on the main thread. Before launching, it installs temporary
  handlers for `SIGTERM`, `SIGINT`, and available `SIGHUP`/`SIGQUIT`/`SIGBREAK` signals.
  Cancellation during the test wait unwinds into teardown; requests during launch
  or teardown are deferred until descendants are stopped. Repeated catchable signals
  cannot bypass that barrier. Original handlers are then restored, and the first
  request exits nonzero (`128 + signal`). Cancellation does not promise a fresh
  report. `SIGKILL`, forced process termination, or agent loss cannot be handled;
  externally enforced agent/process containment is still required for those cases.
- Windows teardown prevents new job members, retains verified process handles,
  then terminates and waits for each process object to become signalled. Zero job
  accounting alone is not the completion barrier: process termination and pending
  I/O cleanup can still be in progress. Integrity checks run only after both waits.
- The runner does not build, sign in, validate credentials, or create a credential
  profile. Credentialed execution remains pending separate explicit authorization
  and approved, provisioned credentials. Adding the runner or these docs authorizes
  neither local nor remote live execution.

Live scenarios can create, change, and delete real resources and incur costs.
Authorization must cover those operations, not just health reads. Existing quota,
permissions, resource-isolation, and cleanup limitations still apply; a process timeout
does not guarantee cloud-resource cleanup. On POSIX, descendants must remain in the
private process group; intentionally detached processes require agent-level containment.

## Live selection and maintenance

Only reviewed test methods carrying the method-level `Category=Live` trait are
eligible. Traits select tests; the environment variable selects their mode. Source
scanning and recording existence do not discover or enroll live tests. Fake-backed,
playback, and framework-only tests must not be reported as live coverage.

When adding live coverage, review real authentication, resource isolation, helpers,
and cleanup. Add method-level Category/Module traits and the matching entry to
`LiveTestCatalogTests.s_reviewedLiveMethods` in
[LiveTestCatalogTests.cs](../../../tests/Scenario.Tests/Recording/LiveTestCatalogTests.cs).
Keep this reviewed allowlist independent: never generate it from the traits it guards.
Its metadata-only checks must not construct scenarios, instantiate custom Fact
attributes, inspect profiles, or execute live methods. See the
[scenario guide](../../../tests/Scenario.Tests/README.md#locally) for framework behavior.

Live mode does not read recording JSON, snapshot requests, buffer responses for
capture, invoke recording callbacks, or touch consumption ledgers; `Save()` is a
no-op. Real authentication, command-result assertions, setup, polling, and cleanup
remain active. Normal product auth caches and scenario output/temp files are not
recordings and retain their normal behavior.

## Output safety and locking

- The only publishable report files are `artifacts/live-report/live-results.json`
  and `artifacts/live-report/summary.md`. Under the checkout lock, the runner clears
  both dedicated output roots before execution, including fresh error reports for
  invalid filters or timeouts. Stale results must not represent a new run.
- Sensitive TRX and combined child stdout/stderr stay only under
  `artifacts/live-test-results`. Never publish raw diagnostics: they may contain
  credentials, request URLs, or test values. Child output and exception text are
  never echoed; the console emits only safe plan, status/count, or error text.
- The runner holds an OS file lock at `artifacts/live-report.lock` before clearing
  or replacing outputs. An overlapping invocation exits 2 without touching the
  active run's report. The marker remains on disk; the OS releases the lock on
  process exit. Do not remove the marker on release. It is not a report artifact.
- The summary is written first, then the complete JSON is published by atomic rename.
  An unavailable or unwritable output location may yield only a safe console error,
  not a report. A lock/setup failure likewise must not be mistaken for fresh results.
- Records JSON paths and SHA-256 hashes are compared before and after the child,
  including timeout/error paths. Added, deleted, or changed files force an error.
  Paths, hashes, and recording content never enter reports. The runner never writes
  or restores owner recordings. This check detects net content/inventory changes,
  not transient child writes later reverted.

## Result validation and module mapping

TRX identities come only from `TestDefinitions/UnitTest/TestMethod` (`className` and
method `name`), joined by `testId`. Identifier syntax is enforced; unsupported
identities fail closed. Display names, theory arguments, messages, stack traces,
URLs, request values, and exception text never enter JSON or Markdown.

The parser checks definitions, counters, unique executions, summary outcome and
`executionResult`, unfinished outcomes, and host errors. Missing, invalid, empty,
partial, aborted, inconsistent, or multiple TRX files cannot yield a passing run.
A nonzero process exit without per-test failures is an execution error; startup
failure and timeout also produce fresh error reports when output is available.
VSTest may place xUnit's fixed `Class.Method [FAIL]` notification in a `RunInfo`
error entry even when the run completed normally. The parser accepts that exact
adapter envelope only when it matches an independently failed test result. Other
run-level diagnostics remain execution errors, and diagnostic text is never published.
The console result includes the same safe execution-reason code as the JSON report,
so an execution error can be distinguished without exposing raw diagnostics.

Every `NotExecuted` result counts as skipped. Other non-success outcomes are failures
or execution errors. A class with passes and skips is failed; an all-skipped class is
skipped. Any skipped tests prevent a passing run. An all-skipped run is **never green**.

Modules come from conservative source namespace/top-level class declarations and
the first module folder, even without recordings. Root `FederatedCredential*` classes
map to `ManagedServiceIdentity`. Nested helper classes are ignored so their enclosing
top-level scenario still maps to its source module. Source must be UTF-8; unsupported
or ambiguous declarations map to `Unmapped` because the scanner is not a full C#
parser. A live-trait method still runs if its module is `Unmapped`. `fullName` preserves
namespace identity; equal short class names are not merged. Modules are not squad
owners and do not assign work.

## Schema-2 contract

Breaking field or outcome changes require a schema-version increase; optional additive
metadata does not. Schema 2 does not replace legacy schema 1. Dashboard support belongs
in its separate repository and is not wired into this foundation.

Top-level fields are `schemaVersion: 2`, `reportType: "live-test-health"`, `mode: "live"`,
`status: "passed" | "failed" | "skipped" | "error"`, UTC ISO `startedAt`/`finishedAt`,
`commit`, `runId`, `filter`, `exitCode`, `execution`, `counts`, `tests`, and `classes`.

- `commit` is a validated SHA or null. It uses `BUILD_SOURCEVERSION` or reads local
  Git metadata without launching Git. It neither describes uncommitted changes nor
  proves the prebuilt binaries match the checkout.
- `runId` is a number or null. It uses `BUILD_BUILDID`, then `AZCLIPS_TEST_RUN_ID` if
  absent; values other than 1–18 decimal digits become null. `filter` is the plain
  substring, not the combined VSTest expression. Invalid filters are reported as empty.
- `execution.status` is `completed` or `error`. `execution.reason` is null or one of:
  `invalid-filter`, `invalid-timeout`, `invalid-source`, `execution-failed`, `test-timeout`,
  `missing-trx`, `unexpected-trx`, `invalid-trx`, `incomplete-trx`, `no-tests`,
  `process-failed`, `recordings-changed`, `recording-check-failed`.
- `counts` counts classes (`passed`, `failed`, `skipped`); `tests` counts individual
  results, including theory cases (`total`, `passed`, `failed`, `skipped`).
- Each class has `name`, `fullName`, `module`, `status`, `tests`, `passedTests`,
  `skippedTests`, and `failedTests`. Classes sort failed, skipped, passed, then full
  name. `failedTests` holds deduplicated method identifiers, not theory case names;
  use test counts for failed cases. Skips do not invent failed-method identifiers.

| Run status | Exit code | Meaning |
| --- | --- | --- |
| `passed` | 0 | All results passed |
| `failed` | 3 | Completed test failures or mixed passed/skipped results |
| `skipped` | 2 | All results skipped; not healthy |
| `error` | 2 | Execution or validation error; retained class evidence cannot override it |

Safe synthetic example only; **not an executed Azure test**:

```json
{
  "schemaVersion": 2,
  "reportType": "live-test-health",
  "mode": "live",
  "status": "failed",
  "startedAt": "2026-12-01T10:00:00Z",
  "finishedAt": "2026-12-01T10:01:00Z",
  "commit": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
  "runId": null,
  "filter": "ExampleTests",
  "exitCode": 3,
  "execution": { "status": "completed", "reason": null },
  "counts": { "passed": 0, "failed": 1, "skipped": 0 },
  "tests": { "total": 2, "passed": 1, "failed": 1, "skipped": 0 },
  "classes": [
    {
      "name": "ExampleTests",
      "fullName": "Scenario.Tests.ExampleTests",
      "module": "Resources",
      "status": "failed",
      "tests": 2,
      "passedTests": 1,
      "skippedTests": 0,
      "failedTests": ["ExampleMethod"]
    }
  ]
}
```

## Owner action and validation evidence

Scenario/module owners investigate failures and manually record reviewed fixes when
recordings need updating. The runner never repairs, retries, re-records, replays,
scans, changes Git state, publishes, or opens PRs. Recording/PR automation is parked,
not deleted; the legacy script and pipeline remain separate from this runner.

[test_report_live_tests.py](test_report_live_tests.py) uses mocked child calls,
temporary files, and synthetic TRX only: no .NET, Azure, credentials, Git commands,
or network access. The parser also accepts real offline VSTest output, including
theory cases sharing one test definition.

[test_live_test_process.py](test_live_test_process.py) exercises real local Python
children and grandchildren, including timeout and early parent exit. It checks that
no descendant can keep writing after return. It never invokes .NET or Azure; run it
alongside the reporting tests when changing process lifetime handling. Signal-phase
tests cover launch, wait, teardown, repeated requests and caller-handler restoration.
The native POSIX regression sends real termination signals while a child/grandchild
writes a heartbeat and verifies that the checkout stays locked until teardown finishes;
it is skipped on Windows and runs in the credential-free Linux unit-test job.
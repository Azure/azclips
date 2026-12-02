# Live scenario health reporting: ADO validation branch

This worktree prepares the existing `refresh-recordings-ado` test branch to run reviewed
live scenarios without capturing or rewriting recordings. Its YAML is manual-only
(`schedules: []`) and accepts exactly `refs/heads/refresh-recordings-ado`, not `main` or
an arbitrary branch. The production integration remains a separate local change with
its Monday 06:00 UTC schedule and `main` restriction. Both keep the authorized class filter.
This pipeline does not repair failures,
fetch a GitHub publishing token, push branches or open pull requests. Module owners
investigate failures and update recordings manually when a reviewed fix requires it.

See [REPORTING.md](REPORTING.md) for the foundation runner and schema-2 contract.
Pipeline integration depends on that foundation, including descendant-process
termination before integrity checks and checkout-lock release. The preflight rejects
a checkout without the reporter/helper before building or reading credentials.

## Execution flow

1. Check the internal project and `refs/heads/refresh-recordings-ado`. Reject malformed manual filters;
   surrounding whitespace is trimmed, then only letters, digits, `_` and `.` are accepted.
2. Select Python 3.12, validate the foundation imports with a plan-only invocation,
   install the pinned .NET SDK and build the solution in Debug.
3. Use the existing approved connection to read the live-test principal secret at
   runtime. Names and secret values are passed through task environment variables;
   no credentials or resource identifiers are committed to the repository.
4. Explicitly sign the built Azclips CLI in. An ADO task's own Azure login does not
   populate the Azclips profile store. `AZCLIPS_HOME` isolates that profile under the
   agent's temporary directory; session bus/keyring access is disabled consistently.
5. Invoke `report_live_tests.py --execute` once with the validated filter and a
   five-hour execution limit. The foundation selects `Category=Live`, sets child
   `AZURE_TEST_MODE=Live`, and checks that recording contents/inventory stay unchanged.
6. Copy only newly produced `live-results.json` and `summary.md` into a separate
   temporary publish directory, then publish them even when tests or execution fail.
7. An `always()` step removes the Azclips profile and sensitive raw diagnostics.

The job allows six hours; the reporter step allows five and a half hours to leave
time for process teardown, results publication and cleanup. Hard agent termination
or cancellation can still prevent a report and leave cloud resources behind. Removing
the profile is not cloud-resource cleanup. Do not equate playback success with live health.

## Results and dashboard integration

| Exit | Meaning | Run result |
| --- | --- | --- |
| 0 | All selected live tests passed | Success |
| 3 | Completed test failures or mixed passes/skips | Failed, safe report published |
| 2 | Execution error or all tests skipped | Failed, safe report published when available |
| other | Unexpected launch/tool failure | Failed; publish only fresh safe outputs |

`LiveTestResults` contains **only** schema-2 `live-results.json` and `summary.md`.
The existing retry-safe template uses `LiveTestResults_attempt<N>` for job retries;
dashboard readers must choose the highest attempt, not reuse the first failed report.
No raw TRX, combined logs, recordings, lock markers or neighboring files are artifacts.
The summary appears on the run page. Publication never converts a failed run to success.

A marker created immediately before execution requires both outputs to be strictly
newer before staging. Missing or partial output after exit 0 becomes exit 2. A lock,
startup, build or sign-in failure must not publish the prior run's results as new.
Consumers must display the latest pipeline outcome separately from the last available
test report. A local dashboard override also takes precedence until explicitly cleared.

This replaces schema-1 `RecordingRefreshResults` for this pipeline. Dashboard work is
maintained in a separate repository; consumers must explicitly support schema 2 and
the `live-test-health` report type rather than interpret it as recording freshness.

## Internal resource setup

The owning team must configure and verify these controls outside PR-editable YAML:

- Preserve the test pipeline's existing protected variable setup and approved
  connection. Production will link its approved live-test group, but the test YAML
  deliberately adds no group dependency. Required references remain `LiveTestServiceConnectionName`,
  `LiveTestServicePrincipalKeyVaultName`, `LiveTestServicePrincipalSecretName`,
  `LiveTestServicePrincipalId`, `LiveTestTenantId` and `LiveTestSubscriptionId` references.
  Values stay in internal configuration; the principal secret remains in the vault.
- Permit queue/edit operations only for authorized internal users. Add Branch control
  allowing this exact test branch only on the test resource, and an Exclusive lock.
  Keep the production resource restricted to trusted `main` revisions.
  YAML `pr: none` and source/project guards alone are not a security boundary.
- Keep the approved pool and least-privilege test identity. Do not grant the shared
  agent pool a managed identity with test-resource access. Validate token renewal and
  permissions for the duration and full set of scenarios, not only the sign-in step.
- Storage data-plane scenarios additionally need the approved `LiveTestStorageAccountKey`
  secret for their preconfigured account. It is mapped only to the reporter task as
  `AZCLIPS_TEST_STORAGE_ACCOUNT_KEY`. Empty/unresolved values are unset with a warning;
  storage setup failures remain visible, not hidden by skipping the module.
- Check the scenario prerequisites, including test-region quota, provider registration,
  Bicep availability, fixed-name storage resources and isolation from other cleanup jobs.
- Remove access to the former credentialed GitHub Actions runner and its managed identity
  through runner/resource configuration; deleting its old workflow alone is insufficient.
  Retire obsolete secrets only after confirming no remaining consumers.

The old workflow was removed by the migration commits. Runner deregistration, resource
permissions and a credentialed schema-2 run are operational validation, not facts proven
by YAML or the offline fixtures. These remain prerequisites for closing the migration.

The test branch already contains a deliberate broken-recording commit used to exercise
the former repair flow. This preparation leaves that committed fixture untouched. Live
mode does not read it; the ordinary playback suite can still fail on it until the fixture
is separately reviewed/restored. It must not be carried into the production PR.

## Validation and ownership

`devops/scripts/ci/test_pipeline_input_safety.py` executes the actual YAML Bash against
local stubs. It checks source/filter guards, credential handling, one-shot live execution,
freshness, safe staging, failure publication, retry names and always-running cleanup.
Neither these fixtures nor the foundation's unit tests contact Azure.

Module attribution is not automatic squad assignment. The pipeline/resource owner and
failure triage process still need explicit team agreement. Scenario owners maintain their
recordings. `refresh_recordings.py` remains for separately authorized local maintenance,
but it is not invoked by this reporting pipeline.

# Live scenario health reporting

PR2 integrates reviewed live scenarios into the existing `azclips-refresh-recordings`
internal pipeline without capturing or rewriting recordings. The integration keeps its
name, Monday 06:00 UTC schedule on `main` in the `internal` project, the existing
pipeline-definition variables and authorized manual class filter. It does not repair
failures, fetch a GitHub publishing token, push branches or open pull requests. Module
owners investigate failures and update recordings manually when a reviewed fix requires it.

## Scope and follow-up

The scheduled report is **LIVE ONLY**. It does not read recordings for playback and
cannot detect corrupt or stale playback fixtures. The before/after recording integrity
check guards against unintended changes; it does not validate playback behavior.
Existing offline CI performs Playback against the committed fixtures. A separate
scheduled playback report remains a follow-up and is **not implemented** by this PR2.
Neither live success nor playback success proves the other mode is healthy.

This PR2 does not close the entire clarified reporting requirement or issue #1357.
Dashboard integration is maintained separately and is not delivered or validated here.
External controls, resource cleanup and production readiness require owner verification.

See [REPORTING.md](REPORTING.md) for the foundation runner and schema-2 contract.
PR1's Live-mode foundation is merged as #1534. PR2 adds the descendant-process
timeout/process-lifetime helper and failed-method classifier fixes on top of that
foundation; those fixes were not part of PR1. Descendants must terminate before
integrity checks and checkout-lock release. The preflight rejects a checkout without
the reporter/helper before building or reading credentials; it never fetches or
overlays PR code at runtime.

## Execution flow

1. Check `System.TeamProject == internal` with the dedicated project guard and
  `refs/heads/main`. Reject malformed manual filters;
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
the profile is not cloud-resource cleanup.

## Results and dashboard consumer contract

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
These are consumer requirements, not a claim that dashboard integration is complete.

## Project cutover: release to internal

This change targets the ADO project named `internal`; it does not change the Azure
tenant, subscription, test identity, scenario selection, schedule or report schema.
Changing YAML does not move an ADO pipeline definition or authorize its resources.
Signing and release-publishing pipelines remain in `release` with their existing guard.

Before enabling the destination pipeline, its owners must:

1. Create/configure the pipeline definition in `internal` against this repository,
  the same YAML path and trusted `main`. Preserve the pipeline name where possible;
  its definition ID and historical runs do not automatically move between projects.
2. Configure the same variable names on the destination pipeline's **Variables**
  screen as on the working source definition. No Library variable group is required.
  Values are not copied by creating the pipeline; enter them securely in ADO and
  keep the principal secret in Key Vault, not repository files or logs. Authorize
  the approved service connection in the destination project; a shared connection
  still needs destination permissions and checks, not only a matching name.
3. Verify checkout, approved agent-pool access and any required package-feed access
  for the destination build identity. Reapply restricted queue/edit/resource
  permissions, trusted-main Branch control and Exclusive lock before live execution.
4. After merge and separate authorization, validate a manual `main` run in `internal`:
  sign-in, one-shot execution, safe failure publication and final profile cleanup.
  The historical `release` run below is not evidence of this destination setup.
5. Disable the old live-reporting definition/schedule in `release` at cutover to
  prevent duplicate or rejected runs; keep historical reports. Do not remove shared
  credentials or connections until all other consumers have been reviewed.
6. Update dashboard/consumer configuration to select `internal` and the destination
  pipeline definition. Reports in the old project remain historical evidence.
  Dashboard code changes are maintained in its separate repository.

These are operational prerequisites, not actions performed by the repository change.
The runtime guard rejects `release`, `public` and other projects before build or
sign-in. Removing the Library dependency does not relax service-connection checks
or pipeline queue/edit permissions; only approved users may edit live variables.

## Internal resource setup

The owning team must configure and verify these controls outside PR-editable YAML:

- Authorize only this pipeline to use the approved connection. Configure the existing
  pipeline variables `LiveTestServiceConnectionName`,
  `LiveTestServicePrincipalKeyVaultName`, `LiveTestServicePrincipalSecretName`,
  `LiveTestServicePrincipalId`, `LiveTestTenantId` and `LiveTestSubscriptionId` references.
  Values stay in internal configuration; the principal secret remains in the vault.
  Protect any secret-valued pipeline variables and restrict variable editing. The
  fetched principal secret remains a secret, read-only runtime variable.
- Permit queue/edit operations only for authorized internal users. Add Branch control
  allowing trusted `main` revisions and an Exclusive lock on the credentialed resource.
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

This integration retires the old GitHub auto-record/PR workflow; legacy maintenance
scripts remain intact. Runner deregistration and access retirement are separate
internal controls, not effects of deleting a repository file.
Historical ADO validation run **382744** in `release` completed a credentialed schema-2 run: **23 selected
tests, 8 passed and 15 failed, exit 3**, with a safe report artifact. That demonstrates
the report path and preserves failing health; it does not prove all scenarios pass or
that production resource controls are verified. Production scheduling, permissions/Branch
control/Exclusive lock, runner deregistration, resource access retirement and cloud-resource
cleanup remain pending owner verification. Neither YAML, offline fixtures nor that run
closes the migration, the entire clarified requirement or issue #1357.

## Validation and ownership

`devops/scripts/ci/test_pipeline_input_safety.py` executes the actual YAML Bash against
local stubs. It checks source/filter guards, credential handling, one-shot live execution,
freshness, safe staging, failure publication, retry names and always-running cleanup.
Neither these fixtures nor the foundation's unit tests contact Azure.

Preserve the classifier and Windows process-lifetime contracts: xUnit's fixed failed-method
`RunInfo` notification is accepted only for an independently failed result, while
host/completion/counter errors remain execution errors. Windows teardown blocks new
members, validates membership and waits on retained process handles before releasing
the checkout lock; zero job accounting alone is insufficient.

Validate the combined target revision before rollout: build the solution with the pinned
.NET SDK, run the offline scenario suite explicitly in Playback, and run the Live-mode/catalog,
reporter, process-lifetime and pipeline-input safety fixtures. Check the plan-only preflight,
YAML wiring and Bash syntax. Record fresh results for that revision rather than treating
earlier source validation as target validation. Credentialed live execution requires
separate authorization; offline checks do not verify external controls or cloud cleanup.

Module attribution is not automatic squad assignment. The pipeline/resource owner and
failure triage process still need explicit team agreement. Scenario owners maintain their
recordings. `refresh_recordings.py` remains for separately authorized local maintenance,
but it is not invoked by this reporting pipeline.

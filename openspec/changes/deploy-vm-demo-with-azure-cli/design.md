## Context

See [proposal.md](proposal.md). Current customization can already be run behind an HTTP guard that permits qualified image reads and captures five resource PUTs without forwarding them. The strict live composer accepts this capture and returns parameterized Bicep, compiled ARM JSON, and actual parameters.

## Goals / Non-Goals

**Goals:** visibly separate planning/export from Azure deployment; preserve offline defaults, explicit subscription/cost gates, deadlines, redaction, and verified cleanup.

**Non-Goals:** an installed `az vm create` export option, generic topology support, changes to product routing, or another billable validation run.

## Decisions

1. Use a standalone .NET console host with real CLI binding and current Compute customization. Share the existing fail-closed planning handler with regression tests. Do not reference the scenario-test assembly or xUnit.
2. Let a Node live driver compile the captured inputs and invoke standard Azure CLI commands. Retain the PowerShell launcher's preflight and authorization gates. Print the redacted actual command, generated template paths, deployment command, and `az vm show --show-details` result.
3. Keep passwords/tokens in memory. Pass host inputs over stdin. Supply deployment parameters using Azure CLI's supported parameter-URI input, served once at an unguessable loopback URL and closed after deployment. Azure CLI's `_process_parameters` / `_urlretrieve` implementation reads URI bytes directly; do not assume unsupported `@-` input or write a secret parameter file. Bind only loopback, reject unexpected requests, and disable caching.
4. On Windows, invoke Azure CLI through a fixed, noninteractive PowerShell bridge whose argument array arrives as JSON on stdin. This avoids shell interpolation of paths/arguments. Bound child lifetimes and kill only the owned child tree on timeout.
5. Export before creating Azure resources. Check the unique group is absent, mark ownership immediately before its create attempt, and always attempt deletion after that point, including ambiguous create failures. Use an independent cleanup deadline, verify absence, and preserve both execution and cleanup errors in the report. Never delete a pre-existing group.
6. Report observed CLI invocations rather than claiming HTTP PUT counts that are no longer instrumented. Keep existing scenario tests as historical/regression evidence, not the live entry point.

## Risks / Trade-offs

- A live CLI failure may expose values in its error text -> redact known secrets before logging or persistence; reject sensitive output before writing artifacts.
- A loopback listener briefly holds live parameters -> random single-use route, local-only binding, no cache, bounded operation, and unconditional server shutdown.
- Real deployment behavior is not revalidated in this task -> exercise the complete lifecycle with offline fakes and the exporter with current customization; explicitly report no new provisioning.

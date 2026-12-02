## Context

The launcher delegates explicit live runs to a bounded one-VM scenario with unconditional owned-group cleanup. Its default runs only generation, and its presentation reads the final report after cleanup. See the proposal for the requested presentation change.

## Goals / Non-Goals

**Goals:** Explicit live runs print the actual redacted VM command, create a VM, present its response, and verify deletion before returning. Preserve offline default generation.

**Non-Goals:** Product command routing, additional VM topologies/options, different Azure regions/SKUs, dependency changes, or a fresh billable validation run.

## Decisions

1. Retain the existing default All generation-only route, explicit `-Live` switch and required subscription GUID. Individual generation stages and Reset stay local. The user's follow-up supersedes the earlier request for live-by-default execution.
2. The explicitly supplied subscription must still match the signed-in account. Retain all quota/SKU checks and existing live scope/authorization.
3. Print command and VM response inside the scenario before cleanup, using the same redacted argument array and VM object as the saved report. Reject credentials before writing presentation output. Enable detailed test-console output so presentation is visible; do not duplicate it from the final report.
4. Preserve cleanup in the existing finally block, independently bounded from deployment. Print cleanup progress and only accept a final Passed report with confirmed absence.
5. Test launcher routing, subscription validation, failures and environment restoration with process-local PowerShell command doubles, so tests cannot reach Azure. Keep the separately gated live test disabled during validation.

## Risks / Trade-offs

- Accidental provisioning -> regression-test the no-argument invocation and explicit live/subscription gates without cloud access.
- Console capture hides presentation -> validate visibility with the real filtered .NET test runner and use its detailed logger.
- Errors bypass cleanup -> retain the existing independent finally cleanup and propagate scenario/report failures.

## Migration Plan

Update the five-step guide's live presentation description without changing its commands or offline restart behavior. Leave prior live evidence and historical OpenSpec records unchanged.

## Verification Results

- `node --test eng-docs\bicep-create\demo.test.mjs`: **10 passed**. Process-local command doubles verified the offline default and individual generation stages never invoke Azure or the VM host; explicit live/subscription gates, output ordering, quota/subscription failures, failed cleanup reports, environment restoration, and existing reset safeguards passed.
- With `AZCLIPS_VM_BICEP_DEMO_AUTHORIZED` cleared, `dotnet test tests\Scenario.Tests\Scenario.Tests.csproj --no-restore --filter 'FullyQualifiedName~Scenario.Tests.VmBicepDemoScenarioTests' --logger 'console;verbosity=detailed' --verbosity quiet`: **5 passed, 1 live test skipped**. This built the changed scenario with pinned SDK `10.0.404`. The synthetic redacted command appeared in the real console before the test-completion messages; credential rejection left the output writer empty.
- Actual no-argument `.\eng-docs\bicep-create\demo.ps1`: **passed**, running only Schema/Mapping/Compose and ending with the offline completion message. It retained the qualified Public IP block and all four composed topology counts.
- PowerShell syntax, 36 documentation links/anchors, the five-step Description/Command/Output structure, explicit live flags and offline restart documentation, `openspec validate present-vm-demo-before-cleanup --strict`, and `git diff --check`: **passed**.

No Azure provisioning or account/resource operations were performed during validation. No changes were made to the read-only editor attachment, product routing, generated template contracts, pinned dependencies, or historical live evidence.

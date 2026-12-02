## Context

The completed POCs already generate Public IP resource types/bindings and five-resource VM compositions. Their original live VM comparison intentionally creates an API baseline before the template VM; that is inappropriate for a one-VM presentation. See the proposal for the requested demo and authorization.

## Goals / Non-Goals

**Goals:** Run reproducible explanation/command/result steps and finish with one real template-backed `vm create` through the selected scenario host.

**Non-Goals:** Product activation, a public execution-mode flag, arbitrary arguments/topologies, a production planning interface, BYOT parameter generation, preview/export features, or another API-baseline VM.

## Decisions

1. Reuse the pinned TypeSpec projection and VM composition generators. Write demo artifacts to an ignored output directory, never overwrite checked-in fixtures. Show the real generated schema, source-aware binding, parameterized Bicep, compiled inventory and dependency graph.
2. Provide a PowerShell demo entry point with individually runnable stages and a short engineering guide. The final script is a launcher for an explicitly selected scenario host executing the real AzClips command metadata/parser/engine; document that it is not the installed Azure CLI or a product backend flag.
3. Before deployment, run unchanged VM customization through a narrowly qualified in-memory planning handler. Forward only the selected Windows image metadata GETs. Collect qualified resource PUT inputs without transmitting them, provide only derivable planned identity/body data, and stop upon capturing the VM input before final output enrichment. Reject other mutations/reads. This is demo/test HTTP interception, not the general atomic-operation production seam discussed in the previous change.
4. Compile the captured plan using the existing source-qualified composer and strict official compiler. Send sensitive values only in memory through redirected stdin/stdout. Only parameterized Bicep, ARM without parameter values, and the final public resource report may be saved.
5. Reuse existing live authentication, deployment/LRO, final VM read and scope helpers with minimal accessibility changes. Keep the two-VM parity scenario and fixed-plan guards intact.
6. Require a separate demo authorization gate and exact fresh group-name pattern. Confirm group absence before planning/creation; allow one VM in the approved region/SKU/image, a 30-minute creation deadline and independent 15-minute owned-group cleanup. Never change roles or persistent login/profile configuration.

## Risks / Trade-offs

- The demo planner supports only the qualified all-new topology and derivable responses -> strict route/resource checks, no-mutation tests and explicit unsupported failures.
- A simulated planned response could accidentally be presented as a real VM -> stop at the final captured VM input; planning must emit no resource output, and only the deployed final GET supplies demo output.
- Secret values could reach artifacts or diagnostics -> keep password in memory, never save live parameter values, redact exception text and check report/source/template before writing.
- Allocation/quota or deployment failures can leave partial resources -> current read-only preflight, exact ownership checks, surfaced errors and independent cleanup/absence verification.
- Test-host invocation is less polished than product CLI -> label it honestly and retain familiar `vm create` command inputs inside the selected host rather than adding a production route for a presentation.

## Validation and Live Evidence

The commands below record their original run locations. The later
[demo reorganization](../organize-reset-bicep-create-demo/design.md) moved the presentation
and generated results; use the [current guide](../../../eng-docs/bicep-create/bicep-create-demo.md)
for executable commands and reset/restart.

The three offline stages each passed:

```powershell
.\toolkit\tools\typespec-bicep\demo.ps1 -Step Schema
.\toolkit\tools\typespec-bicep\demo.ps1 -Step Mapping
.\toolkit\tools\typespec-bicep\demo.ps1 -Step Compose
```

Observed outputs: 556 Public IP types, 43 binding records with seven eligible field mappings
plus the resource-name binding, two Public IP variants with zero compiler diagnostics,
five standalone VM templates, four composition cases and four all-new dependency edges.
The five regenerated VM binding hashes matched the qualified fixtures.

```powershell
node --test --test-concurrency=1 toolkit\tools\typespec-bicep\test\vm-composition.test.mjs toolkit\tools\typespec-bicep\test\compiler.test.mjs toolkit\tools\typespec-bicep\test\template.test.mjs toolkit\tools\typespec-bicep\test\package.test.mjs toolkit\tools\typespec-bicep\test\snapshot.test.mjs
```

Passed: 22 tests. After adding consumption of freshly generated bindings with qualified-hash
verification, the affected tests were rerun:

```powershell
node --test --test-concurrency=1 --test-name-pattern 'live capture compilation|altered bindings|captured null' toolkit\tools\typespec-bicep\test\vm-composition.test.mjs
```

Passed: three tests, including the new altered-binding-directory rejection case.

```powershell
dotnet build azclips.slnx --no-restore --verbosity quiet
$env:AZURE_TEST_MODE = 'Playback'
dotnet test tests\Scenario.Tests\Scenario.Tests.csproj --no-restore --no-build --filter 'FullyQualifiedName~VmBicepDemoScenarioTests|FullyQualifiedName~VmBicepCompositionTests|FullyQualifiedName~VmBicepLiveScenarioTests|FullyQualifiedName~VmCreateScenarioTests' --logger 'console;verbosity=minimal' --verbosity quiet
```

Build passed: zero errors, 16 unrelated existing warnings. Focused tests: 27 passed, two
explicitly gated live tests skipped. PowerShell AST syntax validation also passed.

The separately authorized one-VM run used:

```powershell
$subscription = az account show --query id --output tsv
.\toolkit\tools\typespec-bicep\demo.ps1 -Step Create -Live -SubscriptionId $subscription
```

Passed: one live test, zero skipped. UTC window: **2026-12-02 12:49:49 to 12:56:39**,
including cleanup. This is not a per-backend performance comparison.

- Current regional and Ddsv6-family quota each had 20 available cores. SKU restrictions were
  zonal only; the approved command requested no zone.
- Unchanged customization prepared five resource inputs using two real image metadata GETs
  and zero forwarded planning mutations.
- Fresh stage-3 bindings produced the deployment; one deployment PUT and zero direct
  Compute/Network resource PUTs were observed. No API-baseline VM was created.
- The Windows VM reached `Succeeded` / `VM running`; its complete public command output
  exactly matched its own subsequent detailed read. Private IP: `10.0.0.4`.
- Resolved image version: `20348.5773.261025`.
- Compiled ARM SHA-256: `20a9c58f0bbf6d809fdb54082de5e561879ead5881edf10369b4711813e3b475`.
- Cleanup deleted only `scenario-vm-bicep-demo-2fac5757ee08`. A separate Azure CLI
  `group exists` call independently returned `false`.
- The secret-safe report and parameterized Bicep/ARM are retained under ignored
  `artifacts\bicep-create-demo`; no live parameter file or HTTP recording was saved.

Documentation validation passed for 45 local Markdown links, including four heading anchors.
`openspec validate add-guided-bicep-create-demo --strict` and whitespace validation passed.

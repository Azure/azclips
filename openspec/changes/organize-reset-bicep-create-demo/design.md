## Context

The existing launchers assume they are beside the reusable generators, while the two guides share the same two-level depth below the repository root. See the proposal for motivation. Existing live artifacts are local evidence, not fixtures to overwrite or a reason to provision again.

## Goals / Non-Goals

**Goals:** One presentation folder, stable repository-relative commands, ignored colocated outputs, and repeatable local reset without altering the shared compiler/source cache.

**Non-Goals:** A general directory cleaner, deletion of custom output destinations, additional Azure provisioning, new Azure cleanup behavior, or moving shared generators and qualified test fixtures.

## Decisions

1. Use `eng-docs\bicep-create` for both documents and launchers. This keeps the docs discoverable through the engineering index and preserves their existing depth, avoiding unrelated changes to walkthrough source links.
2. Default outputs to `generated` under that folder, ignored by a local `.gitignore`. Resolve generator imports and the toolchain from the repository root rather than the caller's working directory.
3. Add `-Step Reset` as an early, local-only path. Permit deletion only of the exact reserved generated directory; reject custom output paths and `-Live`. Check the root and descendants for filesystem links before recursive deletion. A missing output folder is explicitly reported as already reset.
4. Keep `-OutputDirectory` overrides for generation, but never turn reset into arbitrary recursive deletion. Document the limitation rather than rely on a user-controlled ownership marker.
5. Test reset through the actual PowerShell launcher in isolated temporary layouts: remove nested generated results, preserve adjacent docs/toolchain content, allow repeated reset, reject unsafe paths and root/nested junctions.
6. Exercise the relocated default launcher offline, reset it, verify absence, and regenerate all three stages. Migrate the previous live evidence afterward so verification does not discard it. No Azure writes or renewed live qualification are authorized by this change.

## Risks / Trade-offs

- Wrong output deletion -> exact normalized destination check and link rejection before deletion; never delete the parent demo folder.
- Relocation breaks imports, commands or links -> update active references and execute the real generation stages from the new launcher.
- Reset removes useful reports -> document that generated results include live evidence; preserve the existing run during migration and require presenters to archive results before a future reset.
- Shared toolchain retains intermediate caches -> intentional: reset restarts presentation outputs, not tool installation or source qualification.

## Migration Plan

Move the two documents and launchers, update the index and active commands, regenerate outputs in the new location and preserve the previous secret-safe live report/templates there. Historical validation commands remain historical, with a pointer to the current guide.

## Verification

```powershell
node --test eng-docs\bicep-create\demo.test.mjs
```

Passed: four tests covering nested generated-file removal, preservation of adjacent documentation
and pinned source, repeated reset, unsafe destinations/live mode, and root/nested filesystem
links. The PowerShell AST syntax check passed.

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Reset
.\eng-docs\bicep-create\demo.ps1
.\eng-docs\bicep-create\demo.ps1 -Step Reset
.\eng-docs\bicep-create\demo.ps1
```

Passed after the presenter stopped concurrent demo commands. Both complete offline runs
generated the Public IP schema/mappings and VM compositions; the intervening reset was
independently checked to leave no generated directory.

The final output has 556 Public IP types, seven eligible field mappings, two Public IP variants
with zero compiler diagnostics, five standalone VM templates, four composition cases
(5/5/1/2 resources) and four all-new dependency edges. All five binding hashes match the frozen
qualified fixtures.

The existing live-plan compiler accepted the new `generated\vm` binding directory offline and
reproduced the exact generated five-resource ARM template without embedding its synthetic
password in Bicep.

```powershell
$env:AZURE_TEST_MODE = 'Playback'
$env:AZCLIPS_VM_BICEP_DEMO_AUTHORIZED = $null
$env:AZCLIPS_VM_BICEP_LIVE_AUTHORIZED = $null
dotnet test tests\Scenario.Tests\Scenario.Tests.csproj --no-restore --no-build --filter 'FullyQualifiedName~VmBicepDemoScenarioTests' --logger 'console;verbosity=minimal' --verbosity quiet
```

Passed: four tests, with the live test intentionally skipped (VSTest/xUnit v2, pinned SDK
10.0.404). No .NET code changed, so the existing build was reused.

The three prior live evidence files were moved byte-for-byte into the new generated directory.
Legacy offline outputs were removed only after every file matched its regenerated replacement
by SHA-256; the now-empty legacy parent was removed without recursive deletion. No Azure
provisioning or Azure CLI calls were needed for this change.

Final validation passed for 48 local Markdown links, including five heading anchors.
Both affected OpenSpec changes passed strict validation. Generated schema, composition and
live-report paths are ignored by Git; whitespace validation passed.

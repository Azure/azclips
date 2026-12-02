## Context

The VM generator already qualifies Public IP `2025-05-01` from the newer source checkout, but the demo's first two stages independently use the standalone March 2026 pilot. See the proposal for motivation. Existing VM source, bindings, standalone templates and four compositions provide frozen regression evidence.

## Goals / Non-Goals

**Goals:** A real staged dependency: schema/bindings -> standalone Public IP building block -> VM composition consuming that building block, without re-running Public IP conversion.

**Non-Goals:** A resource-template catalogue, separate Bicep modules/nested deployments, changes to the standalone pilot, automatic inference of customization policy, or fresh live provisioning.

## Decisions

1. Extract the existing VM schema/binding generation and template-writing routines into reusable functions. Preserve default generator callers and all qualified compiled outputs.
2. Use one `generated\resources` output directory for schemas, bindings, standalone templates and compositions. The live-demo launcher supplies that same binding directory to its unchanged qualified capture/compiler bridge.
3. Step 1 generates Public IP schema/bindings at the VM-workflow version. Step 2 binds normalized customization fields (including whole SKU objects) and compiles one standalone template. Names follow the existing resource-prefixed VM convention, not the standalone pilot's scalar-input convention.
4. Step 3 requires the step-2 block, verifies its bindings and standalone artifacts against existing qualified evidence, and skips Public IP schema/template regeneration. Generate only the remaining four resources; compose all five from the same verified bindings and normalized inputs. Record reused symbols in the report. Composition still emits one source with symbolic references, not pasted files or module references.
5. Missing or altered prerequisite bindings/templates fail before expensive generation rather than silently regenerate or trust a self-reported digest. Existing full-generation callers continue to generate all five resources.
6. Preserve previous secret-safe live report/templates during local output migration and verify reset/restart offline. Never call Azure or enable live authorization for this change.

## Risks / Trade-offs

- Apparent reuse without real continuity -> compare prerequisite hashes and timestamps before/after composition, reject missing/altered blocks, and compare composed artifacts with existing frozen outputs.
- Different binding granularity -> explicitly describe normalized-body bindings in the demo; retain the standalone pilot's individual-input proof and original evidence.
- Stale old outputs confuse presentation -> migrate only inspected demo-generated subdirectories after successful new generation, preserving existing live evidence.

## Migration Plan

Keep the concise five-step guide and command names. Update its output paths and explain the single versioned Public IP block. Add a current-demo note to the implementation guide without rewriting historical qualification evidence.

## Verification Results

- `node --test --test-concurrency=1 toolkit\tools\typespec-bicep\test\vm-composition.test.mjs toolkit\tools\typespec-bicep\test\template.test.mjs eng-docs\bicep-create\demo.test.mjs`: **20 passed**. Includes staged prerequisite validation, binding/template/input tampering, four VM topologies, standalone pilot templates, null preservation, live capture compilation, and reset safety.
- `node --test --test-concurrency=1 toolkit\tools\typespec-bicep\test\compiler.test.mjs toolkit\tools\typespec-bicep\test\reuse.test.mjs toolkit\tools\typespec-bicep\test\projected-create.test.mjs`: **20 passed**. Retains strict compiler diagnostics/executable identity, source correspondence, and earlier-version projection qualification.
- Real `demo.ps1 -Step Schema`, `-Step Mapping`, and `-Step Compose`: **passed**. Public IP uses 541 schema types, 519 correspondence records, four normalized field bindings plus structural name. All nine Public IP artifacts retained exact SHA-256, length, and modification timestamp after composition; `report.json` records `reusedResources: ["publicIp"]`.
- The existing three-argument `vm-composition.mjs` full-generation invocation: **passed** independently. Both staged and full outputs match all five frozen schema/binding hashes and all 36 frozen template/parameter files byte-for-byte, across four composed topologies and five standalone templates.
- `compileCapturedPlan` with the unified resource directory and synthetic normalized capture: **passed**, returning the exact qualified five-resource ARM template and parameters, four dependency edges, and a secure OS-profile parameter without credential literals in source. An initial verification-script capture used `resourceGroupName` rather than the contract's `resourceGroup`; correcting the synthetic harness resolved the failure without product changes.
- Actual `demo.ps1 -Step Reset`, repeated Reset, and default offline `demo.ps1` restart: **passed**, leaving 50 files in the single `generated\resources` directory and no obsolete `public-ip`/`vm` directories. No root live artifacts were present during this migration; the two existing historical session reports retained their hashes.
- PowerShell syntax parsing, 36 local documentation links/anchors, the five-step Description/Command/Output structure, `openspec validate unify-bicep-demo-resource-generation --strict`, and `git diff --check`: **passed**.

No Azure provisioning or account/resource operations were performed. The standalone March pilot, frozen fixtures, C# runtime, pinned dependencies, and normal product routing remain unchanged.

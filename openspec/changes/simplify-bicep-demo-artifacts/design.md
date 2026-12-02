## Context

The three offline stages write schemas/bindings, summaries/reports, Bicep/ARM templates and synthetic parameter exports. The mapping stage reads the source report for a schema hash, and reuse validation reads a parameter export. See the proposal for the requested cleanup.

## Goals / Non-Goals

**Goals:** Export only schema, binding and template files from the offline demo, keeping console explanations and qualification checks.

**Non-Goals:** Removing existing topology templates, changing product routing, relaxing compilation/hash checks, changing frozen fixtures, or removing the live result file required by the launcher.

## Decisions

1. Keep schema/mapping summaries and generation reports in memory for console presentation; stop writing their demo JSON files.
2. Verify schema hashes against frozen qualified resource metadata directly, rather than a self-reported digest in the removed generated report.
3. Give shared template/composition helpers one validation-artifact export option, defaulting to current behavior. The demo disables it. Parameter compilation still runs against an exact compiled-ARM copy in a temporary directory, removed in finally.
4. Reused blocks still require verified bindings, source and compiled template. Validate expected synthetic inputs against the frozen fixture; qualified full-generation mode also checks exported inputs as before.
5. Preserve live command/result/cleanup behavior and test fixtures. Remove only exact recognized obsolete offline files from the existing ignored demo output; do not reset or delete live evidence.

## Risks / Trade-offs

- Removing files breaks dependent checks -> replace report/parameter-file dependencies with existing frozen evidence and test missing/tampered cases.
- Temporary parameter validation leaves files after failure -> finally cleanup and focused failure coverage.
- Shared generator behavior changes -> keep exports enabled by default and compare its files against qualified fixtures.

## Migration Plan

Update the concise guide's output lists and implementation note. Validate fresh outputs in a separate local directory, then prune only inspected obsolete parameter/summary/report files from the existing demo directory while preserving its required files.

## Verification Results

- `node --test --test-concurrency=1 toolkit\tools\typespec-bicep\test\vm-composition.test.mjs toolkit\tools\typespec-bicep\test\template.test.mjs eng-docs\bicep-create\demo.test.mjs`: **28 passed**. Includes lean template output/reuse without parameter exports, rejection of invalid parameter types and altered schemas, byte-exact default exports, original topology/pilot checks and offline/live/reset safeguards.
- Real Schema, Mapping and Compose stages in an isolated output directory: **passed** with exact file counts **2 -> 4 -> 28**. Final output contains only five schemas, five binding files and nine Bicep/ARM template pairs; no reports, summaries or parameter exports.
- All four Public IP prerequisites retained exact hashes and timestamps through composition. All five schema/binding hashes and all 18 Bicep/ARM files match frozen qualified evidence.
- The unchanged live-plan bridge consumed the lean binding directory offline, returning the exact qualified ARM template and parameters with four dependency edges and no password literal in source.
- Independent default shared-generator execution: **passed**, retaining all **47** qualification files. All 36 template/parameter files and five schema/binding sets match frozen evidence; report resource/case metadata remains identical.
- 36 documentation links/anchors, five concise Description/Command/Output steps, retained required live result, `openspec validate simplify-bicep-demo-artifacts --strict`, and `git diff --check`: **passed**.
- The workspace generated directory was already absent when local pruning was attempted. Confirmed its absence without deleting or recreating workspace outputs; the next run uses the verified lean shape.

No Azure provisioning or account/resource operations were performed. The live result contract, frozen fixtures, pinned dependencies, existing topology templates and unrelated worktree changes remain unchanged.

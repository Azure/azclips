# Design

## Context

See proposal.md. Unsigned finalization assembles all shipping packages on Ubuntu; signed assembly already records the unsigned source build. PR validation builds merge commits. No Kusto destination is configured.

## Goals / Non-Goals

**Goals:** Identifiable byte measurements from existing packages, reusable exact-target baseline evidence, and PR validation summaries without release credentials or package rebuilds.

**Non-Goals:** Container image-layer metrics, filesystem allocation, runtime/customer telemetry, regression gates, and Kusto ingestion.

## Decisions

- Use a standalone .NET 10 archive metadata collector. Scan ZIP/NuGet and gzip TAR entries without extraction or executing package contents. Measure download bytes, expanded regular-file bytes, file count, and component/file breakdown. Symlinks and hardlinks contribute zero content bytes; nested package bundles retain a clearly documented single-layer expansion definition. Individual NuGet packages provide expanded module/extension measurements.
- Keep inventories outside publication candidates in `PackageSizesUnsigned` and `PackageSizesSigned` pipeline artifacts. Publish Markdown using Azure DevOps build summaries, visible through PR validation. Signed measurements retain both signing-run and original source-build identities.
- Use stable package identities (NuGet nuspec ID; CLI RID/profile; bundle kind), not version-bearing filenames, for comparison. Missing packages are additions/removals, not fabricated zero measurements. Compare only matching schema and unsigned state; reject duplicate identities.
- Resolve the PR merge commit's first parent as the exact target revision. Do not silently substitute latest main or the branch fork point. Query successful target-branch builds for a compatible unsigned report using the existing job token only during lookup. Ignore unavailable/expired candidates.
- If an inventory is missing but the exact target's `Final_Build_Distribution` artifact exists, download its shipping packages using the pipeline artifact task and measure them without modification. Preserve the original build's identity and target SDK pin, not the current PR identity. Only the measurement tool is compiled; no product packaging, target checkout, native matrix, or signing is invoked.
- If neither inventory nor existing distribution is available, publish an explicit `baseline-unavailable` comparison status and summary alongside current sizes. Do not rebuild, guess another revision, fabricate zero measurements, or block the PR solely because historical evidence is missing.
- Reports carry schema, measurement definition, target SDK pin, source commit, repository, pipeline/build IDs, branch, signing state, package SHA256, and signing provenance. JSON is ready for later ingestion but no Kusto dependency is introduced.

## Risks / Trade-offs

- [Historical archive download cost] -> Prefer existing inventories; otherwise download only shipping package patterns from one existing exact-target distribution.
- [Untrusted archive paths] -> Read metadata only, reject unsafe/duplicate entry paths, and escape Markdown text.
- [Different toolchains] -> Record each revision's SDK pin, while using the PR's collector to inspect existing archives without executing their contents.
- [Missing historical artifacts/API permission] -> Report baseline unavailability without rebuilding packages or producing a misleading comparison.
- [No remote CI execution from local validation] -> Exercise archive/comparison behavior and baseline orchestration with fixtures; validate shared YAML wiring and document live-pipeline verification.

## Migration Plan

Merge the shared templates/tool together. Existing alpha, beta, stable, and signing triggers remain unchanged. Reports become reusable as target-branch builds complete. Rollback removes the reporting templates without changing published packages.

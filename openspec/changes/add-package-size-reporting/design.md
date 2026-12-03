# Design

## Context

See proposal.md. Unsigned finalization assembles all shipping packages on Ubuntu; signed assembly already records the unsigned source build. PR validation builds merge commits. No Kusto destination is configured.

## Goals / Non-Goals

**Goals:** Identifiable byte measurements, native exact-target baseline builds, reusable baseline evidence, and PR validation summaries without release credentials.

**Non-Goals:** Container image-layer metrics, filesystem allocation, runtime/customer telemetry, regression gates, and Kusto ingestion.

## Decisions

- Use a standalone .NET 10 archive metadata collector. Scan ZIP/NuGet and gzip TAR entries without extraction or executing package contents. Measure download bytes, expanded regular-file bytes, file count, and component/file breakdown. Symlinks and hardlinks contribute zero content bytes; nested package bundles retain a clearly documented single-layer expansion definition. Individual NuGet packages provide expanded module/extension measurements.
- Keep inventories outside publication candidates in `PackageSizesUnsigned` and `PackageSizesSigned` pipeline artifacts. Publish Markdown using Azure DevOps build summaries, visible through PR validation. Signed measurements retain both signing-run and original source-build identities.
- Use stable package identities (NuGet nuspec ID; CLI RID/profile; bundle kind), not version-bearing filenames, for comparison. Missing packages are additions/removals, not fabricated zero measurements. Compare only matching schema and unsigned state; reject duplicate identities.
- Resolve the PR merge commit's first parent as the exact target revision. Do not silently substitute latest main or the branch fork point. Query successful target-branch builds for a compatible unsigned report using the existing job token only during lookup. Ignore unavailable/expired candidates and rebuild instead.
- When missing, build the target in detached worktrees using its own packaging scripts and pinned SDK, while running measurement/orchestration tools from the PR checkout. Build shared extension/PowerShell packages once, then native RID/profile CLI packages. Never queue signing, publish a release, or place credentials in baseline build subprocesses.
- Reports carry schema, measurement definition, target SDK pin, source commit, repository, pipeline/build IDs, branch, signing state, package SHA256, and signing provenance. JSON is ready for later ingestion but no Kusto dependency is introduced.

## Risks / Trade-offs

- [Baseline build cost] -> Reuse exact compatible reports and build only when needed. Native fallback has explicit timeouts.
- [Untrusted archive paths] -> Read metadata only, reject unsafe/duplicate entry paths, and escape Markdown text.
- [Different toolchains] -> Record SDK pins and use each revision's global.json; distinguish actual target changes from measurement schema changes.
- [Missing historical artifacts/API permission] -> Fall back to an unsigned baseline build, not a misleading comparison.
- [No remote CI execution from local validation] -> Exercise archive/comparison behavior and baseline orchestration with fixtures; validate shared YAML wiring and document live-pipeline verification.

## Migration Plan

Merge the shared templates/tool together. Existing alpha, beta, stable, and signing triggers remain unchanged. Reports become reusable as target-branch builds complete. Rollback removes the reporting templates without changing published packages.

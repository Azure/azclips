# Build Size Telemetry

Status: draft. Scope agreed; open questions at the end.

## Goal

Track how big azclips distributions are, on every PR and every `main` build, and surface changes the same way benchmarks do (see `benchmark-workflows.md`): an ADO build-summary table, one PR comment comparing with `main`, and a GitHub Pages dashboard fed by `main` builds.

## Metrics

Two metrics, in bytes, for every measured artifact:

| Metric | Meaning |
| --- | --- |
| `package_size` | Download size: the size of the shipped file (zip, tar.gz, nupkg/module archive, Docker image archive) |
| `disk_size` | Size on disk: the total size of the installed content (extracted archive, module folder, image layers' uncompressed content) |

Each is reported at two levels:

1. **Install totals**, for the **Full** and **Core** installs (Core = the repo's existing `Lean` archive; Full = the existing `Full` archive).
2. **Per-extension / assembly breakdown**, for `disk_size` (and `package_size` where it can be attributed, for example per-module PS packages). This shows which extension or shared assembly caused a change and allows comparing the Full and Core payloads.

## In scope

| Product | Artifacts |
| --- | --- |
| CLI, Windows | `azcli[-lean]-*-<rid>.zip` (x64, arm64) |
| CLI, Linux | Lean and Full archives for `linux-x64`, `linux-arm64`, `linux-musl-x64`, `linux-musl-arm64` |
| CLI, macOS | macOS archives (Lean and Full where produced) |
| PowerShell | `azps-cmdlets-*.tar.gz`, `artifacts/PSGallery/modules` (per module) |
Docker images (CLI and PowerShell, `build-docker.yml`) are deferred and will be specified separately. The JSON schema leaves room for them.

POC scope: started with Linux `linux-x64` Lean and Full; D9 extends it to every CLI archive.

Out of scope: signed-artifact sizes (a later follow-up could measure after ESRP signing), runtime memory, installed-size of third-party dependencies beyond attributing them to the assembly folder they ship in.

## Design

Mirrors the benchmark architecture so the existing GitHub workflows can be generalized.

```mermaid
flowchart LR
    Build[Build jobs<br/>Windows / Linux / macOS / PS] -->|Distribution_* artifacts| Collect[CollectBuildSize job<br/>measure_build_size.py]
    Pages[(gh-pages dev/bench/size)] -. baseline .-> Collect
    Collect -->|BuildSize_Results| Artifact[BuildSize_Results artifact + build summary]
    Artifact --> Comment[build-size-comment.yml]
    Artifact --> Publish[build-size-publish.yml]
    Comment --> PR[PR comment]
    Publish --> Pages
    Publish --> Deploy[deploy-dev-dashboards.yml]
```

### 1. Build jobs (ADO)

- Build jobs are unchanged: they already publish their archives as pipeline artifacts. Nothing is measured in the build jobs, so no Python is needed on Windows or macOS agents (see the decision log).
- Archives must be published in a way the collect job can find them. For Linux, the `Distribution_Linux_*` artifact holds the whole output directory (tarball, unpacked publish tree and more), so the script must pick out the `.tar.gz` explicitly and ignore the rest.
- Runs on every build that produces the artifact (no change-detection stage; the cost is a few seconds) in three pipelines:

| Pipeline | Trigger | Recorded as |
| --- | --- | --- |
| `azclips-alpha-build` | Pull requests | `BuildSize_Results` artifact, build summary and PR comment vs `main` |
| `azclips-beta-build` | Merges to `main` | Same artifact, plus a `dev/bench/size` dashboard entry (the baseline for PRs) |
| `azclips-stable-release` | Stable tag | Same artifact, plus a dashboard entry marked as a release (tagged with the version) |

### 2. Measure and collect (ADO)

- A `CollectBuildSize` job (Ubuntu pool, `succeededOrFailed()`) downloads the distribution artifacts and runs a new stdlib-only `devops/scripts/build_size/measure_build_size.py` over each archive. Measurement failures warn and never fail the build.
- The script takes an archive (`.zip`, `.tar.gz`, `.nupkg`) plus `--product`, `--variant` and `--rid`, and writes one JSON per archive, `schema: 1`: `{ product, variant (core|full), rid, package_size, disk_size, components: [{ name, kind (extension|core|dependency), disk_size, package_size? }] }`.
- `package_size` is the archive's file size. `disk_size` is the sum of member sizes read from archive metadata (`zipfile` / `tarfile`), without extracting. Components are grouped by the `Extensions/<name>/` folder; everything else is core/runtime. See the decision log for link and size rules.
- The job merges the JSON into `BuildSize_Results` (`reports/` plus a `metadata.json` in the same shape as benchmarks), compares with the baseline cloned from `gh-pages` `dev/bench/size` (same sparse clone and "no baseline" warning as `CollectBenchmarks`), and uploads `summary.md` to the build summary.

### 3. GitHub workflows

- `build-size-comment.yml`: copy of `benchmark-comment.yml` pointed at `BuildSize_Results`, with its own marker `<!-- build-size-results -->` so it does not collide with the benchmark comment.
- `build-size-publish.yml`: copy of `benchmark-publish.yml` that appends to `dev/bench/size/<product>/data.js` and dispatches `deploy-dev-dashboards.yml`.
- Preferred refactor: generalize `fetch_ado_benchmark_results.py`, the comment upsert and the gh-pages push-with-retry into shared pieces (parameterized by artifact name, marker and data directory) instead of copying them. Decision deferred to implementation.
- Same security model: no PR code runs in the workflows, the ADO run is verified via the API and only `GITHUB_TOKEN` is used.

### 4. Dashboard and comment

- gh-pages `dev/bench/size/{cli,ps,docker}/` with `data.js` in github-action-benchmark format (`unit: bytes`), one series per `<product> <rid> <variant> <metric>` and per-component series for the breakdown. `deploy-dev-dashboards.yml` must require the new landing pages.
- PR comment: totals table (Core and Full, `package_size` and `disk_size`, delta vs `main` in bytes and %), flagging growth over the threshold; per-extension breakdown collapsed per product like the benchmark comment. Growth never fails the build.

## Decision log

### D1. Same architecture as benchmarks (gh-pages, ADO measures, GitHub publishes)
- **Decision:** ADO produces the results artifact; GitHub workflows download it and publish the PR comment or the `gh-pages` entry.
- **Why:** The benchmark pipeline is proven. The GitHub workflows use only `GITHUB_TOKEN`, verify the run through the ADO API and never run PR code. Committing history to `gh-pages` is the default storage of `github-action-benchmark`, which the dashboards already use, and needs no new infrastructure.
- **Trade-offs accepted:** branch growth, push races (mitigated by the retry loop), and no querying or alerting. The benchmark data does not go to Kusto either, so there is no existing sink to reuse; one could be added later.
- **Release builds:** same approach. Risk: the `release` ADO project may block the anonymous artifact download (see open question 5b).

### D2. Measure in a single `CollectBuildSize` job, not in each build job
- **Decision:** build jobs stay unchanged; one Ubuntu job downloads the archives and measures them.
- **Why:** The repo has no Python setup step anywhere (`UsePythonVersion` is not used). Every `python3` call is a bash step on the Ubuntu pool, which relies on the system Python; the Alpine validation installs it with `apk`. The Windows and macOS jobs use PowerShell and bash only. Measuring on Ubuntu avoids adding and maintaining Python on those agents and mirrors `CollectBenchmarks`.
- **Trade-off accepted:** the collect job downloads each archive (about 160 MB per Linux tarball, larger artifacts overall). Alternative if this becomes too slow: add `UsePythonVersion@0` to the Windows and macOS jobs and measure in place.

### D3. One universal, stdlib-only Python script
- **Decision:** a single script for all platforms reads `.zip` / `.tar.gz` / `.nupkg` with `zipfile` and `tarfile`.
- **Why:** it works the same everywhere, needs no OS-specific tooling, matches the repo's Python scripts, and reads sizes from archive metadata without extracting.

### D4. Symlinks and hardlinks
- **Decision:** sum `size` over regular-file members only (`isreg()` for tar). Never extract or follow links. Symlinks count as 0 bytes, and hardlinks are counted once (the data lives in the first member, later entries are size-0 links). Reject path-traversal names defensively. Zip symlinks are stored as small files and counted as is.
- **Why:** this matches what an install actually puts on disk, avoids double counting and avoids resolving links outside the archive.

### D5. `disk_size` is apparent size
- **Decision:** `disk_size` is the sum of file byte lengths (what `ls -l` shows), not allocated blocks (what `du` shows).
- **Why:** it is deterministic from the archive and reproducible on any agent, so it is comparable across builds. Allocated size varies by filesystem, block or cluster size and compression (ext4, NTFS, APFS). For the Linux tree (666 to 687 files, about 405 MB), block rounding adds at most about 1 to 3 MB (under 1%), which does not justify the variability.
- **Document:** the metric excludes filesystem block overhead.

### D6. Measured baseline (beta build 383942 on `main`, `0e6a22c`, `linux-x64`)

| | Lean | Full |
| --- | --- | --- |
| `package_size` (tar.gz) | 162,652,888 | 163,287,196 |
| `disk_size` (publish tree) | 404,449,144 | 406,697,066 |

- The `Distribution_Linux_*` artifact is not the download size: ADO reports about 570 MB because it contains the tarball, the unpacked publish tree and more. The script must select the `.tar.gz` and `publish/cli/<rid>/` explicitly.
- Lean and Full differ by about 2 MB on disk and 0.6 MB compressed.
- The Agent extension is 310 MB (about 77% of `disk_size`), the root runtime is 92 MB, and every other built-in extension is under 2 MB. The per-extension breakdown will be dominated by the Agent, likely its native Copilot binary.

### D7. Deferred items
- Docker images are deferred and will be specified separately.
- PR (alpha) storage beyond the artifact and comment is TBC; a rolling average is under discussion with the team.

### D8. POC implementation decisions (review these)

Implemented on `thomas-temby/package-size-metrics`; Linux `linux-x64` Core (Lean) and Full only.

1. **New `BuildSize` stage, not part of the `Benchmark` stage.** It depends on `Init` + `BuildLinux` and runs alongside validation. Reason: it only needs the built archives, and benchmarks have their own build and fixed-hardware pool.
2. **`Finalize` does not depend on `BuildSize`.** Unlike `Benchmark`, a size problem must never block a release. Steps use `continueOnError: true`, so failures show as "succeeded with issues". Trade-off: a regression in the measurement can go unnoticed; revisit once it is stable.
3. **Download only `*.tar.gz`.** `DownloadPipelineArtifact@2` with `itemPattern` for `Distribution_Linux_Lean/**/*.tar.gz` and `Distribution_Linux_Full/**/*.tar.gz` avoids pulling the unpacked publish trees (about 570 MB per artifact versus the 160 MB tarball). The patterns name x64 explicitly, which is what limits the POC to x64.
4. **Archive discovery is by file name, not by artifact name.** The script matches `azcli[-lean]-<version>-<rid>.(tar.gz|zip)` (RIDs from `artifact_naming.config`). Adding arm64, musl, Windows or macOS means widening the download patterns only. The name regex requires one of the known RIDs so unrelated tarballs in the same artifact are ignored.
5. **Variant derived from the name** (`azcli-lean-` is Core, `azcli-` is Full), matching `build_linux_tarball.sh`.
6. **Reports are one JSON per archive** at `reports/<product>/<rid>/<variant>.json`, plus `metadata.json` (same shape idea as the benchmark one, without the benchmark-specific fields) and `summary.md`. The path layout is the contract the later compare and publish scripts will read.
7. **Extension component names drop the `Microsoft.Azure.Azclips.Extensions.` prefix** (for example `Compute`). Everything outside `Extensions/<name>/` is `(core runtime)`. The Agent extension is reported like any other extension.
8. **Build summary shows totals plus a Core-versus-Full table per RID.** Components missing from Core show `-`. Sizes display in MiB for readability; JSON stays in bytes.
9. **Script is warn-only.** Unreadable or unrecognised archives and missing inputs produce a pipeline warning (`##vso[task.logissue]`) and exit 0, consistent with D7's "never fail the build".
10. **Tests.** `devops/scripts/build_size/test_measure_build_size.py` (stdlib `unittest`, synthetic archives) covers sizes, symlinks, hardlinks, zip symlinks, unsafe paths, name handling and the end-to-end summary. It runs in `UnitTestsLinux` next to the benchmark script tests.
11. **No baseline comparison yet.** The POC records and displays sizes only. Comparison with `main`, the PR comment, the dashboard and the GitHub workflows are the next phase.
12. **Always on, in every pipeline that uses `build-unsigned-distribution.yml`** (alpha, beta and stable), with no parameter to disable it. Add a `run_build_size` boolean if a pipeline needs to opt out.

Validation performed:
- Unit tests pass locally (Python 3.12, installed via winget for this POC).
- Run against the real `linux-x64` tarballs from beta build 383942: the script reproduces the earlier measurements exactly (Lean 162,652,888 B download / 404,449,144 B on disk; Full 163,287,196 B / 406,697,066 B).
- YAML parses. The stage itself has not been run in ADO yet.

### D9. All CLI archives (extends D8)

The `BuildSize` stage now measures every CLI archive: Linux glibc and musl, Windows and macOS, x64 and arm64, Core and Full (16 archives).

1. **Patterns are `Distribution_*/**/azcli*.tar.gz` and `Distribution_*/**/azcli*.zip`.** The `azcli` prefix avoids downloading other archives that share the artifacts. This replaces D8.3's x64-only patterns.
2. **The stage depends on `Init`, `BuildLinux`, `BuildWindows` and `BuildMacOS`.** `Finalize` still does not depend on it (D8.2).
3. **No script change was needed.** The Windows `.zip` and macOS `.tar.gz` layouts parse, and extension attribution matches Linux. This answers open question 6 for these samples.
4. **PowerShell modules and Docker are still not measured.**

Cross-platform baseline (beta build 386542 on `main`, 0.1.10-beta.20261214.386542, measured locally with the script). MiB; Full adds about 0.6 MiB download and 2.2 MiB on disk everywhere.

| RID | Core download | Core disk | Full download | Full disk | Files (Core/Full) |
| --- | ---: | ---: | ---: | ---: | --- |
| macos-arm64 | 135.8 | 321.4 | 136.4 | 323.6 | 668 / 689 |
| win-arm64 | 145.6 | 337.7 | 146.3 | 339.9 | 669 / 690 |
| macos-x86_64 | 153.8 | 364.0 | 154.4 | 366.2 | 670 / 691 |
| linux-arm64 | 151.3 | 367.3 | 151.9 | 369.4 | 660 / 681 |
| linux-musl-arm64 | 151.2 | 366.9 | 151.8 | 369.1 | 660 / 681 |
| win-x64 | 138.8 | 354.8 | 139.4 | 356.9 | 667 / 688 |
| linux-x64 | 154.7 | 384.5 | 155.3 | 386.7 | 658 / 679 |
| linux-musl-x64 | 159.6 | 397.2 | 160.2 | 399.4 | 660 / 681 |

The core runtime is 86–93 MiB on every platform; the Agent extension (228–308 MiB on disk) accounts for the spread.

### D10. GitHub Actions own all GitHub writes

ADO only reads `gh-pages` and publishes `BuildSize_Results`. The PR comment and the `gh-pages` publish are GitHub Actions workflows that run when the Azure Pipelines check suite completes, the same as benchmarks. No ADO pipeline posts PR comments or pushes `gh-pages`. Only the release-project pipelines hold a GitHub PAT (from Key Vault), and a PAT must not be added to public-project pipelines such as alpha and beta.

### D11. Baseline is main's latest published entry in `dev/bench/size/data.js`

`build-size-publish.yml` runs on the `azclips-beta-build` check suite for `main` and appends one entry per commit to `dev/bench/size/data.js` on `gh-pages`, in the benchmark dashboards' format with sizes in bytes (`customSmallerIsBetter`). Series: `Download size` and `Size on disk` (one bench per `Core|Full <rid>`) and `Component size on disk` (one bench per `Core|Full <rid> / <component>`). `build-size-comment.yml` reads the latest entry as the baseline. A rolling average is still open, and the dashboard page is not built yet.

### D12. Releases are linked to commits in `dev/bench/size/releases.js`

`build-size-releases.yml` runs on GitHub release events and rewrites `releases.js` with every non-draft release's tag, the commit the tag points to, and its commit and publish times. The dashboard marks each release on the charts at the build of that exact commit, or at the latest earlier build when that commit has no size entry (beta builds on `main` are batched), and lists the releases with links. Release builds themselves are not measured yet (see the open questions).

## Open questions

1. **Growth threshold.** Benchmarks flag more than 15% slower. Size needs a tighter default (proposal: flag a total growing more than 1% or 1 MB, and any single component more than 5%). Confirm.
2. **Docker.** Deferred; to be specified separately.
3. **macOS and Core/Lean availability.** Confirm which platforms actually produce both variants.
4. **Baseline for new series.** First `main` publish seeds the dashboard; until then the comment shows "no baseline".
5. **PR storage.** TBC with the team. PR (alpha) sizes are an artifact, build summary and comment only for now; a rolling average or stored PR series is under discussion.
5b. **Release publishing.** Decided: same approach as benchmarks. The release pipeline measures in-run and publishes `BuildSize_Results`; a GitHub workflow fetches and publishes it to `gh-pages`. Risk to verify during implementation: the `release` ADO project may not allow the anonymous artifact download that `fetch_ado_benchmark_results.py` uses. Fallbacks if so: the release pipeline pushes the entry itself (using `steps/get-github-pat-token.yml`), or the artifact is mirrored somewhere the workflow can read.
6. **Per-extension attribution.** Confirm the archive layout makes extension folders identifiable (verify against `package_az_modules.ps1` and the Linux/Windows packaging scripts before implementation).

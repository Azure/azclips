# Azclips Benchmark Suite

Performance benchmarking for Azclips CLI/PowerShell engine, comparing execution time across CLI and PowerShell products.

## Quick Start

### Prerequisites

Benchmarks execute the **Release** build artifacts (CLI host, extensions, and PowerShell module DLLs), so build in Release first:

```bash
# Build the solution in Release (produces artifacts/Release/...)
dotnet build azclips.slnx -c Release

# Stage PS module manifests into artifacts/Release/PS/ (required for PS benchmarks)
./build/Set-ModuleConfiguration.ps1 -c Release
```

### Run Benchmarks

```bash
# Run all benchmarks (CLI + PS) - saves results and charts locally
dotnet run --project tests/Benchmark/Benchmark.csproj

# Compatibility flag: results are always saved locally
dotnet run --project tests/Benchmark/Benchmark.csproj -- --local

# Run a specific product only (CLI or PS)
dotnet run --project tests/Benchmark/Benchmark.csproj -- --product CLI
dotnet run --project tests/Benchmark/Benchmark.csproj -- --product PS

# Combine options
dotnet run --project tests/Benchmark/Benchmark.csproj -- --local --product CLI

# CI mode (writes to a stable artifacts path)
dotnet run --project tests/Benchmark/Benchmark.csproj -- --ci --product CLI
```

> **Charts — run all products for the comparison.** The local grouped-bar chart
> (`benchmark-comparison-*.html`) plots CLI vs PowerShell side by side, so populate
> both series by running all products (the default):
>
> ```bash
> # Both series populated (recommended for the comparison chart):
> dotnet run --project tests/Benchmark/Benchmark.csproj -- --local --product ALL
>
> # Scope to one extension while keeping the CLI-vs-PS comparison:
> dotnet run --project tests/Benchmark/Benchmark.csproj -- --local --product ALL --extension Compute
> ```
>
> Running a single product (`--product CLI` or `--product PS`) leaves the other series
> as zero-height bars — handy for a quick single-product check, not for comparison.

### Output

Results are saved to `artifacts/Benchmark/<timestamp>/` (or `artifacts/Benchmark/ci/<PRODUCT>/` in `--ci` mode):
- `benchmark-comparison-*.html` - Grouped bar chart (Chart.js)
- `benchmark-details-*.html` - Detailed breakdown
- `benchmark-summary-*.json` - JSON data for programmatic use
- `results/` - BenchmarkDotNet's own exports (full JSON + GitHub-flavored Markdown)
- `telemetry/<PRODUCT>.<Class>.<Method>.jsonl` - 100 sampled CLI traces per benchmark method (one span per line)

When `--sidecar-out` is passed (CI does this; a plain local run does not), aggregated span trees are written as `<sidecar-out>/<EXT|LOCAL>/<PRODUCT>/<Benchmark>.json` and uploaded as the `benchmark-trace-sidecars` workflow artifact.

---

## Architecture

### Technology Stack

- **[BenchmarkDotNet](https://benchmarkdotnet.org/)** - .NET micro-benchmarking framework
- **Local HTML/JSON artifacts** - Charts and summaries for performance analysis

### Test Configuration

Configured via BenchmarkDotNet attributes on `CLIBenchmarkBase` / `PSBenchmarkBase`:

| Setting | Value | Attribute |
|---------|-------|-----------|
| Invocations per iteration | 1 (unroll factor 1) | `[InvocationCount(1, 1)]` |
| Warmup iterations | 5,000 | `[WarmupCount(5000)]` |
| Measurement iterations | 5,000 | `[IterationCount(5000)]` |
| Outlier handling | Remove all | `[Outliers(OutlierMode.RemoveAll)]` |
| Memory diagnostics | Enabled (allocations tracked) | `[MemoryDiagnoser]` |

Each iteration runs the benchmark method exactly once (`[InvocationCount(1, 1)]`); 5,000 warmup and 5,000 measurement iterations are collected per benchmark. The two products are configured to measure the same thing — the warm, in-process per-command pipeline — excluding the cost of standing up their respective execution environments (process launch is excluded by running in-process; extension/module loading is excluded from the measured region on both sides). Per-iteration setup keeps every run isolated:

- `[GlobalSetup]` (once per class): discovers the repo root; for CLI it also stages the required extensions into a benchmark-scoped `artifacts/Benchmark/home/extensions` layout; for PS it stages the module manifest closure under `artifacts/Benchmark/PS`.
- `[IterationSetup]` (before each run): re-registers stub HTTP/auth services; for CLI it also re-registers the extension loaders + registry store pointed at the staged home, and swaps telemetry back to the production `TelemetryService` with the exporter aimed at this iteration's warmup/measured directory; for PS it creates and opens a fresh runspace and imports the module (both excluded from the measurement, so only the cmdlet invocation is measured).
- `[IterationCleanup]` (after each run): disposes the DI container (which clears all registrations); for PS it also closes and disposes the runspace created in setup.
- `[GlobalCleanup]` (once per class): removes the staged extensions home (best-effort); for CLI it also samples the measured traces down to 100 and deletes the raw trace files.

### Product Implementations

| Product | Implementation | Measures |
|---------|----------------|----------|
| CLI | In-process `Core.Cli.Program.Main(args)` | Warm CLI command pipeline (extension loaded once into a process-wide ALC) |
| PS | Cmdlet invocation on a runspace + module imported in `[IterationSetup]` (PowerShell SDK) | Warm cmdlet execution (runspace creation + module import excluded) |

HTTP is short-circuited by `StubHttpTerminateHandler` (`tests/Benchmark/Stubs/`), which answers every request from the running benchmark's fixture (see [Benchmark Fixtures](#benchmark-fixtures)) and adds `Retry-After: 0`, so benchmarks measure the local CLI/PS pipeline only, never call Azure, and long-running operations complete without real polling. A request with no fixture entry fails the benchmark.

---

## Project Structure

```
tests/Benchmark/
├── Program.cs                  # Entry point: arg parsing, BDN config, exit-code aggregation
├── BenchmarkBase.cs            # Shared setup: repo root, stub DI registration, cleanup
├── BenchmarkEventListener.cs   # BenchmarkEventPublisher: no-op IEventPublisher stub
├── BenchmarkExtensionAttribute.cs  # [BenchmarkExtension("Name")] discovery marker
├── ChartGenerator.cs           # HTML/JSON chart generation
├── Fixtures/
│   ├── MsalCache.seed.json                     # Seeded MSAL token cache
│   ├── compute/                                # One folder per [BenchmarkExtension], camelCased
│   │   ├── createVirtualMachine.json           # One HTTP stub fixture per benchmark method
│   │   ├── getVirtualMachine.json
│   │   └── listVirtualMachines.json
│   └── keyVault/
│       ├── createCertificate.json
│       ├── getCertificate.json
│       ├── getSecret.json
│       ├── listCertificates.json
│       ├── listSecrets.json
│       └── setSecret.json
├── Stubs/
│   ├── BenchmarkFixture.cs                     # Loads a fixture by convention, matches requests
│   └── StubHttpTerminateHandler.cs             # Answers HTTP from the benchmark's fixture
├── CLI/
│   ├── CLIBenchmarkBase.cs                       # BDN attributes, extension staging + DI overrides
│   ├── BenchmarkAssemblyConfigurationService.cs  # Points extension loaders at the staged home
│   ├── ResourceGroupBenchmarks.cs                # CLI: List / Create / Get RG  [Resources]
│   ├── UserAssignedIdentityBenchmarks.cs         # CLI: List / Create / Get / Update / Delete UAI [ManagedServiceIdentity]
│   └── VirtualMachineBenchmarks.cs               # CLI: List / Create / Get VM  [Compute]
└── PS/
    ├── PSBenchmarkBase.cs                         # BDN attributes, runspace + module-import helper
    ├── ResourceGroupBenchmarks.cs                # PS: List / Create / Get RG   [Resources]
    ├── UserAssignedIdentityBenchmarks.cs         # PS: List / Create / Get / Update / Delete UAI [ManagedServiceIdentity]
    └── VirtualMachineBenchmarks.cs               # PS: List / Create / Get VM   [Compute]
```

---

## Command Line Options

| Option | Description | Example |
|--------|-------------|---------|
| `--local`, `-l` | Compatibility flags with no effect; results are always local artifacts | `-- --local` |
| `--product <name>` | Run a specific product only (`CLI`, `PS`, or `ALL`) | `-- --product CLI` |
| `--ci` | CI mode: writes to a stable `artifacts/Benchmark/ci/<EXTENSION>/<PRODUCT>/` path | `-- --ci --product CLI` |
| `--extension <name>` | Run a specific extension only (for example `Compute`, `ManagedServiceIdentity`, `Resources`, or `ALL`) | `-- --extension Compute` |
| `--list` | Print the discovered benchmark classes (extension / product / name) and exit | `-- --list` |

---

## Current Test Scenarios

Azure Resource Group operations, run against stubbed HTTP (no real Azure calls):

These benchmarks are not yet migrated to per-benchmark fixtures (see [Benchmark Fixtures](#benchmark-fixtures)) and currently fail at setup.

| Operation | CLI command | PowerShell cmdlet | Conceptual REST call |
|-----------|-------------|-------------------|----------------------|
| List | `group list` | `Get-AzResourceGroup` | `GET /subscriptions/{id}/resourcegroups` |
| Create | `group create` | `New-AzResourceGroup` | `PUT /subscriptions/{id}/resourcegroups/{name}` |
| Get | `group show` | `Get-AzResourceGroup -Name` | `GET /subscriptions/{id}/resourcegroups/{name}` |

### Compute (Virtual Machine)

Azure Virtual Machine operations, run against their benchmark fixtures (no real Azure calls):

| Operation | CLI command | PowerShell cmdlet | Notes |
|-----------|-------------|-------------------|-------|
| List | `vm list` | `Get-AzVM` (by resource group) | GET, non-LRO |
| Create | `vm create` | `New-AzVM` | Orchestrated: VNet -> NSG -> public IP -> NIC -> VM (LRO) |
| Get | `vm show` | `Get-AzVM -Name` | GET, non-LRO |

Create is a long-running operation; the stub handler returns `Retry-After: 0` and the
benchmark's fixture supplies a minimally-shaped virtual-network body so the orchestrated create completes without
real polling. See [Benchmark Fixtures](#benchmark-fixtures).

### ManagedServiceIdentity (User-Assigned Managed Identity)

Azure user-assigned managed identity operations, run against stubbed HTTP (no real Azure calls):

These benchmarks are not yet migrated to per-benchmark fixtures (see [Benchmark Fixtures](#benchmark-fixtures)) and currently fail at setup.

| Operation | CLI command | PowerShell cmdlet | Notes |
|-----------|-------------|-------------------|-------|
| List | `identity list` | `Get-AzUserAssignedIdentity` (by resource group) | GET, non-LRO |
| Create | `identity create` | `New-AzUserAssignedIdentity` | PUT, includes tags, isolation scope, and resource restrictions |
| Get | `identity show` | `Get-AzUserAssignedIdentity -Name` | GET, non-LRO |
| Update | `identity update` | `Update-AzUserAssignedIdentity` | PATCH, updates tags and isolation scope |
| Delete | `identity delete` | `Remove-AzUserAssignedIdentity` | DELETE, confirms remove path overhead |

---

## Telemetry & Feedback Loop

```
Benchmark Runner ──▶ Local HTML/JSON artifacts ──▶ Analysis ──▶ New Test Cases
       ▲                                                              │
       └──────────────────────────────────────────────────────────────┘
```

Every run writes aggregated benchmark results to local HTML/JSON artifacts. Command-level
telemetry is stubbed out for PS benchmarks (`StubTelemetryService`), but CLI benchmarks emit
real spans to `artifacts/Benchmark/<timestamp>/telemetry/` so a slow benchmark can be broken
down by phase locally. Benchmark summaries and sampled trace files are never uploaded.
Analyze them to spot bottlenecks → add new benchmark cases → validate fixes.

---

## Comparing traces against main

CI aggregates each benchmark's sampled spans into one averaged span tree and publishes
`main`'s trees under `dev/bench/traces/<EXT>/<PRODUCT>/<Benchmark>.json`. A
pull-request run reads them back and renders `main` and the PR as two trees side by side
in the workflow **job summary**, with a per-span `Δ%` between them. The comparison lives
only in the job summary — a block is wide enough to need horizontal scrolling in a PR
comment, so no trace comment is posted. Open the workflow run to read it.

**Bars are not comparable across the gutter.** Each side's `%ROOT` and bar are scaled to
that side's own root, exactly as a standalone tree is. When the roots differ, an
unchanged span draws a different bar on each side. Compare using the `AVG` and `Δ%`
columns; read each bar as a within-tree proportion only.

The bar is `#` characters, one per completed 5% of the root (20 cells), truncated rather
than rounded — so 24% draws four cells, 26% draws five, and anything under 5% draws none
and is read from its `%ROOT` number. The cell count is derived from the *printed*
percentage, so `cells = %ROOT × 20 ÷ 100` always holds and the bar can be read off the
number beside it. It uses ASCII rather than block elements (`█`, `▏`…) because those are
Unicode East Asian Width *Ambiguous*: a browser that font-falls-back on them renders them
at a width that is not the monospace cell, and since a row's block count varies from 0 to
20, the columns after the bar drift and the two trees stop lining up.

A span present on only one side renders a blank row on the absent side and `n/a` in
`Δ%` — it was added, removed, or renamed rather than made slower, and any real cost
change still shows in its parent's `Δ%`.

Baselines refresh only from the main pushes the path filter selects, so each extension's
baseline sits at its own commit. The header states which: `main @ abc1234 · 13 days ago`.
A shared change (`src/Core`, `tests/Common`, the benchmark base classes) re-runs every
extension and realigns them all.

To compare two local runs without CI:

```bash
git switch main
dotnet run --project tests/Benchmark/Benchmark.csproj -- --local --extension Resources
python3 .github/scripts/aggregate-benchmark-traces.py \
  --input artifacts/Benchmark/<timestamp> --sidecar-out ./main-traces

git switch my-branch
dotnet run --project tests/Benchmark/Benchmark.csproj -- --local --extension Resources
python3 .github/scripts/aggregate-benchmark-traces.py \
  --input artifacts/Benchmark/<timestamp> --baseline ./main-traces
```

Local runs write telemetry under `artifacts/Benchmark/<timestamp>/telemetry/` with no extension segment (just `<PRODUCT>.<Class>.<Method>.jsonl`). When aggregating, both the `--sidecar-out` and `--baseline` paths use `LOCAL/<PRODUCT>/<Benchmark>.json`, so a `./main-traces` baseline from one local run matches the sidecar path computed from another. The product is extracted from the stem's first segment, so CLI and PS benchmarks land in separate directories.

Omitting `--baseline` renders the single-tree view.

---

## Benchmark Fixtures

Each benchmark method has one fixture holding every HTTP response it needs to run end to end.
The CLI and PS classes for an extension share it.

```
tests/Benchmark/Fixtures/<extension>/<method>.json   # e.g. keyVault/setSecret.json, compute/createVirtualMachine.json
```

`<extension>` is the `[BenchmarkExtension]` name and `<method>` the benchmark method name, both
camelCased. The file maps `"METHOD /path[?query]"` to a minimal response body:

```json
{
  "GET /secrets?maxresults=1": { "value": [ ... ], "nextLink": "https://bench-vault.vault.azure.net/secrets?api-version=2025-07-01&skiptoken=benchmark-next" },
  "GET /secrets?skiptoken=benchmark-next": { "value": [ ... ] }
}
```

- Host and `api-version` are ignored; other query parameters must match exactly, in any order. Paths are case-insensitive.
- ARM keys are short: everything before the first `/providers` is dropped (`GET /Microsoft.Network/virtualNetworks/bench-vnet`); other ARM paths drop `/subscriptions/{sub}` (`GET /resourcegroups/bench-rg`).
- A pure processor benchmark has entries for one endpoint; an orchestrator benchmark has an entry for every call it makes.
- Keep bodies to the properties the command reads.
- A missing fixture fails benchmark setup; an unmatched request fails the benchmark with the missing key, so a new fixture is built by running the benchmark and adding each reported key.
- `tests/Benchmark.Tests` checks that every benchmark method of a migrated extension has a loadable fixture; add the extension to `EveryBenchmarkMethodHasALoadableFixture` when migrating it.

---

## Adding a New Extension

1. Add `CLI/<Resource>Benchmarks.cs` and `PS/<Resource>Benchmarks.cs`, each tagged
   `[BenchmarkExtension("<Name>")]`. Use a single, title-cased `<Name>` (e.g. `Compute`,
   `Accounts`) — it becomes the dashboard title (`Azclips <Name> CLI Benchmarks`).
   `RequiredExtensions` (CLI) and `ModuleName` (PS) are derived from the attribute, so
   there is nothing else to wire up on the class.
2. Keep the product source under `src/Extensions/<Name>/` (and/or `src/PS/<Name>/`) —
   the standard folder convention CI uses to detect which extension changed.
3. Add `tests/Benchmark/Fixtures/<extension>/<method>.json` for every benchmark method
   and add the extension to `EveryBenchmarkMethodHasALoadableFixture` in
   `tests/Benchmark.Tests/BenchmarkFixtureTests.cs` (see [Benchmark Fixtures](#benchmark-fixtures)).

That's it — **no workflow or `Program.cs` edits are required.** The extension universe,
the CI run matrix, per-extension change detection, the publish dashboards, and the
fork-PR comment are all derived at runtime from the `[BenchmarkExtension]` attribute
(see `.github/scripts/detect-benchmark-changes.sh`). Changes to shared code
(`src/Core`, benchmark base classes, the workflow, the detection script, …) re-run
every extension; a change confined to one extension's source or benchmark class runs
only that extension.

## Key Vault Coverage

The KeyVault CLI and PowerShell suites each exercise secret set/get/list and certificate
create/get/list. Lists traverse two synthetic pages, and certificate creation follows an
in-progress response through one pending-operation read. HTTP is stubbed; the real MSAL
service reads an isolated synthetic cache seeded for `https://vault.azure.net/.default`.
Other suites retain their existing ARM cache scope.

These are command-execution microbenchmarks, not live-service or certificate-cryptography
benchmarks. Certificate bytes in the response fixture are synthetic serialization data,
not an import/download fixture. PEM/PFX import and public export behavior are covered by
the KeyVault unit and scenario tests. Existing sample counts and regression thresholds
are unchanged. Shared ExtensionRuntime, authentication-fixture and telemetry changes
select all benchmark suites in CI.

---

## See Also

- [Grafana Dashboard](https://ms.portal.azure.com#view/Microsoft_Azure_PinToGrafana/AzureGrafana.ReactView/GalleryType/azure%20monitor/ConfigurationId/%2Fsubscriptions%2F9e223dbe-3399-4e19-88eb-0975f02ac87f%2FresourceGroups%2Fnori-app-insights%2Fproviders%2FMicrosoft.Dashboard%2Fdashboards%2Fnori-grafana-0203) - Live performance dashboard

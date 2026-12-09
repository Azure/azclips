# Azclips benchmarks

This project contains performance benchmarks for Azure CLI and PowerShell commands. The goal of the project is to provide a repeatable, automated way to measure performance changes in the CLI and PowerShell commands, and to provide a historical record of performance over time.

## How to run benchmarks
### Run in PR / CI

The simplest (but slow) way to run benchmarks is to submit a pull request targeting `main`. CI will detect which extensions are affected by the PR, and run the benchmarks for those extensions.

Once complete, a summary of the results will be posted in the PR.

### Run locally

```bash
dotnet build azclips.slnx -c Release

# Command execution: both CLI and PowerShell, one extension
dotnet run -c Release --project tests\Benchmark\Benchmark.csproj -- --extension Resources

# Command execution: all extensions, both products
dotnet run -c Release --project tests\Benchmark\Benchmark.csproj

# Process startup: a separate suite, not included above
dotnet run -c Release --project tests\Benchmark\Benchmark.csproj -- --product STARTUP
```


By default, each extension runs for 10,000 iterations to minimise noise between successive runs. As a result, the full benchmark suite takes hours to complete locally. You can cut this time significantly by using the options below to run fewer benchmarks, profiles or scenarios.

#### Benchmark options
| Option | Purpose |
| --- | --- |
| `--extension <name>` | Select an extension, such as `Resources`, `Compute`, `ManagedServiceIdentity`, or `KeyVault`; defaults to all |
| `--product CLI\|PS\|ALL` | Select command benchmarks; defaults to `ALL` |
| `--product STARTUP` | Select process-startup benchmarks instead; the extension filter does not apply |
| `--list` | List matching benchmark classes without running them |
| `--ci` | Use a stable output path instead of a timestamp |


## What is measured?

The Azclips benchmarks measure the client-side overhead of running an `az` command.

Anything the client doesn't control adds noise to the results. That includes network latency, service response times and authentication. The benchmark suite removes these parts to make runs more comparable but does not guarantee identical results: local file I/O, garbage collection, OS scheduling and machine load still affect timings.

### How variability is removed
Variability is controlled by mocking and stubbing out various parts of the system to ensure that they produce consistent results.

Each controlled dependency is listed below:
1. Seeded authentication token service
    - Before measurement, the access token cache is seeded with a valid token. This keeps token-service network latency and mid-run reauthentication out of the results.
2. Stubbed HTTP handler
    - `StubHttpTerminateHandler` is placed as the last step in the HTTP pipeline and returns early to prevent ARM requests from being made. This allows the run time to continue and isolates any variability in waiting for a network response.
3. Warm process
    - All measured iterations run in the same process, so the JIT, static caches and extension load context (ALC) cache stay warm. This keeps cold-start costs out of the results.
4. Seeded profile store
    - Before each iteration, the profile store is reset to a single seeded profile. This keeps profile changes made by one iteration out of the next.
5. Isolated extension home
    - The extension under test is staged into a private extensions folder. This keeps the developer's installed extensions out of routing and loading.
6. Local-only telemetry
    - Only local trace handling is measured. Remote export is not, since the command never waits on it: the CLI uploads from a separate process and PowerShell exports fire-and-forget. This keeps telemetry network traffic out of the results.


| Suite | Measured region | Excluded |
| --- | --- | --- |
| CLI commands | Warm, in-process command pipeline, including cached authentication, profile reads, and telemetry instrumentation | Process launch and fixture/extension staging; extension assemblies remain cached in the process |
| PowerShell commands | Cmdlet invocation, including cached authentication, profile reads, and telemetry instrumentation | Process launch, runspace creation, and module import |
| Startup | A fresh `az` or `pwsh` process through command resolution, including PowerShell module import | Command execution and Azure operations |
## Results and dashboards

- Extension Benchmark History: [CLI](https://azure.github.io/azclips/dev/bench/cli/) and
  [PowerShell](https://azure.github.io/azclips/dev/bench/ps/).
- Startup Benchmark History: [CLI](https://azure.github.io/azclips/dev/bench/startup-cli/) and
  [PowerShell](https://azure.github.io/azclips/dev/bench/startup-ps/).

## Engineering guides

- [How benchmarks work](../../eng-docs/spec/benchmark-workflows.md): measurement setup,
  isolation, CI selection, publishing, and trace analysis.
- [How to author a benchmark](../../eng-docs/howto/add-benchmark.md): paired command cases, fixtures,
  discovery, and verification.

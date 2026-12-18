# How to Run Benchmarks Locally

This guide shows how to run the Azclips benchmarks on your own machine with
`tools\Perf\perf.ps1`. Use it to observe how a CLI command or PowerShell cmdlet
performs, check how an extension change affects performance, or compare your
working tree against `main` before you open a pull request.

To understand what is measured during a benchmark, refer to [What is measured?](../../tests/Benchmark/README.md#what-is-measured) 

## 1. Run a benchmark

From the repository root, run:

```powershell
.\tools\Perf\perf.ps1 run <name>
```

`run` builds the solution in Release, runs the selected benchmarks, and saves the
results as a run called `<name>`. By default it benchmarks your working tree,
including uncommitted changes.

Some common benchmark scenarios:

```powershell
# One benchmark: a quick check of a single command
.\tools\Perf\perf.ps1 run baseline -Platform CLI -Extension Resources -Benchmark ListResourceGroups

# One extension: CLI only
.\tools\Perf\perf.ps1 run baseline -Platform CLI -Extension Compute

# Baseline: the latest origin/main, built in a temporary worktree without touching your checkout
.\tools\Perf\perf.ps1 run baseline -Ref main -Extension Resources

# Rough run: fewer iterations, faster but noisier
.\tools\Perf\perf.ps1 run baseline -Extension Resources -WarmupCount 100 -IterationCount 100
```

> WARNING: By default, `run` runs every benchmark with 5,000 warmup and 5,000
> measured iterations, which can take hours to run. Use the parameters below to narrow down the benchmark suite to run faster. 
>
> Fewer iterations finish sooner but give noisier, less reliable results. Treat them as rough guidance, not proof of a regression or improvement.

### `run` parameters

| Parameter | Description | Accepted values | Default |
|---|---|---|---|
| `<name>` | Name of the saved run. Reusing a name replaces the old run, but only after the new run completes. | Letters, digits, `-`, `_`, and `.` | Required |
| `-Ref` | Commit / Branch source to benchmark. A ref is built in `%TEMP%\azclips-perf\<sha8>`. | `main` (the latest `origin/main`) or a commit SHA | Your working tree, including uncommitted changes |
| `-Platform` | Product to benchmark. | `CLI`, `PS` | Both |
| `-Extension` | Extension to benchmark. | `Resources`, `Compute`, `ManagedServiceIdentity`, `KeyVault`, `ALL` | `ALL` |
| `-Benchmark` | A single benchmark method. | A method name such as `ListResourceGroups`, or `Class.Method` such as `ResourceGroupBenchmarks.ListResourceGroups` | All |
| `-WarmupCount` | Warmup iterations per benchmark. Warmup iterations aren't measured. | An integer of at least 1 | 5,000 (see the warning above) |
| `-IterationCount` | Measured iterations per benchmark. | An integer of at least 1 | 5,000 (see the warning above) |

Filters combine, so `-Platform CLI -Extension Resources` runs only the CLI
Resources benchmarks.

Runs are saved to `artifacts\Benchmark\local\runs\<name>\`. 

## 2. Inspect the run results

To view a saved run, run:

```powershell
.\tools\Perf\perf.ps1 open <name>
```

`open` opens up a visual report to the selected run. It looks like this:

![alt text](images/benchmarks/run-report.png)

## 3. Compare performance between runs

To compare two saved runs, run both with the same parameters, then run:

```powershell
.\tools\Perf\perf.ps1 compare <name-1> <name-2>
```

This will set run `name-1` as the baseline and compare with run `name-2`

![alt text](images/benchmarks/compare-report.png)

The report lists the before and after results for each benchmark side by side.
Benchmarks are sorted from the biggest slowdown to the biggest speedup, and
each row is labelled by how much the second run changed against the baseline.

> NOTE: Benchmarks are inherently noisy. Results vary between runs and the system conditions they are run under.
> 
>  Use this data to inform general decisions about performance, not as a definitive measurement.

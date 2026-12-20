# Diagnosing Performance

Azclips has two tools for understanding how a command performs: local
telemetry (Jaeger) and benchmarks. They measure different things, so they
answer different questions. Neither gives the full picture on its own: you
need both to diagnose a performance issue. This guide explains what each tool measures, when
to use it, and how to use the two together.

## Setting up the tools

To set up and use each tool, follow its how-to guide:

- View Telemetry Locally with Jaeger <!-- TODO: Link to view-local-telemetry.md once it's on this branch. -->
- [How to Run Benchmarks Locally](run-benchmarks-locally.md)

## What each tool measures

### Local telemetry: where the time goes in one real run

A trace records one real run of a command, from start to finish. Each span is
the time spent in one region of work, such as authentication, an HTTP request,
or formatting output. A trace includes everything the user waits for: network
latency, Azure service time, and polling.

Keep in mind:

- **It's a single run.** Network and service times vary between runs, so two
  traces of the same command rarely match.
- **It's a Debug build.** Our own code runs slower than in a release. Use span
  durations to compare regions *within* a trace, not as real-world numbers.
- **Earlier runs warm things up.** Token caches, the OS file cache, and (in a
  PowerShell session) loaded assemblies make later runs faster, so successive repeated runs are usually faster.

### Benchmarks: how much work our own code does

A benchmark runs a command many times in a Release build, with ARM requests and dependent caches seeded. What remains is the client overhead: the time our code spends parsing input, building requests, processing responses, and
writing output. For details, see [What is measured?](../../tests/Benchmark/README.md#what-is-measured).

Keep in mind:

- **No network or service time.** Benchmarks can't show improvements that come
  from calling Azure less often or in parallel.
- **Warm process.** Command benchmarks don't include process startup.
- **Still noisy.** Results vary between runs and machine conditions. Averaging
  many iterations makes them more reliable than a single trace, but they're
  evidence, not a definitive measurement.

### At a glance

|  | Local telemetry | Benchmarks |
| --- | --- | --- |
| Question it answers | Where does the time go? | Statistically, did our code likely get faster? |
| Build | Debug | Release |
| Azure calls | Real | Canned, instant responses |
| Runs / Sample Size | One | Many, averaged |
| Includes network and service time | Yes | No |
| Can detect small changes | No | Better, but within the limits of noise |

**Use telemetry to find where the time goes. Use benchmarks to check whether**
**a code change helped.**

## Making a command faster

### 1. Find the slow region

Run the command with local telemetry and expand its trace. Find the spans that
take the most time. Run it a few times to make sure the pattern is consistent.

### 2. Decide what kind of slow it is

**Mostly waiting on Azure:** HTTP spans, long-running-operation polling, or
token acquisition take most of the time.

- Look for unnecessary calls, calls that could run in parallel, flaws in customisation logic, or repeated
  token requests.
- Check your fix with telemetry over several runs: the trace should show fewer
  or shorter network spans.

**Mostly Core Code:** time is spent outside the network spans, for example
in building requests, processing responses, or formatting output.

### 3. Benchmark before changing code

Run the command's benchmark on your current code, or with `-Ref main`, to
record a baseline. If the command has no benchmark, add one first.

### 4. Change the code, then benchmark again

Run the benchmark again with the same parameters, then compare the two runs.
Treat a consistent change across repeated runs as a sign of real improvement.
A small or one-off difference is probably noise.

### 5. Check the full picture (optional)

Run the command with telemetry once more to check that the improved region is
smaller and nothing else got slower.

## Common mistakes

- **Comparing two single traces.** A 40 ms difference between two Jaeger runs
  is usually noise, not your change. Common causes:
    - Network and Azure service latency.
    - Warm or cold caches: token caches, the OS file cache, and assemblies already loaded and JIT-compiled.
- **Quoting telemetry durations as performance numbers.** They come from a
  Debug build.
- **Comparing benchmark runs with different settings.** Use the same platform,
  extension, benchmark, and iteration counts for both runs.
- **Treating one benchmark comparison as definitive.** Short runs (low
  `-WarmupCount` / `-IterationCount`) are fine for quick checks. Repeat or
  lengthen the run before claiming a regression or improvement.

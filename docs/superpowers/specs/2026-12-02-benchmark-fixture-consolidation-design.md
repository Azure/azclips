# Benchmark fixture consolidation

## Goal

Replace the global, per-resource-type stub (`StubResponseMappings` + `tests/Common/Stubs/Fixtures`)
with atomic, per-benchmark fixtures. One fixture belongs to one benchmark and holds every response
that benchmark needs to run end to end. No extension-specific loading code.

Two benchmark kinds are supported by the same format:

1. **Pure processor commands** - the fixture holds entries for one endpoint only (paging entries of
   that endpoint still count as one endpoint).
2. **Orchestrator commands** - the fixture holds entries for every RP/endpoint the command touches.

Scope: Compute and KeyVault only. Resources, ManagedServiceIdentity and FederatedIdentityCredential
benchmarks are migrated later and fail at setup until then.

## Fixture layout

`tests/Benchmark/Fixtures/{extension}/{method}.json`

- `{extension}` is `[BenchmarkExtension]` camelCased (`KeyVault` -> `keyVault`).
- `{method}` is the benchmark method name camelCased (`SetSecret` -> `setSecret`).
- CLI and PS benchmark classes share the fixture. If their requests differ, the fixture holds both
  sets of entries.

## Fixture format

A flat JSON object. Each key is `"METHOD /path[?query]"`, each value is the minimal response body:

```json
{
  "GET /secrets?maxresults=1": {
    "value": [{ "id": "https://bench-vault.vault.azure.net/secrets/bench-secret", "attributes": { "enabled": true } }],
    "nextLink": "https://bench-vault.vault.azure.net/secrets?api-version=2025-07-01&maxresults=1&skiptoken=benchmark-next"
  },
  "GET /secrets?maxresults=1&skiptoken=benchmark-next": {
    "value": [{ "id": "https://bench-vault.vault.azure.net/secrets/bench-secret-two", "attributes": { "enabled": true } }]
  }
}
```

Bodies contain only the properties the command needs to complete. Headers are not part of the
format; every response carries `Retry-After: 0`. Per-response headers are added to the format only
when a benchmark requires them.

## Matching

- HTTP method + exact path, case-insensitive. Trailing `/` is trimmed.
- Host is ignored.
- ARM paths are shortened: keep everything after the first `/providers`; otherwise strip a leading
  `/subscriptions/{sub}`. Keys are written short, e.g. `GET /Microsoft.Network/virtualNetworks/bench-vnet`,
  `GET /resourcegroups/bench-rg`. Data-plane paths (`/secrets/bench-secret`) are unchanged.
- `api-version` is dropped; remaining query parameters must match exactly, order-insensitive.
- Keys in the fixture are normalized the same way at load, so authors may write query parameters in
  any order.
- Resource names are fixed per benchmark. The Compute `vm create` counters are removed
  (`bench-vm`, `bench-vnet`); the stub holds no state, so unique names served no purpose.

## Components

All in `tests/Benchmark/Stubs/`.

### `BenchmarkFixture`

- `Load(extension, method)` reads `Fixtures/{camelCase(extension)}/{camelCase(method)}.json` from the
  output directory and normalizes keys once.
- Missing file -> `FileNotFoundException` naming the expected path.
- `ForBenchmark(extension, benchmarkName)` takes the method from the last segment of the
  BenchmarkDotNet benchmark name (e.g. `CLI.KeyVaultBenchmarks.SetSecret`) and calls `Load`.
- Exposes a lookup by `HttpRequestMessage` that builds the normalized key.

### `StubHttpTerminateHandler`

Moved from `tests/Common/Stubs/`. Takes a `BenchmarkFixture` in its constructor.

- Match -> `200 OK`, JSON body, `Retry-After: 0`.
- No match -> `InvalidOperationException` naming the missing key and the fixture file.

### Wiring

- `BenchmarkBase` `[GlobalSetup]`: `BenchmarkFixture.ForBenchmark(ExtensionName,
  BenchmarkName.FromCommandLine())` loads the fixture once. File I/O stays outside the measured region.
- `RegisterBenchmarkStubs` (every iteration, because the container is disposed per iteration)
  registers the prebuilt instance:
  `services.AddSingleton<IHttpTerminateHandler>(new StubHttpTerminateHandler(_fixture))`.
- `Benchmark.csproj` copies `Fixtures\**\*.json` preserving subfolders.

## Removed

- `tests/Common/Stubs/StubResponseMappings.cs`
- `tests/Common/Stubs/StubHttpTerminateHandler.cs` (moved)
- `tests/Common/Stubs/Fixtures/*.json` and the matching `Content` item in `Tests.Common.csproj`
- `tests/Cli.Tests/KeyVaultBenchmarkFixtureTests.cs`
- `IdentityExtensionTests.BenchmarkStub_IdentityDelete_ReturnsEmptyBody_OtherRequestsUnchanged`
- `IdentityExtensionTests.Delete_AgainstBenchmarkStub_WritesNoOutput_ForCliAndPowerShellProcessors`

## Migration

KeyVault (split from `keyVault.json`): `setSecret`, `getSecret`, `listSecrets`, `createCertificate`,
`getCertificate`, `listCertificates`.

Compute: `listVirtualMachines`, `getVirtualMachine`, `createVirtualMachine` (orchestrator: every call
`vm create` / `New-AzVM` makes, using the minimal bodies from the old fixtures).

Entries are discovered, not guessed: run each benchmark against the strict stub and add the key
reported by each unmatched-request exception until the benchmark runs clean for both CLI and PS.

## Tests

New xUnit project `tests/Benchmark.Tests` (references `Benchmark.csproj`; `InternalsVisibleTo` follows
the `TUI/Core.Tui.csproj` signed/unsigned pattern). It covers:

- Fixture selection: `BenchmarkFixture.ForBenchmark(extension, benchmarkName)` resolves e.g.
  `CLI.KeyVaultBenchmarks.SetSecret` and `PS.KeyVaultBenchmarks.SetSecret` to `keyVault/setSecret.json`.
- Coverage: every `[Benchmark]` method of a migrated extension (KeyVault, Compute) has a loadable fixture.
- Missing fixture throws `FileNotFoundException` with the expected path.
- Matching: host, `api-version`, query order, trailing `/` and case are ignored; method and remaining
  query must match. A key without a method is rejected.
- ARM shortening: short keys match full `/subscriptions/.../providers/...` and resource-group paths.
- Handler: a match returns the body with `Retry-After: 0`; a miss throws naming the key and file.

## Documentation

Update `tests/Benchmark/README.md` and `wiki/02-deep-dive/testing-benchmarking.md` to describe the
fixture convention.

## Validation

- `dotnet build azclips.slnx -c Release`
- `dotnet test tests/Benchmark.Tests/Benchmark.Tests.csproj`
- `dotnet test tests/Cli.Tests/Cli.Tests.csproj`
- Smoke run of the Compute and KeyVault benchmarks (CLI + PS) with lowered iteration counts.

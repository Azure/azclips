# Benchmark Fixture Consolidation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the global `StubResponseMappings` stub with one atomic fixture per benchmark, loaded by convention, for the Compute and KeyVault benchmarks.

**Architecture:** `BenchmarkBase` loads `tests/Benchmark/Fixtures/{extension}/{method}.json` once in `[GlobalSetup]` and registers a prebuilt `StubHttpTerminateHandler` wrapping it. The handler answers each request by its normalized `"METHOD /path?query"` key and throws on a miss. The handler moves from `tests/Common` into the Benchmark project; the old mappings, fixtures and stub-shape tests are deleted.

**Tech Stack:** .NET 10, BenchmarkDotNet 0.13.12, xUnit 2.9, System.Text.Json, `System.Web.HttpUtility`.

**Spec:** `docs/superpowers/specs/2026-12-02-benchmark-fixture-consolidation-design.md`

## Global Constraints

- Fixture path: `tests/Benchmark/Fixtures/{camelCase(BenchmarkExtension)}/{camelCase(methodName)}.json`; CLI and PS share it.
- Fixture format: flat JSON object, key `"METHOD /path[?query]"`, value = response body. No headers in the format.
- Matching: method + path case-insensitive, trailing `/` trimmed, host ignored, `api-version` dropped, remaining query exact and order-insensitive.
- ARM paths are shortened before matching: keep everything after the first `/providers`; otherwise strip a leading `/subscriptions/{sub}`. Fixture keys are written short (`GET /Microsoft.Network/virtualNetworks/bench-vnet`, later `GET /resourcegroups/bench-rg`).
- Every response: `200 OK`, `Retry-After: 0`.
- Missing fixture file -> `FileNotFoundException`. Unmatched request -> `InvalidOperationException` naming key and fixture file.
- Fixture bodies are byte-for-byte the bodies the old stub returned for the same request, so benchmark numbers do not shift.
- No verbose comments; code is self-documenting. One comment only: where headers would be added.
- Scope: Compute and KeyVault. Resources, ManagedServiceIdentity and FederatedIdentityCredential benchmarks fail at setup until migrated (accepted).
- Unit tests live in a new `tests/Benchmark.Tests` xUnit project; Benchmark verification is also covered by smoke runs.
- Full-solution builds need `-p:CopilotNpmRegistryUrl=https://packagefeedproxy.microsoft.io/npm/`.
- Commit titles use the `{Benchmark}` prefix.

## Captured requests

Recorded by running every Compute and KeyVault benchmark (CLI and PS issue identical requests). Keys below are already normalized and shortened.

| Fixture | Keys |
|---|---|
| keyVault/setSecret | `PUT /secrets/bench-secret` |
| keyVault/getSecret | `GET /secrets/bench-secret` |
| keyVault/listSecrets | `GET /secrets?maxresults=1`, `GET /secrets?skiptoken=benchmark-next` |
| keyVault/createCertificate | `POST /certificates/bench-certificate/create`, `GET /certificates/bench-certificate/pending` |
| keyVault/getCertificate | `GET /certificates/bench-certificate` |
| keyVault/listCertificates | `GET /certificates?maxresults=1`, `GET /certificates?skiptoken=benchmark-next` |
| compute/listVirtualMachines | `GET /Microsoft.Compute/virtualMachines` |
| compute/getVirtualMachine | `GET /Microsoft.Compute/virtualMachines/bench-vm-get` |
| compute/createVirtualMachine | `GET` vnet `bench-vnet`; `PUT`+`GET` NSG `bench-vmNSG`; `PUT`+`GET` public IP `bench-vmPublicIP`; `PUT`+`GET` NIC `bench-vmVMNic`; `PUT`+`GET` VM `bench-vm`; `GET` VM `bench-vm?$expand=instanceView` |

## File Structure

| Action | Path | Responsibility |
|---|---|---|
| Create | `tests/Benchmark/Stubs/BenchmarkFixture.cs` | Pick a fixture by convention; normalize keys; look up a request |
| Create | `tests/Benchmark/Stubs/StubHttpTerminateHandler.cs` | Answer requests from a `BenchmarkFixture` |
| Create | `tests/Benchmark.Tests/Benchmark.Tests.csproj` | xUnit project referencing `Benchmark.csproj` |
| Create | `tests/Benchmark.Tests/BenchmarkFixtureTests.cs` | Fixture selection, coverage, matching |
| Create | `tests/Benchmark.Tests/StubHttpTerminateHandlerTests.cs` | Handler hit/miss behavior |
| Modify | `azclips.slnx` | Register `Benchmark.Tests` |
| Create | `tests/Benchmark/Fixtures/keyVault/*.json` (6) | KeyVault fixtures |
| Create | `tests/Benchmark/Fixtures/compute/*.json` (3) | Compute fixtures |
| Modify | `tests/Benchmark/BenchmarkBase.cs` | Load fixture, register handler instance |
| Modify | `tests/Benchmark/Benchmark.csproj` | Copy `Fixtures\**\*.json`; `InternalsVisibleTo` Benchmark.Tests |
| Modify | `tests/Benchmark/CLI/VirtualMachineBenchmarks.cs`, `tests/Benchmark/PS/VirtualMachineBenchmarks.cs` | Fixed resource names |
| Modify | `tests/Common/Tests.Common.csproj` | Drop `Stubs\Fixtures` content |
| Modify | `tests/Cli.Tests/IdentityExtensionTests.cs` | Drop two stub tests |
| Delete | `tests/Common/Stubs/StubResponseMappings.cs`, `tests/Common/Stubs/StubHttpTerminateHandler.cs`, `tests/Common/Stubs/Fixtures/*.json`, `tests/Cli.Tests/KeyVaultBenchmarkFixtureTests.cs` | Old global stub |
| Modify | `tests/Benchmark/README.md`, `wiki/02-deep-dive/testing-benchmarking.md`, `eng-docs/spec/scenario-testing.md` | Docs |

---

### Task 1: Per-benchmark fixture stub + KeyVault fixtures

**Files:**
- Create: `tests/Benchmark.Tests/Benchmark.Tests.csproj`
- Create: `tests/Benchmark.Tests/BenchmarkFixtureTests.cs`
- Create: `tests/Benchmark.Tests/StubHttpTerminateHandlerTests.cs`
- Create: `tests/Benchmark/Stubs/BenchmarkFixture.cs`
- Create: `tests/Benchmark/Stubs/StubHttpTerminateHandler.cs`
- Create: `tests/Benchmark/Fixtures/keyVault/{setSecret,getSecret,listSecrets,createCertificate,getCertificate,listCertificates}.json`
- Modify: `azclips.slnx:43`
- Modify: `tests/Benchmark/Benchmark.csproj`
- Modify: `tests/Benchmark/BenchmarkBase.cs`
- Modify: `tests/Common/Tests.Common.csproj`
- Modify: `tests/Cli.Tests/IdentityExtensionTests.cs:19,718-761,766-767`
- Delete: `tests/Common/Stubs/StubResponseMappings.cs`, `tests/Common/Stubs/StubHttpTerminateHandler.cs`, `tests/Common/Stubs/Fixtures/` (all 5 files), `tests/Cli.Tests/KeyVaultBenchmarkFixtureTests.cs`

**Interfaces:**
- Produces:
  - `internal sealed class Benchmark.Stubs.BenchmarkFixture`
    - `static BenchmarkFixture ForBenchmark(string extension, string benchmarkName)` — `benchmarkName` is BenchmarkDotNet's `<Product>.<Class>.<Method>`
    - `static BenchmarkFixture Load(string extension, string method)` — reads `{AppContext.BaseDirectory}/Fixtures/{camelCase(extension)}/{camelCase(method)}.json`
    - `internal static BenchmarkFixture Parse(string filePath, string json)`
    - `string FilePath { get; }`
    - `bool TryGetBody(HttpRequestMessage request, out string body)`
    - `static string KeyFor(HttpRequestMessage request)`
  - `internal sealed class Benchmark.Stubs.StubHttpTerminateHandler(BenchmarkFixture fixture) : IHttpTerminateHandler`
  - Test theories later tasks extend: `BenchmarkFixtureTests.ForBenchmark_PicksTheFixtureNamedAfterExtensionAndMethod`, `BenchmarkFixtureTests.EveryBenchmarkMethodHasALoadableFixture`

- [ ] **Step 1: Create the test project**

`tests/Benchmark.Tests/Benchmark.Tests.csproj` (xUnit, Test SDK and nullable settings come from `tests/Directory.Build.props`; Release signing mirrors `tests/Cli.Tests/Cli.Tests.csproj:3-7`):

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup Condition="'$(Configuration)' == 'Release'">
    <SignAssembly>true</SignAssembly>
    <DelaySign>true</DelaySign>
    <AssemblyOriginatorKeyFile>../../src/MSSharedLibKey.snk</AssemblyOriginatorKeyFile>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\Benchmark\Benchmark.csproj" />
  </ItemGroup>

</Project>
```

In `azclips.slnx`, add below `<Project Path="tests/Benchmark/Benchmark.csproj" />`:

```xml
    <Project Path="tests/Benchmark.Tests/Benchmark.Tests.csproj" />
```

In `tests/Benchmark/Benchmark.csproj`, add before `</Project>` (same pattern as `TUI/Core.Tui.csproj:31-37`; `MSSharedLibPublicKey` comes from the imported `Shared.props`):

```xml
  <ItemGroup Condition="'$(Configuration)' == 'Release'">
    <InternalsVisibleTo Include="Benchmark.Tests" Key="$(MSSharedLibPublicKey)" />
  </ItemGroup>

  <ItemGroup Condition="'$(Configuration)' != 'Release'">
    <InternalsVisibleTo Include="Benchmark.Tests" />
  </ItemGroup>
```

And replace the fixture `Content` item so fixture subfolders are copied (and flow to `Benchmark.Tests` output):

```xml
    <Content Include="Fixtures\*.json">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
      <Link>Fixtures\%(Filename)%(Extension)</Link>
    </Content>
```

becomes:

```xml
    <Content Include="Fixtures\**\*.json">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
    </Content>
```

- [ ] **Step 2: Write the failing fixture tests**

`tests/Benchmark.Tests/BenchmarkFixtureTests.cs`:

```csharp
// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Reflection;
using Benchmark.Stubs;
using BenchmarkDotNet.Attributes;

namespace Benchmark.Tests;

public class BenchmarkFixtureTests
{
    [Theory]
    [InlineData("KeyVault", "CLI.KeyVaultBenchmarks.SetSecret", "keyVault", "setSecret.json")]
    [InlineData("KeyVault", "PS.KeyVaultBenchmarks.SetSecret", "keyVault", "setSecret.json")]
    [InlineData("KeyVault", "CLI.KeyVaultBenchmarks.ListCertificates", "keyVault", "listCertificates.json")]
    public void ForBenchmark_PicksTheFixtureNamedAfterExtensionAndMethod(
        string extension, string benchmarkName, string folder, string file)
    {
        var fixture = BenchmarkFixture.ForBenchmark(extension, benchmarkName);

        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Fixtures", folder, file), fixture.FilePath);
    }

    [Theory]
    [InlineData("KeyVault")]
    public void EveryBenchmarkMethodHasALoadableFixture(string extension)
    {
        var methods = typeof(BenchmarkExtensionAttribute).Assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<BenchmarkExtensionAttribute>()?.Name == extension)
            .SelectMany(type => type.GetMethods())
            .Where(method => method.IsDefined(typeof(BenchmarkAttribute)))
            .Select(method => method.Name)
            .Distinct()
            .ToList();

        Assert.NotEmpty(methods);
        Assert.All(methods, method => BenchmarkFixture.Load(extension, method));
    }

    [Fact]
    public void Load_MissingFixture_ThrowsWithTheExpectedPath()
    {
        var exception = Assert.Throws<FileNotFoundException>(() => BenchmarkFixture.Load("KeyVault", "NoSuchBenchmark"));

        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Fixtures", "keyVault", "noSuchBenchmark.json"), exception.FileName);
    }

    [Theory]
    [InlineData("GET", "https://any.host/secrets?b=2&a=1", true)]
    [InlineData("GET", "https://other.host/Secrets/?api-version=2025-07-01&a=1&b=2", true)]
    [InlineData("PUT", "https://any.host/secrets?a=1&b=2", false)]
    [InlineData("GET", "https://any.host/secrets?a=1", false)]
    [InlineData("GET", "https://any.host/secrets?a=1&b=2&c=3", false)]
    public void TryGetBody_MatchesMethodPathAndQuery_IgnoringHostApiVersionOrderAndCase(string method, string url, bool matches)
    {
        var fixture = BenchmarkFixture.Parse("test.json", """{ "GET /secrets?a=1&b=2": { "ok": true } }""");
        using var request = new HttpRequestMessage(new HttpMethod(method), url);

        Assert.Equal(matches, fixture.TryGetBody(request, out var body));
        Assert.Equal(matches ? """{ "ok": true }""" : null, body);
    }

    [Theory]
    [InlineData("GET /Microsoft.Network/virtualNetworks/bench-vnet", "https://management.azure.com/subscriptions/0000/resourceGroups/bench-rg/providers/Microsoft.Network/virtualNetworks/bench-vnet?api-version=2025-05-01")]
    [InlineData("GET /Microsoft.Compute/virtualMachines", "https://management.azure.com/subscriptions/0000/providers/Microsoft.Compute/virtualMachines?api-version=2025-11-01")]
    [InlineData("GET /resourcegroups/bench-rg", "https://management.azure.com/subscriptions/0000/resourcegroups/bench-rg?api-version=2021-04-01")]
    [InlineData("GET /secrets/bench-secret", "https://bench-vault.vault.azure.net/secrets/bench-secret?api-version=2025-07-01")]
    public void TryGetBody_MatchesShortKeysAgainstFullArmPaths(string key, string url)
    {
        var fixture = BenchmarkFixture.Parse("test.json", $$"""{ "{{key}}": {} }""");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);

        Assert.True(fixture.TryGetBody(request, out _));
    }

    [Fact]
    public void Parse_KeyWithoutMethod_Throws() =>
        Assert.Throws<InvalidDataException>(() => BenchmarkFixture.Parse("test.json", """{ "/secrets": {} }"""));
}
```

`tests/Benchmark.Tests/StubHttpTerminateHandlerTests.cs`:

```csharp
// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Benchmark.Stubs;

namespace Benchmark.Tests;

public class StubHttpTerminateHandlerTests
{
    private static readonly BenchmarkFixture s_fixture =
        BenchmarkFixture.Parse("test.json", """{ "GET /secrets": { "ok": true } }""");

    [Fact]
    public async Task MatchedRequest_ReturnsFixtureBodyWithZeroRetryAfter()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://bench-vault.vault.azure.net/secrets?api-version=2025-07-01");

        using var response = await new StubHttpTerminateHandler(s_fixture).SendAsync(request, null!, null!);

        Assert.Equal("""{ "ok": true }""", await response.Content.ReadAsStringAsync());
        Assert.Equal(TimeSpan.Zero, response.Headers.RetryAfter!.Delta);
        Assert.Same(request, response.RequestMessage);
    }

    [Fact]
    public async Task UnmatchedRequest_ThrowsNamingTheKeyAndFixture()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://bench-vault.vault.azure.net/certificates?api-version=2025-07-01&maxresults=1");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new StubHttpTerminateHandler(s_fixture).SendAsync(request, null!, null!));

        Assert.Contains("'GET /certificates?maxresults=1'", exception.Message);
        Assert.Contains("test.json", exception.Message);
    }
}
```

- [ ] **Step 3: Run the tests to verify they fail**

Run: `dotnet test tests\Benchmark.Tests\Benchmark.Tests.csproj -c Release -p:CopilotNpmRegistryUrl=https://packagefeedproxy.microsoft.io/npm/`
Expected: build FAILS with `CS0246: The type or namespace name 'BenchmarkFixture' could not be found` (and the same for `StubHttpTerminateHandler`, which still lives in `Tests.Common.Stubs`, not `Benchmark.Stubs`).

- [ ] **Step 4: Create `tests/Benchmark/Stubs/BenchmarkFixture.cs`**

```csharp
// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using System.Web;

namespace Benchmark.Stubs;

internal sealed class BenchmarkFixture
{
    private const string ApiVersion = "api-version";
    private const string Providers = "/providers";
    private const string Subscriptions = "/subscriptions/";

    private readonly IReadOnlyDictionary<string, string> _bodies;

    private BenchmarkFixture(string filePath, IReadOnlyDictionary<string, string> bodies)
    {
        FilePath = filePath;
        _bodies = bodies;
    }

    public string FilePath { get; }

    public static BenchmarkFixture ForBenchmark(string extension, string benchmarkName) =>
        Load(extension, benchmarkName[(benchmarkName.LastIndexOf('.') + 1)..]);

    public static BenchmarkFixture Load(string extension, string method)
    {
        var filePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", ToCamelCase(extension), ToCamelCase(method) + ".json");
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"No benchmark fixture for '{extension}.{method}'.", filePath);
        }

        return Parse(filePath, File.ReadAllText(filePath));
    }

    internal static BenchmarkFixture Parse(string filePath, string json)
    {
        using var document = JsonDocument.Parse(json);
        var bodies = document.RootElement.EnumerateObject().ToDictionary(
            entry => NormalizeKey(entry.Name, filePath),
            entry => entry.Value.GetRawText(),
            StringComparer.OrdinalIgnoreCase);
        return new BenchmarkFixture(filePath, bodies);
    }

    public bool TryGetBody(HttpRequestMessage request, out string body) =>
        _bodies.TryGetValue(KeyFor(request), out body!);

    public static string KeyFor(HttpRequestMessage request) =>
        Normalize(request.Method.Method, request.RequestUri!.AbsolutePath, request.RequestUri.Query);

    private static string NormalizeKey(string key, string filePath)
    {
        var separator = key.IndexOf(' ');
        if (separator <= 0)
        {
            throw new InvalidDataException($"Fixture key '{key}' in '{filePath}' must be 'METHOD /path[?query]'.");
        }

        var target = key[(separator + 1)..];
        var queryStart = target.IndexOf('?');
        return queryStart < 0
            ? Normalize(key[..separator], target, string.Empty)
            : Normalize(key[..separator], target[..queryStart], target[queryStart..]);
    }

    private static string Normalize(string method, string path, string query)
    {
        var parameters = HttpUtility.ParseQueryString(query);
        var normalizedQuery = string.Join('&', parameters.AllKeys
            .Where(name => name is not null && !name.Equals(ApiVersion, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .Select(name => $"{name}={parameters[name]}"));

        var key = $"{method.ToUpperInvariant()} {ShortenArmPath(path.TrimEnd('/'))}";
        return normalizedQuery.Length == 0 ? key : $"{key}?{normalizedQuery}";
    }

    private static string ShortenArmPath(string path)
    {
        var providers = path.IndexOf(Providers + "/", StringComparison.OrdinalIgnoreCase);
        if (providers >= 0)
        {
            return path[(providers + Providers.Length)..];
        }

        if (!path.StartsWith(Subscriptions, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        var scopeEnd = path.IndexOf('/', Subscriptions.Length);
        return scopeEnd < 0 ? string.Empty : path[scopeEnd..];
    }

    private static string ToCamelCase(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
```

- [ ] **Step 5: Create `tests/Benchmark/Stubs/StubHttpTerminateHandler.cs`**

```csharp
// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net;
using System.Text;
using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;

namespace Benchmark.Stubs;

internal sealed class StubHttpTerminateHandler : IHttpTerminateHandler
{
    public StubHttpTerminateHandler(BenchmarkFixture fixture)
    {
        SendAsync = (request, _, _) =>
        {
            if (!fixture.TryGetBody(request, out var body))
            {
                throw new InvalidOperationException(
                    $"Benchmark fixture '{fixture.FilePath}' has no entry for '{BenchmarkFixture.KeyFor(request)}'.");
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
            // Fixtures hold bodies only; add per-response headers to the fixture format when a benchmark needs them.
            response.Headers.TryAddWithoutValidation("Retry-After", "0");
            return Task.FromResult(response);
        };
    }

    public SendAsyncStep SendAsync { get; }
}
```

- [ ] **Step 6: Create the six KeyVault fixtures**

`tests/Benchmark/Fixtures/keyVault/setSecret.json`:

```json
{
  "PUT /secrets/bench-secret": {
    "id": "https://bench-vault.vault.azure.net/secrets/bench-secret/version1",
    "value": "synthetic-benchmark-value",
    "attributes": { "enabled": true, "created": 1700000000 },
    "tags": { "purpose": "benchmark" }
  }
}
```

`tests/Benchmark/Fixtures/keyVault/getSecret.json`:

```json
{
  "GET /secrets/bench-secret": {
    "id": "https://bench-vault.vault.azure.net/secrets/bench-secret/version1",
    "value": "synthetic-benchmark-value",
    "attributes": { "enabled": true, "created": 1700000000 },
    "tags": { "purpose": "benchmark" }
  }
}
```

`tests/Benchmark/Fixtures/keyVault/listSecrets.json`:

```json
{
  "GET /secrets?maxresults=1": {
    "value": [{ "id": "https://bench-vault.vault.azure.net/secrets/bench-secret", "attributes": { "enabled": true } }],
    "nextLink": "https://bench-vault.vault.azure.net/secrets?api-version=2025-07-01&skiptoken=benchmark-next"
  },
  "GET /secrets?skiptoken=benchmark-next": {
    "value": [{ "id": "https://bench-vault.vault.azure.net/secrets/bench-secret-two", "attributes": { "enabled": true } }]
  }
}
```

`tests/Benchmark/Fixtures/keyVault/createCertificate.json`:

```json
{
  "POST /certificates/bench-certificate/create": {
    "id": "https://bench-vault.vault.azure.net/certificates/bench-certificate/pending",
    "status": "inProgress"
  },
  "GET /certificates/bench-certificate/pending": {
    "id": "https://bench-vault.vault.azure.net/certificates/bench-certificate/pending",
    "status": "completed",
    "target": "https://bench-vault.vault.azure.net/certificates/bench-certificate/version1"
  }
}
```

`tests/Benchmark/Fixtures/keyVault/getCertificate.json`:

```json
{
  "GET /certificates/bench-certificate": {
    "id": "https://bench-vault.vault.azure.net/certificates/bench-certificate/version1",
    "kid": "https://bench-vault.vault.azure.net/keys/bench-certificate/version1",
    "sid": "https://bench-vault.vault.azure.net/secrets/bench-certificate/version1",
    "x5t": "-_8",
    "cer": "AQID",
    "attributes": { "enabled": true, "created": 1700000000 },
    "policy": { "issuer": { "name": "Self" }, "key_props": { "kty": "RSA", "key_size": 2048 } }
  }
}
```

`tests/Benchmark/Fixtures/keyVault/listCertificates.json`:

```json
{
  "GET /certificates?maxresults=1": {
    "value": [{ "id": "https://bench-vault.vault.azure.net/certificates/bench-certificate", "x5t": "-_8", "attributes": { "enabled": true } }],
    "nextLink": "https://bench-vault.vault.azure.net/certificates?api-version=2025-07-01&skiptoken=benchmark-next"
  },
  "GET /certificates?skiptoken=benchmark-next": {
    "value": [{ "id": "https://bench-vault.vault.azure.net/certificates/bench-certificate-two", "x5t": "-_8", "attributes": { "enabled": true } }]
  }
}
```

- [ ] **Step 7: Run the tests to verify they pass**

Run: `dotnet test tests\Benchmark.Tests\Benchmark.Tests.csproj -c Release -p:CopilotNpmRegistryUrl=https://packagefeedproxy.microsoft.io/npm/`
Expected: PASS (17 tests). If `ForBenchmark_...` or `EveryBenchmarkMethodHasALoadableFixture` fail with `FileNotFoundException`, the fixtures did not flow into the test output: confirm `Fixtures\keyVault\setSecret.json` exists under the test project's output directory before changing anything else.

- [ ] **Step 8: Wire the fixture into `tests/Benchmark/BenchmarkBase.cs`**

Add `using Benchmark.Stubs;` to the usings (keep `using Tests.Common.Stubs;` — `StubTelemetryService` still lives there).

Add a field below `private ClientMetadata _clientMetadata = null!;`:

```csharp
    private StubHttpTerminateHandler _httpTerminateHandler = null!;
```

In `InitializeCommon`, directly after `RepoRoot = RepoLocator.GetRepoRoot();`, add:

```csharp
        _httpTerminateHandler = new StubHttpTerminateHandler(
            BenchmarkFixture.ForBenchmark(ExtensionName, BenchmarkName.FromCommandLine()));
```

(`BenchmarkName` is in `Benchmark.Telemetry`, already imported.)

In `RegisterBenchmarkStubs`, replace:

```csharp
            services.AddSingleton<IHttpTerminateHandler, StubHttpTerminateHandler>();
```

with:

```csharp
            services.AddSingleton<IHttpTerminateHandler>(_httpTerminateHandler);
```

- [ ] **Step 9: Delete the old stub, fixtures and stub-shape tests**

```powershell
git rm -q tests/Common/Stubs/StubResponseMappings.cs tests/Common/Stubs/StubHttpTerminateHandler.cs tests/Common/Stubs/Fixtures/*.json tests/Cli.Tests/KeyVaultBenchmarkFixtureTests.cs
```

In `tests/Common/Tests.Common.csproj`, remove the whole block:

```xml
  <ItemGroup>
    <Content Include="Stubs\Fixtures\*.json">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
      <Link>Stubs\Fixtures\%(Filename)%(Extension)</Link>
    </Content>
  </ItemGroup>
```

In `tests/Cli.Tests/IdentityExtensionTests.cs`:
- Delete the `using Tests.Common.Stubs;` line (line 19; no other type from that namespace is used in the file).
- Delete the two whole test methods `BenchmarkStub_IdentityDelete_ReturnsEmptyBody_OtherRequestsUnchanged` and `Delete_AgainstBenchmarkStub_WritesNoOutput_ForCliAndPowerShellProcessors` (from the `[Fact]` above each through its closing brace).
- In `Delete_WithJsonObjectBody_WritesOutput`, delete the now-dangling comment that refers to the removed test:

```csharp
        // Guards the test above: the old "{}" stub body is deserialized and written, which is the
        // path the delete benchmarks must not measure.
```

- [ ] **Step 10: Build Release and run the affected tests**

Run: `dotnet build -c Release azclips.slnx -p:CopilotNpmRegistryUrl=https://packagefeedproxy.microsoft.io/npm/ -v q -nologo`
Expected: `0 Error(s)`.

Run: `dotnet test tests\Benchmark.Tests\Benchmark.Tests.csproj -c Release --no-build`
Expected: PASS.

Run: `dotnet test tests\Cli.Tests\Cli.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~IdentityExtensionTests"`
Expected: PASS, and neither deleted test name appears.

- [ ] **Step 11: Smoke-run the KeyVault benchmarks**

Use the `validate-benchmarks` skill (lowers warmup/iteration counts in `CLIBenchmarkBase.cs` and `PSBenchmarkBase.cs` to 5 and restores them to 5000 afterward), scoped to KeyVault:

Run: `dotnet run --project tests\Benchmark\Benchmark.csproj -c Release --no-build -- --extension KeyVault`
Expected: 12 cases (6 CLI + 6 PS), each `Benchmark Process ... has exited with code 0`, no `has no entry for` in the output, overall exit code 0. Confirm `git diff --stat tests/Benchmark/CLI/CLIBenchmarkBase.cs tests/Benchmark/PS/PSBenchmarkBase.cs` is empty afterward.

- [ ] **Step 12: Commit**

```powershell
git add -A azclips.slnx tests/Benchmark tests/Benchmark.Tests tests/Common tests/Cli.Tests
git commit -m "{Benchmark} Load one stub fixture per benchmark and migrate KeyVault"
```

---

### Task 2: Compute fixtures with fixed resource names

**Files:**
- Create: `tests/Benchmark/Fixtures/compute/{listVirtualMachines,getVirtualMachine,createVirtualMachine}.json`
- Modify: `tests/Benchmark/CLI/VirtualMachineBenchmarks.cs:20-41`
- Modify: `tests/Benchmark/PS/VirtualMachineBenchmarks.cs:21-44`
- Test: `tests/Benchmark.Tests/BenchmarkFixtureTests.cs`

**Interfaces:**
- Consumes: `BenchmarkFixture.Load` convention from Task 1 (`Fixtures/compute/{camelCase(method)}.json`); theories `ForBenchmark_PicksTheFixtureNamedAfterExtensionAndMethod` and `EveryBenchmarkMethodHasALoadableFixture` from Task 1.

- [ ] **Step 1: Extend the fixture tests to Compute**

In `tests/Benchmark.Tests/BenchmarkFixtureTests.cs`, add to `ForBenchmark_PicksTheFixtureNamedAfterExtensionAndMethod`:

```csharp
    [InlineData("Compute", "PS.VirtualMachineBenchmarks.CreateVirtualMachine", "compute", "createVirtualMachine.json")]
```

and to `EveryBenchmarkMethodHasALoadableFixture`:

```csharp
    [InlineData("Compute")]
```

Run: `dotnet test tests\Benchmark.Tests\Benchmark.Tests.csproj -c Release --filter "FullyQualifiedName~BenchmarkFixtureTests" -p:CopilotNpmRegistryUrl=https://packagefeedproxy.microsoft.io/npm/`
Expected: the two new Compute cases FAIL with `FileNotFoundException` (`No benchmark fixture for 'Compute.CreateVirtualMachine'` / `'Compute.ListVirtualMachines'`); all KeyVault cases still pass.

- [ ] **Step 2: Use fixed names in `tests/Benchmark/CLI/VirtualMachineBenchmarks.cs`**

Delete `private int VmCounter = 0;` and replace `CreateVirtualMachine` with:

```csharp
    [Benchmark(Description = "CLI: Create VM")]
    public int CreateVirtualMachine() =>
        RunCli(
            "vm", "create",
            "--subscription-id", SubscriptionId,
            "--name", "bench-vm",
            "--location", "eastus",
            "--resource-group", ResourceGroup,
            "--size", "Standard_D2s_v5",
            "--admin-username", "benchadmin",
            "--admin-password", "Benchmark!Pass123",
            "--virtual-network-name", "bench-vnet");
```

- [ ] **Step 3: Use fixed names in `tests/Benchmark/PS/VirtualMachineBenchmarks.cs`**

Delete `private int _vmCounter = 0;` and replace `CreateVirtualMachine` with:

```csharp
    [Benchmark(Description = "PS: Create VM")]
    public object? CreateVirtualMachine() =>
        RunPowerShellCommand("New-AzVM",
            ("SubscriptionId", SubscriptionId),
            ("Name", "bench-vm"),
            ("Location", "eastus"),
            ("ResourceGroupName", ResourceGroup),
            ("VmSize", "Standard_D2s_v5"),
            ("AdminUsername", "benchadmin"),
            ("AdminPassword", "Benchmark!Pass123"),
            ("VirtualNetworkName", "bench-vnet"));
```

- [ ] **Step 4: Create the three Compute fixtures**

`tests/Benchmark/Fixtures/compute/listVirtualMachines.json`:

```json
{
  "GET /Microsoft.Compute/virtualMachines": {}
}
```

`tests/Benchmark/Fixtures/compute/getVirtualMachine.json`:

```json
{
  "GET /Microsoft.Compute/virtualMachines/bench-vm-get": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm",
    "location": "eastus",
    "properties": { "provisioningState": "Succeeded" }
  }
}
```

`tests/Benchmark/Fixtures/compute/createVirtualMachine.json`:

```json
{
  "GET /Microsoft.Network/virtualNetworks/bench-vnet": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/virtualNetworks/bench-vnet",
    "location": "eastus",
    "properties": {
      "subnets": [
        {
          "name": "default",
          "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/virtualNetworks/bench-vnet/subnets/default"
        }
      ]
    }
  },
  "PUT /Microsoft.Network/networkSecurityGroups/bench-vmNSG": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/networkSecurityGroups/bench-nsg"
  },
  "GET /Microsoft.Network/networkSecurityGroups/bench-vmNSG": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/networkSecurityGroups/bench-nsg"
  },
  "PUT /Microsoft.Network/publicIPAddresses/bench-vmPublicIP": {},
  "GET /Microsoft.Network/publicIPAddresses/bench-vmPublicIP": {},
  "PUT /Microsoft.Network/networkInterfaces/bench-vmVMNic": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/networkInterfaces/bench-nic"
  },
  "GET /Microsoft.Network/networkInterfaces/bench-vmVMNic": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/networkInterfaces/bench-nic"
  },
  "PUT /Microsoft.Compute/virtualMachines/bench-vm": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm",
    "location": "eastus",
    "properties": { "provisioningState": "Succeeded" }
  },
  "GET /Microsoft.Compute/virtualMachines/bench-vm": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm",
    "location": "eastus",
    "properties": { "provisioningState": "Succeeded" }
  },
  "GET /Microsoft.Compute/virtualMachines/bench-vm?$expand=instanceView": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm",
    "location": "eastus",
    "properties": { "provisioningState": "Succeeded" }
  }
}
```

- [ ] **Step 5: Build and run the fixture tests**

Run: `dotnet build tests\Benchmark.Tests\Benchmark.Tests.csproj -c Release -v q -nologo -p:CopilotNpmRegistryUrl=https://packagefeedproxy.microsoft.io/npm/`
Expected: `0 Error(s)`.

Run: `dotnet test tests\Benchmark.Tests\Benchmark.Tests.csproj -c Release --no-build`
Expected: PASS (19 tests), including both Compute cases.

- [ ] **Step 6: Smoke-run the Compute benchmarks**

Use the `validate-benchmarks` skill scoped to Compute:

Run: `dotnet run --project tests\Benchmark\Benchmark.csproj -c Release --no-build -- --extension Compute`
Expected: 6 cases (3 CLI + 3 PS), each exits with code 0, no `has no entry for` in the output, overall exit code 0. Iteration counts restored to 5000 afterward.

- [ ] **Step 7: Prove a miss fails loudly**

Back up the fixture (`Copy-Item tests\Benchmark\Fixtures\compute\createVirtualMachine.json $env:TEMP\createVirtualMachine.json`), delete its `$expand=instanceView` entry, rebuild with `dotnet build tests\Benchmark\Benchmark.csproj -c Release -v q -nologo -p:CopilotNpmRegistryUrl=https://packagefeedproxy.microsoft.io/npm/`, and rerun Step 6's command with lowered counts.
Expected: `CreateVirtualMachine` fails and the output contains `has no entry for 'GET /Microsoft.Compute/virtualMachines/bench-vm?$expand=instanceView'`. Restore it with `Copy-Item $env:TEMP\createVirtualMachine.json tests\Benchmark\Fixtures\compute\createVirtualMachine.json -Force`, rebuild, and restore iteration counts to 5000.

- [ ] **Step 8: Commit**

```powershell
git add -A tests/Benchmark tests/Benchmark.Tests
git commit -m "{Benchmark} Migrate Compute benchmarks to per-benchmark fixtures"
```

---

### Task 3: Documentation

**Files:**
- Modify: `tests/Benchmark/README.md` (line 100 paragraph, project-structure tree ~lines 108-126, "Adding a New Extension" step 3 ~line 255)
- Modify: `wiki/02-deep-dive/testing-benchmarking.md:57`
- Modify: `eng-docs/spec/scenario-testing.md:130-131`

- [ ] **Step 1: README — replace the HTTP paragraph (line 100)**

Replace the paragraph starting `HTTP is short-circuited by a resource-aware stub terminate handler` with:

```markdown
HTTP is short-circuited by `StubHttpTerminateHandler` (`tests/Benchmark/Stubs/`), which answers every request from the running benchmark's fixture (see [Benchmark Fixtures](#benchmark-fixtures)) and adds `Retry-After: 0`, so benchmarks measure the local CLI/PS pipeline only, never call Azure, and long-running operations complete without real polling. A request with no fixture entry fails the benchmark.
```

- [ ] **Step 2: README — project structure tree**

Below the `├── ChartGenerator.cs` line add:

```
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
```

- [ ] **Step 3: README — add a "Benchmark Fixtures" section and update "Adding a New Extension"**

Insert immediately before `## Adding a New Extension`:

````markdown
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

````

Replace step 3 of "Adding a New Extension":

```markdown
3. If the extension makes orchestrated/LRO calls that read response fields, add the
   minimal shape to `tests/Common/Stubs/StubResponseMappings.cs` + a fixture file.
```

with:

```markdown
3. Add `tests/Benchmark/Fixtures/<extension>/<method>.json` for every benchmark method
   and add the extension to `EveryBenchmarkMethodHasALoadableFixture` in
   `tests/Benchmark.Tests/BenchmarkFixtureTests.cs` (see [Benchmark Fixtures](#benchmark-fixtures)).
```

- [ ] **Step 4: Wiki — replace item 1 in `wiki/02-deep-dive/testing-benchmarking.md:57`**

Replace the paragraph starting `**1. Stub the terminating step at the DI level.**` with:

```markdown
**1. Stub the terminating step at the DI level.** `StubHttpTerminateHandler` (in `tests/Benchmark/Stubs/`) short-circuits every outgoing request so benchmarks never call Azure. Each benchmark method loads one fixture, `tests/Benchmark/Fixtures/<extension>/<method>.json`, mapping `"METHOD /path[?query]"` to a minimal response body for every call the command makes; host and `api-version` are ignored, and ARM paths are shortened to what follows `/providers` (or `/subscriptions/{sub}`). Every response carries `Retry-After: 0` so long-running-operation polling does not wait, and a request with no entry fails the benchmark. This lets orchestrated creates (e.g. Compute `vm create`: VNet -> NSG -> public IP -> NIC -> VM) run to completion under benchmark conditions (`tests/Benchmark/Stubs/StubHttpTerminateHandler.cs`).
```

- [ ] **Step 5: Scenario-testing spec — `eng-docs/spec/scenario-testing.md:130-131`**

Replace:

```markdown
   shared with the benchmarks, replacing their hand-written fixtures (`StubResponseMappings` and
   `Stubs/Fixtures/*.json`).
```

with:

```markdown
   shared with the benchmarks, replacing their hand-written fixtures
   (`tests/Benchmark/Fixtures/<extension>/<method>.json`).
```

- [ ] **Step 6: Check for stale references**

Run: `git grep -n -e StubResponseMappings -e "Stubs/Fixtures" -e "Common/Stubs/StubHttpTerminateHandler" -- . ":(exclude)docs/superpowers"`
Expected: no output.

- [ ] **Step 7: Commit**

```powershell
git add tests/Benchmark/README.md wiki/02-deep-dive/testing-benchmarking.md eng-docs/spec/scenario-testing.md
git commit -m "{Benchmark} Document per-benchmark stub fixtures"
```

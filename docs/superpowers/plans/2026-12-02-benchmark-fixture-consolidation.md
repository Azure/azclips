# Benchmark Fixture Consolidation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the global `StubResponseMappings` stub with one atomic fixture per benchmark, loaded by convention, for the Compute and KeyVault benchmarks.

**Architecture:** `BenchmarkBase` loads `tests/Benchmark/Fixtures/{extension}/{method}.json` once in `[GlobalSetup]` and registers a prebuilt `StubHttpTerminateHandler` wrapping it. The handler answers each request by its normalized `"METHOD /path?query"` key and throws on a miss. The handler moves from `tests/Common` into the Benchmark project; the old mappings, fixtures and stub-shape tests are deleted.

**Tech Stack:** .NET 10, BenchmarkDotNet 0.13.12, System.Text.Json, `System.Web.HttpUtility`.

**Spec:** `docs/superpowers/specs/2026-12-02-benchmark-fixture-consolidation-design.md`

## Global Constraints

- Fixture path: `tests/Benchmark/Fixtures/{camelCase(BenchmarkExtension)}/{camelCase(methodName)}.json`; CLI and PS share it.
- Fixture format: flat JSON object, key `"METHOD /path[?query]"`, value = response body. No headers in the format.
- Matching: method + path case-insensitive, trailing `/` trimmed, host ignored, `api-version` dropped, remaining query exact and order-insensitive.
- Every response: `200 OK`, `Retry-After: 0`.
- Missing fixture file -> `FileNotFoundException`. Unmatched request -> `InvalidOperationException` naming key and fixture file.
- Fixture bodies are byte-for-byte the bodies the old stub returned for the same request, so benchmark numbers do not shift.
- No verbose comments; code is self-documenting. One comment only: where headers would be added.
- Scope: Compute and KeyVault. Resources, ManagedServiceIdentity and FederatedIdentityCredential benchmarks fail at setup until migrated (accepted).
- No unit tests are added (user decision); verification is build + benchmark smoke runs.
- Full-solution builds need `-p:CopilotNpmRegistryUrl=https://packagefeedproxy.microsoft.io/npm/`.
- Commit titles use the `{Benchmark}` prefix.

## Captured requests

Recorded by running every Compute and KeyVault benchmark (CLI and PS issue identical requests). Keys below are already normalized; `{sub}` = `/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers`.

| Fixture | Keys |
|---|---|
| keyVault/setSecret | `PUT /secrets/bench-secret` |
| keyVault/getSecret | `GET /secrets/bench-secret` |
| keyVault/listSecrets | `GET /secrets?maxresults=1`, `GET /secrets?skiptoken=benchmark-next` |
| keyVault/createCertificate | `POST /certificates/bench-certificate/create`, `GET /certificates/bench-certificate/pending` |
| keyVault/getCertificate | `GET /certificates/bench-certificate` |
| keyVault/listCertificates | `GET /certificates?maxresults=1`, `GET /certificates?skiptoken=benchmark-next` |
| compute/listVirtualMachines | `GET {sub}/Microsoft.Compute/virtualMachines` |
| compute/getVirtualMachine | `GET {sub}/Microsoft.Compute/virtualMachines/bench-vm-get` |
| compute/createVirtualMachine | `GET` vnet `bench-vnet`; `PUT`+`GET` NSG `bench-vmNSG`; `PUT`+`GET` public IP `bench-vmPublicIP`; `PUT`+`GET` NIC `bench-vmVMNic`; `PUT`+`GET` VM `bench-vm`; `GET` VM `bench-vm?$expand=instanceView` |

## File Structure

| Action | Path | Responsibility |
|---|---|---|
| Create | `tests/Benchmark/Stubs/BenchmarkFixture.cs` | Load a fixture by convention; normalize keys; look up a request |
| Create | `tests/Benchmark/Stubs/StubHttpTerminateHandler.cs` | Answer requests from a `BenchmarkFixture` |
| Create | `tests/Benchmark/Fixtures/keyVault/*.json` (6) | KeyVault fixtures |
| Create | `tests/Benchmark/Fixtures/compute/*.json` (3) | Compute fixtures |
| Modify | `tests/Benchmark/BenchmarkBase.cs` | Load fixture, register handler instance |
| Modify | `tests/Benchmark/Benchmark.csproj` | Copy `Fixtures\**\*.json` |
| Modify | `tests/Benchmark/CLI/VirtualMachineBenchmarks.cs`, `tests/Benchmark/PS/VirtualMachineBenchmarks.cs` | Fixed resource names |
| Modify | `tests/Common/Tests.Common.csproj` | Drop `Stubs\Fixtures` content |
| Modify | `tests/Cli.Tests/IdentityExtensionTests.cs` | Drop two stub tests |
| Delete | `tests/Common/Stubs/StubResponseMappings.cs`, `tests/Common/Stubs/StubHttpTerminateHandler.cs`, `tests/Common/Stubs/Fixtures/*.json`, `tests/Cli.Tests/KeyVaultBenchmarkFixtureTests.cs` | Old global stub |
| Modify | `tests/Benchmark/README.md`, `wiki/02-deep-dive/testing-benchmarking.md`, `eng-docs/spec/scenario-testing.md` | Docs |

---

### Task 1: Per-benchmark fixture stub + KeyVault fixtures

**Files:**
- Create: `tests/Benchmark/Stubs/BenchmarkFixture.cs`
- Create: `tests/Benchmark/Stubs/StubHttpTerminateHandler.cs`
- Create: `tests/Benchmark/Fixtures/keyVault/{setSecret,getSecret,listSecrets,createCertificate,getCertificate,listCertificates}.json`
- Modify: `tests/Benchmark/BenchmarkBase.cs`
- Modify: `tests/Benchmark/Benchmark.csproj`
- Modify: `tests/Common/Tests.Common.csproj`
- Modify: `tests/Cli.Tests/IdentityExtensionTests.cs:19,718-761,766-767`
- Delete: `tests/Common/Stubs/StubResponseMappings.cs`, `tests/Common/Stubs/StubHttpTerminateHandler.cs`, `tests/Common/Stubs/Fixtures/` (all 5 files), `tests/Cli.Tests/KeyVaultBenchmarkFixtureTests.cs`

**Interfaces:**
- Produces:
  - `internal sealed class Benchmark.Stubs.BenchmarkFixture`
    - `static BenchmarkFixture Load(string extension, string method)`
    - `string FilePath { get; }`
    - `bool TryGetBody(HttpRequestMessage request, out string body)`
    - `static string KeyFor(HttpRequestMessage request)`
  - `internal sealed class Benchmark.Stubs.StubHttpTerminateHandler(BenchmarkFixture fixture) : IHttpTerminateHandler`

- [ ] **Step 1: Create `tests/Benchmark/Stubs/BenchmarkFixture.cs`**

```csharp
// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using System.Web;

namespace Benchmark.Stubs;

internal sealed class BenchmarkFixture
{
    private const string ApiVersion = "api-version";

    private readonly IReadOnlyDictionary<string, string> _bodies;

    private BenchmarkFixture(string filePath, IReadOnlyDictionary<string, string> bodies)
    {
        FilePath = filePath;
        _bodies = bodies;
    }

    public string FilePath { get; }

    public static BenchmarkFixture Load(string extension, string method)
    {
        var filePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", ToCamelCase(extension), ToCamelCase(method) + ".json");
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"No benchmark fixture for '{extension}.{method}'.", filePath);
        }

        using var document = JsonDocument.Parse(File.ReadAllText(filePath));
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

        var key = $"{method.ToUpperInvariant()} {path.TrimEnd('/')}";
        return normalizedQuery.Length == 0 ? key : $"{key}?{normalizedQuery}";
    }

    private static string ToCamelCase(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
```

- [ ] **Step 2: Create `tests/Benchmark/Stubs/StubHttpTerminateHandler.cs`**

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

- [ ] **Step 3: Wire the fixture into `tests/Benchmark/BenchmarkBase.cs`**

Add `using Benchmark.Stubs;` to the usings (keep `using Tests.Common.Stubs;` — `StubTelemetryService` still lives there).

Add a field below `private ClientMetadata _clientMetadata = null!;`:

```csharp
    private StubHttpTerminateHandler _httpTerminateHandler = null!;
```

In `InitializeCommon`, directly after `RepoRoot = RepoLocator.GetRepoRoot();`, add:

```csharp
        var benchmarkName = BenchmarkName.FromCommandLine();
        _httpTerminateHandler = new StubHttpTerminateHandler(
            BenchmarkFixture.Load(ExtensionName, benchmarkName[(benchmarkName.LastIndexOf('.') + 1)..]));
```

(`BenchmarkName` is in `Benchmark.Telemetry`, already imported. It returns e.g. `CLI.KeyVaultBenchmarks.SetSecret`.)

In `RegisterBenchmarkStubs`, replace:

```csharp
            services.AddSingleton<IHttpTerminateHandler, StubHttpTerminateHandler>();
```

with:

```csharp
            services.AddSingleton<IHttpTerminateHandler>(_httpTerminateHandler);
```

- [ ] **Step 4: Copy fixture subfolders in `tests/Benchmark/Benchmark.csproj`**

Replace:

```xml
    <Content Include="Fixtures\*.json">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
      <Link>Fixtures\%(Filename)%(Extension)</Link>
    </Content>
```

with:

```xml
    <Content Include="Fixtures\**\*.json">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
    </Content>
```

- [ ] **Step 5: Create the six KeyVault fixtures**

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

- [ ] **Step 6: Delete the old stub, fixtures and stub-shape tests**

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

- [ ] **Step 7: Build Release**

Run: `dotnet build -c Release azclips.slnx -p:CopilotNpmRegistryUrl=https://packagefeedproxy.microsoft.io/npm/ -v q -nologo`
Expected: `0 Error(s)`. Confirm `artifacts\Release\Benchmark\Fixtures\keyVault\setSecret.json` and `artifacts\Release\Benchmark\Fixtures\MsalCache.seed.json` exist (adjust the output folder if `Get-ChildItem -Recurse artifacts\Release -Filter setSecret.json` shows a different location).

- [ ] **Step 8: Run the remaining identity tests**

Run: `dotnet test tests\Cli.Tests\Cli.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~IdentityExtensionTests"`
Expected: PASS, and neither deleted test name appears.

- [ ] **Step 9: Smoke-run the KeyVault benchmarks**

Use the `validate-benchmarks` skill (lowers warmup/iteration counts in `CLIBenchmarkBase.cs` and `PSBenchmarkBase.cs` to 5 and restores them to 5000 afterward), scoped to KeyVault:

Run: `dotnet run --project tests\Benchmark\Benchmark.csproj -c Release --no-build -- --extension KeyVault`
Expected: 12 cases (6 CLI + 6 PS), each `Benchmark Process ... has exited with code 0`, no `has no entry for` in the output, overall exit code 0. Confirm `git diff --stat tests/Benchmark/CLI/CLIBenchmarkBase.cs tests/Benchmark/PS/PSBenchmarkBase.cs` is empty afterward.

- [ ] **Step 10: Commit**

```powershell
git add -A tests/Benchmark tests/Common tests/Cli.Tests
git commit -m "{Benchmark} Load one stub fixture per benchmark and migrate KeyVault"
```

---

### Task 2: Compute fixtures with fixed resource names

**Files:**
- Create: `tests/Benchmark/Fixtures/compute/{listVirtualMachines,getVirtualMachine,createVirtualMachine}.json`
- Modify: `tests/Benchmark/CLI/VirtualMachineBenchmarks.cs:20-41`
- Modify: `tests/Benchmark/PS/VirtualMachineBenchmarks.cs:21-44`

**Interfaces:**
- Consumes: `BenchmarkFixture.Load` convention from Task 1 (`Fixtures/compute/{camelCase(method)}.json`).

- [ ] **Step 1: Use fixed names in `tests/Benchmark/CLI/VirtualMachineBenchmarks.cs`**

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

- [ ] **Step 2: Use fixed names in `tests/Benchmark/PS/VirtualMachineBenchmarks.cs`**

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

- [ ] **Step 3: Create the three Compute fixtures**

`tests/Benchmark/Fixtures/compute/listVirtualMachines.json`:

```json
{
  "GET /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines": {}
}
```

`tests/Benchmark/Fixtures/compute/getVirtualMachine.json`:

```json
{
  "GET /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm-get": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm",
    "location": "eastus",
    "properties": { "provisioningState": "Succeeded" }
  }
}
```

`tests/Benchmark/Fixtures/compute/createVirtualMachine.json`:

```json
{
  "GET /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/virtualNetworks/bench-vnet": {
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
  "PUT /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/networkSecurityGroups/bench-vmNSG": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/networkSecurityGroups/bench-nsg"
  },
  "GET /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/networkSecurityGroups/bench-vmNSG": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/networkSecurityGroups/bench-nsg"
  },
  "PUT /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/publicIPAddresses/bench-vmPublicIP": {},
  "GET /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/publicIPAddresses/bench-vmPublicIP": {},
  "PUT /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/networkInterfaces/bench-vmVMNic": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/networkInterfaces/bench-nic"
  },
  "GET /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/networkInterfaces/bench-vmVMNic": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Network/networkInterfaces/bench-nic"
  },
  "PUT /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm",
    "location": "eastus",
    "properties": { "provisioningState": "Succeeded" }
  },
  "GET /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm",
    "location": "eastus",
    "properties": { "provisioningState": "Succeeded" }
  },
  "GET /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm?$expand=instanceView": {
    "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm",
    "location": "eastus",
    "properties": { "provisioningState": "Succeeded" }
  }
}
```

- [ ] **Step 4: Build the Benchmark project**

Run: `dotnet build tests\Benchmark\Benchmark.csproj -c Release -v q -nologo`
Expected: `0 Error(s)`.

- [ ] **Step 5: Smoke-run the Compute benchmarks**

Use the `validate-benchmarks` skill scoped to Compute:

Run: `dotnet run --project tests\Benchmark\Benchmark.csproj -c Release --no-build -- --extension Compute`
Expected: 6 cases (3 CLI + 3 PS), each exits with code 0, no `has no entry for` in the output, overall exit code 0. Iteration counts restored to 5000 afterward.

- [ ] **Step 6: Prove a miss fails loudly**

Temporarily delete the `$expand=instanceView` entry from `createVirtualMachine.json`, rebuild the Benchmark project, and rerun Step 5's command with lowered counts.
Expected: `CreateVirtualMachine` fails and the output contains `has no entry for 'GET /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/bench-rg/providers/Microsoft.Compute/virtualMachines/bench-vm?$expand=instanceView'`. Restore the entry with `git checkout -- tests/Benchmark/Fixtures/compute/createVirtualMachine.json` and restore iteration counts.

- [ ] **Step 7: Commit**

```powershell
git add -A tests/Benchmark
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
│   └── <extension>/<method>.json               # One HTTP stub fixture per benchmark method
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
- A pure processor benchmark has entries for one endpoint; an orchestrator benchmark has an entry for every call it makes.
- Keep bodies to the properties the command reads.
- A missing fixture fails benchmark setup; an unmatched request fails the benchmark with the missing key, so a new fixture is built by running the benchmark and adding each reported key.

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
   (see [Benchmark Fixtures](#benchmark-fixtures)).
```

- [ ] **Step 4: Wiki — replace item 1 in `wiki/02-deep-dive/testing-benchmarking.md:57`**

Replace the paragraph starting `**1. Stub the terminating step at the DI level.**` with:

```markdown
**1. Stub the terminating step at the DI level.** `StubHttpTerminateHandler` (in `tests/Benchmark/Stubs/`) short-circuits every outgoing request so benchmarks never call Azure. Each benchmark method loads one fixture, `tests/Benchmark/Fixtures/<extension>/<method>.json`, mapping `"METHOD /path[?query]"` to a minimal response body for every call the command makes; host and `api-version` are ignored. Every response carries `Retry-After: 0` so long-running-operation polling does not wait, and a request with no entry fails the benchmark. This lets orchestrated creates (e.g. Compute `vm create`: VNet -> NSG -> public IP -> NIC -> VM) run to completion under benchmark conditions (`tests/Benchmark/Stubs/StubHttpTerminateHandler.cs`).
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

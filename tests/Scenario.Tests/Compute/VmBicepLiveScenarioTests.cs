using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Compute.Models;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common.Stubs;
using Tests.Common.Utilities;
using Tests.Recording;
using Xunit.Abstractions;

namespace Scenario.Tests;

[Collection("Scenario Tests")]
public class VmBicepLiveScenarioTests(ITestOutputHelper output)
{
    private const string Prefix = "AZCLIPS_VM_BICEP_LIVE_";
    private const string VmName = "scenario-vm";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    [LiveVmFact]
    public async Task IndependentTemplateCreation_MatchesCurrentLiveCustomization()
    {
        string subscription = Required("SUBSCRIPTION");
        if (!Guid.TryParse(subscription, out _))
            throw new InvalidOperationException("The authorized live subscription must be a GUID.");
        string directGroup = Required("API_GROUP");
        string templateGroup = Required("TEMPLATE_GROUP");
        string reportPath = Path.GetFullPath(Required("REPORT"));
        string nonce = directGroup.Split('-')[^1];
        if (nonce.Length != 12 || !nonce.All(Uri.IsHexDigit) ||
            directGroup != $"scenario-vm-bicep-api-{nonce}" || templateGroup != $"scenario-vm-bicep-template-{nonce}")
            throw new InvalidOperationException("Live VM groups must be distinct, run-scoped, explicitly authorized names.");

        string password = "Ax!9" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        string[] directArguments = VmCreateScenarioTests.CliArgs(subscription, directGroup, password);
        string[] templateArguments = VmCreateScenarioTests.CliArgs(subscription, templateGroup, password);
        foreach (var (flag, expected) in new[]
        {
            ("--location", "westus2"), ("--size", "Standard_D2ds_v6"), ("--name", VmName),
            ("--image", "MicrosoftWindowsServer:WindowsServer:2022-datacenter-azure-edition:latest"),
        })
            Assert.Equal(expected, directArguments[Array.IndexOf(directArguments, flag) + 1]);

        var ownedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var failures = new List<Exception>();
        var report = new JsonObject
        {
            ["status"] = "Running", ["startedUtc"] = DateTimeOffset.UtcNow.ToString("O"),
            ["subscriptionId"] = subscription, ["location"] = "westus2", ["size"] = "Standard_D2ds_v6",
            ["apiGroup"] = directGroup, ["templateGroup"] = templateGroup, ["cleanup"] = new JsonObject(),
        };
        try
        {
            var directCapture = new RecordPlaybackInterceptor(RecorderMode.Record, new SessionRecord());
            VirtualMachine direct;
            using (var host = LiveHost(directCapture))
            using (var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(30)))
            {
                Assert.True(IsAbsent(host, subscription, directGroup, deadline.Token), "API group already exists; refusing ownership.");
                Assert.True(IsAbsent(host, subscription, templateGroup, deadline.Token), "Template group already exists; refusing ownership.");
                ownedGroups.Add(directGroup);
                CreateGroup(host, subscription, directGroup, deadline.Token);
                direct = AssertVm(host.RunCli(deadline.Token, directArguments));
                AssertOwnDetailedRead(host, direct, subscription, directGroup, deadline.Token);
                report["directOutput"] = JsonSerializer.SerializeToNode(direct, JsonOptions);
            }
            output.WriteLine("Direct API customization created the VM and matched its own detailed live read.");

            JsonObject capture = CaptureResources(directCapture.Sent, subscription, directGroup);
            JsonObject composed;
            using (var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5)))
            {
                string script = Path.Combine(RepoLocator.GetRepoRoot(), "toolkit", "tools", "typespec-bicep", "vm-live-compose.mjs");
                composed = JsonNode.Parse(await RunTool("node", [script], capture.ToJsonString(), deadline.Token))!.AsObject();
            }
            report["templateSha256"] = composed["templateSha256"]!.DeepClone();
            report["resourceInventory"] = new JsonArray(capture["resources"]!.AsArray().Select(resource =>
                (JsonNode)new JsonObject
                {
                    ["symbol"] = resource!["symbol"]!.DeepClone(), ["type"] = resource["type"]!.DeepClone(),
                    ["apiVersion"] = resource["apiVersion"]!.DeepClone(), ["name"] = resource["name"]!.DeepClone(),
                }).ToArray());
            report["edges"] = composed["edges"]!.DeepClone();
            var plan = new VmBicepCapturedPlan(composed["template"]!.AsObject(), composed["parameters"]!.AsObject(),
                templateArguments, "vm-bicep-live");
            var templateCapture = new RecordPlaybackInterceptor(RecorderMode.Record, new SessionRecord());
            VirtualMachine deployed;
            using (var host = LiveHost(templateCapture, plan))
            using (var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(30)))
            {
                Assert.True(IsAbsent(host, subscription, templateGroup, deadline.Token), "Template group appeared before creation.");
                ownedGroups.Add(templateGroup);
                CreateGroup(host, subscription, templateGroup, deadline.Token);
                deployed = AssertVm(host.RunCli(deadline.Token, templateArguments));
                AssertOwnDetailedRead(host, deployed, subscription, templateGroup, deadline.Token);
                report["templateOutput"] = JsonSerializer.SerializeToNode(deployed, JsonOptions);
                Assert.Single(templateCapture.Sent, request => request.Method == "PUT" &&
                    new Uri(request.Uri).AbsolutePath.Contains("/Microsoft.Resources/deployments/", StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(templateCapture.Sent, request => request.Method == "PUT" &&
                    !new Uri(request.Uri).AbsolutePath.EndsWith($"/resourcegroups/{templateGroup}", StringComparison.OrdinalIgnoreCase) &&
                    !new Uri(request.Uri).AbsolutePath.Contains("/Microsoft.Resources/deployments/", StringComparison.OrdinalIgnoreCase));
            }
            report["normalizedDifferences"] = CompareOutputs(direct, deployed, subscription, directGroup, templateGroup);
            output.WriteLine("Independent template creation matched its own detailed read and the complete normalized API output.");
        }
        catch (Exception error)
        {
            failures.Add(new InvalidOperationException(error.ToString().Replace(password, "[REDACTED]", StringComparison.Ordinal)));
        }
        finally
        {
            foreach (string group in new[] { directGroup, templateGroup })
            {
                try
                {
                    using var host = LiveHost(new RecordPlaybackInterceptor(RecorderMode.Record, new SessionRecord()));
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromMinutes(15));
                    if (ownedGroups.Contains(group))
                    {
                        try { host.RunCli(cleanup.Token, "group", "delete", "--subscription-id", subscription, "--name", group); }
                        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound)
                        {
                            output.WriteLine($"Owned group {group} was already absent.");
                        }
                    }
                    while (!IsAbsent(host, subscription, group, cleanup.Token))
                    {
                        if (!ownedGroups.Contains(group))
                            throw new InvalidOperationException($"Refusing to delete unowned existing group {group}.");
                        await Task.Delay(TimeSpan.FromSeconds(5), cleanup.Token);
                    }
                    report["cleanup"]![group] = "confirmed-absent";
                    output.WriteLine($"Confirmed owned test scope absent: {group}");
                }
                catch (Exception error)
                {
                    failures.Add(new InvalidOperationException($"Cleanup/absence verification failed for {group}: {error}"));
                    report["cleanup"]![group] = "failed";
                }
            }
        }
        report["status"] = failures.Count == 0 ? "Passed" : "Failed";
        report["completedUtc"] = DateTimeOffset.UtcNow.ToString("O");
        report["failures"] = new JsonArray(failures.Select(error => (JsonNode)JsonValue.Create(error.Message)!).ToArray());
        string json = report.ToJsonString(JsonOptions);
        if (json.Contains(password, StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to write a live VM report containing the administrator password.");
        File.WriteAllText(reportPath, json);
        if (failures.Count > 0) throw new AggregateException("Live VM parity or owned cleanup failed.", failures);
    }

    [Fact]
    public void LiveComparison_NormalizesOnlyOwnedIdentitiesAndAssignedValues()
    {
        var direct = SampleOutput("api", "203.0.113.1", "00-0D-3A-00-00-01");
        var deployed = SampleOutput("template", "203.0.113.2", "00-0D-3A-00-00-02");
        JsonArray differences = CompareOutputs(direct, deployed, "subscription", "api", "template");
        Assert.Equal(4, differences.Count);
        Assert.Contains(differences, entry => entry!.GetValue<string>() == "$.publicIps");
        Assert.Contains(differences, entry => entry!.GetValue<string>() == "$.macAddresses");
    }

    [Fact]
    public void LiveComparison_DoesNotHideProfileOrOutputShapeDifferences()
    {
        var direct = SampleOutput("api", "203.0.113.1", "00-0D-3A-00-00-01");
        var deployed = SampleOutput("template", "203.0.113.2", "00-0D-3A-00-00-02");
        deployed.Properties.HardwareProfile = new HardwareProfile("different-size");
        Assert.ThrowsAny<Exception>(() => CompareOutputs(direct, deployed, "subscription", "api", "template"));
        deployed.Properties.HardwareProfile = direct.Properties.HardwareProfile;
        deployed.Fqdns = null;
        Assert.ThrowsAny<Exception>(() => CompareOutputs(direct, deployed, "subscription", "api", "template"));
    }

    private static VirtualMachine SampleOutput(string group, string publicIp, string mac) => new()
    {
        Id = $"{Scope("subscription", group)}/providers/Microsoft.Compute/virtualMachines/{VmName}",
        Name = VmName, Location = "westus2", PublicIps = publicIp, PrivateIps = "10.0.0.4", MacAddresses = mac, Fqdns = "",
        Properties = new VirtualMachineProperties
        {
            HardwareProfile = new HardwareProfile("Standard_D2ds_v6"),
            NetworkProfile = new NetworkProfile
            {
                NetworkInterfaces = [new NetworkInterfaceReference
                {
                    Id = $"{Scope("subscription", group)}/providers/Microsoft.Network/networkInterfaces/{VmName}VMNic",
                }],
            },
        },
    };

    private static JsonArray CompareOutputs(VirtualMachine direct, VirtualMachine deployed, string subscription,
        string directGroup, string templateGroup)
    {
        JsonObject Normalize(VirtualMachine vm, string group, out Dictionary<string, string> originals)
        {
            originals = new Dictionary<string, string>();
            string scope = Scope(subscription, group);
            Assert.Equal($"{scope}/providers/Microsoft.Compute/virtualMachines/{VmName}", vm.Id, ignoreCase: true);
            var nic = Assert.Single(vm.Properties.NetworkProfile.NetworkInterfaces);
            Assert.Equal($"{scope}/providers/Microsoft.Network/networkInterfaces/{VmName}VMNic", nic.Id, ignoreCase: true);
            var node = JsonSerializer.SerializeToNode(vm, JsonOptions)!.AsObject();
            originals["$.id"] = vm.Id;
            originals["$.properties.networkProfile.networkInterfaces[0].id"] = nic.Id;
            node["id"] = "<owned-vm>";
            node["properties"]!["networkProfile"]!["networkInterfaces"]![0]!["id"] = "<owned-nic>";
            foreach (var (field, value) in new[] { ("publicIps", vm.PublicIps), ("privateIps", vm.PrivateIps) })
            {
                Assert.NotNull(value);
                Assert.Equal(4, IPAddress.Parse(value).GetAddressBytes().Length);
                if (field == "privateIps") Assert.StartsWith("10.0.0.", value);
                originals[$"$.{field}"] = value;
                node[field] = $"<assigned-{field}>";
            }
            Assert.NotNull(vm.MacAddresses);
            Assert.Equal(6, PhysicalAddress.Parse(vm.MacAddresses).GetAddressBytes().Length);
            originals["$.macAddresses"] = vm.MacAddresses;
            node["macAddresses"] = "<assigned-mac>";
            return node;
        }
        JsonObject normalizedDirect = Normalize(direct, directGroup, out var directValues);
        JsonObject normalizedTemplate = Normalize(deployed, templateGroup, out var templateValues);
        Assert.True(JsonNode.DeepEquals(normalizedDirect, normalizedTemplate),
            "Complete live outputs differ outside the explicit owned-ID/IP/MAC normalization.");
        Assert.Equal(normalizedDirect.ToJsonString(JsonOptions), normalizedTemplate.ToJsonString(JsonOptions));
        return new JsonArray(directValues.Where(pair => pair.Value != templateValues[pair.Key])
            .Select(pair => (JsonNode)JsonValue.Create(pair.Key)!).ToArray());
    }

    private static VirtualMachine AssertVm(IReadOnlyList<object> outputs)
    {
        var vm = Assert.IsType<VirtualMachine>(Assert.Single(outputs));
        Assert.Equal(VmName, vm.Name);
        Assert.Equal("westus2", vm.Location);
        Assert.Equal("Standard_D2ds_v6", vm.Properties.HardwareProfile.VmSize);
        Assert.Equal("Succeeded", vm.Properties.ProvisioningState);
        Assert.Equal("VM running", vm.PowerState);
        Assert.Equal("", vm.Fqdns);
        Assert.Null(vm.Properties.OSProfile.AdminPassword);
        Assert.Null(vm.Properties.InstanceView);
        return vm;
    }

    internal static void AssertOwnDetailedRead(ScenarioHost host, VirtualMachine created, string subscription, string group,
        CancellationToken cancellationToken)
    {
        var shown = AssertVm(host.RunCli(cancellationToken, "vm", "show", "--subscription-id", subscription,
            "--resource-group", group, "--name", VmName, "--show-details"));
        Assert.Equal(JsonSerializer.Serialize(created, JsonOptions), JsonSerializer.Serialize(shown, JsonOptions));
    }

    internal static JsonObject CaptureResources(IReadOnlyList<CapturedHttpRequest> requests, string subscription, string group)
    {
        var resources = new List<JsonObject>();
        var symbols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Microsoft.Compute/virtualMachines"] = "vm", ["Microsoft.Network/networkInterfaces"] = "nic",
            ["Microsoft.Network/virtualNetworks"] = "vnet", ["Microsoft.Network/networkSecurityGroups"] = "nsg",
            ["Microsoft.Network/publicIPAddresses"] = "publicIp",
        };
        foreach (var request in requests.Where(request => request.Method == "PUT"))
        {
            var uri = new Uri(request.Uri);
            string[] parts = uri.AbsolutePath.Trim('/').Split('/');
            if (parts.Length == 4) continue;
            Assert.Equal(8, parts.Length);
            Assert.StartsWith(Scope(subscription, group) + "/providers/", uri.AbsolutePath, StringComparison.OrdinalIgnoreCase);
            string type = $"{parts[5]}/{parts[6]}";
            if (!symbols.TryGetValue(type, out string? symbol))
                throw new InvalidOperationException($"Unqualified live resource mutation: {type}");
            resources.Add(new JsonObject
            {
                ["symbol"] = symbol, ["type"] = type, ["name"] = Uri.UnescapeDataString(parts[7]),
                ["apiVersion"] = System.Web.HttpUtility.ParseQueryString(uri.Query)["api-version"],
                ["body"] = JsonNode.Parse(request.Body ?? throw new InvalidOperationException("Captured PUT has no body.")),
            });
        }
        Assert.Equal(5, resources.Count);
        return new JsonObject
        {
            ["subscriptionId"] = subscription, ["resourceGroup"] = group,
            ["resources"] = new JsonArray(resources.OrderBy(resource => resource["symbol"]!.GetValue<string>(), StringComparer.Ordinal)
                .Select(resource => (JsonNode)resource).ToArray()),
        };
    }

    internal static ScenarioHost LiveHost(RecordPlaybackInterceptor interceptor, VmBicepCapturedPlan? plan = null,
        HttpMessageHandler? backend = null)
    {
        var extension = ExtensionUnderTest.Compute with
        {
            Assembly = plan is null ? ExtensionUnderTest.Compute.Assembly : typeof(ExtensionIndex).Assembly,
            RegisterServices = services =>
            {
                services.AddSingleton<IAuthService, AzureCliLiveAuth>();
                services.AddSingleton<IProfileService>(new StubProfileService());
                if (plan is not null) services.AddSingleton(new VmBicepOutputOptions("LiveCaptured", plan));
            },
        };
        return new ScenarioHost(ClientType.CLI, interceptor, backend, useLiveAuth: true,
            extensions: [extension, ExtensionUnderTest.Resources]);
    }

    internal static void CreateGroup(ScenarioHost host, string subscription, string group, CancellationToken token) =>
        host.RunCli(token, "group", "create", "--subscription-id", subscription, "--name", group, "--location", "westus2");

    internal static bool IsAbsent(ScenarioHost host, string subscription, string group, CancellationToken token)
    {
        try { host.RunCli(token, "group", "show", "--subscription-id", subscription, "--name", group); }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound) { return true; }
        return false;
    }

    private static string Scope(string subscription, string group) => $"/subscriptions/{subscription}/resourceGroups/{group}";
    private static string Required(string name) => Environment.GetEnvironmentVariable(Prefix + name)
        ?? throw new InvalidOperationException($"Required authorized live-test input '{Prefix + name}' is missing.");

    internal static async Task<string> RunTool(string executable, string[] arguments, string? input, CancellationToken token)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, RedirectStandardInput = input is not null,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = RepoLocator.GetRepoRoot(),
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {executable}.");
        try
        {
            Task<string> stdout = process.StandardOutput.ReadToEndAsync(token);
            Task<string> stderr = process.StandardError.ReadToEndAsync(token);
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), token);
                process.StandardInput.Close();
            }
            await process.WaitForExitAsync(token);
            string errors = await stderr;
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"{executable} failed ({process.ExitCode}): {errors}");
            return await stdout;
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }

    private sealed class AzureCliLiveAuth : StubAuthService
    {
        private AuthResult? cached;
        public AzureCliLiveAuth() { }

        protected override async Task<AuthResult> AcquireTokenAsync(string[]? scopes, string? tenantId, CancellationToken cancellationToken)
        {
            if (cached is not null && cached.ExpiresOn > DateTimeOffset.UtcNow.AddMinutes(5)) return cached;
            string subscription = Required("SUBSCRIPTION");
            if (!Guid.TryParse(subscription, out _)) throw new InvalidOperationException("Invalid authorized subscription.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            string command = $"az account get-access-token --subscription {subscription} --resource https://management.azure.com/ --output json";
            string json = await RunTool(Environment.GetEnvironmentVariable("ComSpec")
                ?? throw new InvalidOperationException("Windows command processor is unavailable."),
                ["/d", "/c", command], null, timeout.Token);
            JsonObject token = JsonNode.Parse(json)!.AsObject();
            if (!string.Equals(token["subscription"]!.GetValue<string>(), subscription, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Azure CLI returned a token for a different subscription.");
            cached = new AuthResult
            {
                AccessToken = token["accessToken"]!.GetValue<string>(),
                ExpiresOn = DateTimeOffset.FromUnixTimeSeconds(token["expires_on"]!.GetValue<long>()),
                TenantId = token["tenant"]!.GetValue<string>(), Scopes = scopes ?? [],
            };
            return cached;
        }
    }

    private sealed class LiveVmFactAttribute : FactAttribute
    {
        public LiveVmFactAttribute()
        {
            if (Environment.GetEnvironmentVariable(Prefix + "AUTHORIZED") != "1")
                Skip = "Requires explicit subscription/SKU/cost/two-owned-group provisioning and cleanup authorization.";
        }
    }
}

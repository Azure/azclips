using System.Collections;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;
using Core.Abstractions;
using Microsoft.Azure.Azclips.Cmdlets.Compute;
using Microsoft.Azure.Azclips.Extensions.Compute.Models;
using Microsoft.Extensions.DependencyInjection;
using Tests.Recording;

namespace Scenario.Tests;

[Collection("Scenario Tests")]
public class VmBicepCompositionTests
{
    private const string Subscription = "00000000-0000-0000-0000-000000000000";
    private const string Group = "vm-template-poc";
    private const string Prefix = $"/subscriptions/{Subscription}/resourceGroups/{Group}/providers/Microsoft.Network/";

    [Theory]
    [InlineData("NewWindows", ClientType.CLI)]
    [InlineData("NewLinux", ClientType.CLI)]
    [InlineData("ExistingNic", ClientType.CLI)]
    [InlineData("ExistingDependencies", ClientType.CLI)]
    [InlineData("NewWindows", ClientType.PowerShell)]
    [InlineData("NewLinux", ClientType.PowerShell)]
    [InlineData("ExistingNic", ClientType.PowerShell)]
    [InlineData("ExistingDependencies", ClientType.PowerShell)]
    public void TemplateDeployment_MatchesCompleteCustomizationOutput(string scenario, ClientType surface)
    {
        VirtualMachine direct = RunOutputScenario(scenario, surface, templateBased: false);
        VirtualMachine deployed = RunOutputScenario(scenario, surface, templateBased: true);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(direct, options),
            JsonSerializer.SerializeToNode(deployed, options)), "Complete returned VM objects differ.");
        Assert.Equal(JsonSerializer.Serialize(direct, options), JsonSerializer.Serialize(deployed, options));
        Assert.Equal("Succeeded", deployed.Properties.ProvisioningState);
        Assert.Equal("VM running", deployed.PowerState);
        Assert.Equal("10.0.0.4", deployed.PrivateIps);
        Assert.Equal("00-0D-3A-00-00-01", deployed.MacAddresses);
        Assert.Equal(scenario == "ExistingNic" ? "" : "203.0.113.42", deployed.PublicIps);
        string publicIpName = scenario == "ExistingDependencies" ? "existing-pip" : "poc-vmPublicIP";
        Assert.Equal(scenario == "ExistingNic" ? "" : $"{publicIpName}.offline-poc.example", deployed.Fqdns);
        Assert.Null(deployed.Properties.InstanceView);
        Assert.Null(deployed.Properties.OSProfile.AdminPassword);
        Assert.DoesNotContain("Synthetic-Offline-Only!42", JsonSerializer.Serialize(deployed, options));
        Assert.Null(deployed.OsName);
    }

    [Theory]
    [InlineData("DeploymentFailed")]
    [InlineData("FinalVmGetForbidden")]
    [InlineData("FinalVmGetEmpty")]
    [InlineData("FinalVmGetDifferentResource")]
    [InlineData("NicGetForbidden")]
    [InlineData("PublicIpGetForbidden")]
    public void TemplateOutputFailures_EmitNoVmOrDirectCreateFallback(string fault)
    {
        using var backend = new CaptureBackend("NewWindows", detailedResponses: true, templateBased: true, fault);
        using var host = new ScenarioHost(ClientType.CLI,
            new RecordPlaybackInterceptor(RecorderMode.Record, new SessionRecord()),
            backend, extensions: [OutputFixture("NewWindows")]);
        Exception error = Assert.ThrowsAny<Exception>(() => host.RunCli(CapturedArguments("NewWindows")));
        if (fault == "DeploymentFailed")
            Assert.Contains("Long running operation failed", error.Message);
        else if (fault is "FinalVmGetForbidden" or "NicGetForbidden" or "PublicIpGetForbidden")
            Assert.Equal(HttpStatusCode.Forbidden, Assert.IsType<HttpRequestException>(error).StatusCode);
        else
            Assert.Contains(fault == "FinalVmGetEmpty" ? "returned no resource" : "different resource",
                Assert.IsType<InvalidOperationException>(error).Message);
        Assert.Empty(host.Outputs);
        Assert.Empty(backend.Writes);
        Assert.Equal(1, backend.SubmissionCount);
        Assert.Equal(1, backend.PollCount);
        Assert.DoesNotContain(backend.Requests, request => request.StartsWith("DELETE ", StringComparison.Ordinal));
        if (fault == "DeploymentFailed")
            Assert.DoesNotContain(backend.Requests, request => request.Contains("/Microsoft.Compute/virtualMachines/", StringComparison.Ordinal));
    }

    [Fact]
    public void CapturedPlan_UsesExplicitInputsAndRejectsMissingParametersBeforeHttp()
    {
        var (template, parameters) = VmBicepFixtureAssets.Load("NewWindows");
        var plan = new VmBicepCapturedPlan(template, parameters, CapturedArguments("NewWindows"), "vm-template-output-poc");
        var extension = OutputFixture("NewWindows") with
        {
            RegisterServices = services => services.AddSingleton(new VmBicepOutputOptions("Captured", plan)),
        };
        using var backend = new CaptureBackend("NewWindows", detailedResponses: true, templateBased: true);
        using var host = new ScenarioHost(ClientType.CLI,
            new RecordPlaybackInterceptor(RecorderMode.Record, new SessionRecord()), backend, extensions: [extension]);
        var vm = Assert.IsType<VirtualMachine>(Assert.Single(host.RunCli(CapturedArguments("NewWindows"))));
        Assert.Equal("poc-vm", vm.Name);
        Assert.Equal(1, backend.SubmissionCount);
        int requests = backend.Requests.Count;
        parameters.Remove("vm_location");
        var error = Assert.Throws<InvalidInputException>(() => host.RunCli(CapturedArguments("NewWindows")));
        Assert.Contains("vm_location", error.Message);
        Assert.Equal(requests, backend.Requests.Count);
        Assert.Empty(host.Outputs);
        parameters["vm_location"] = new JsonObject { ["value"] = null };
        error = Assert.Throws<InvalidInputException>(() => host.RunCli(CapturedArguments("NewWindows")));
        Assert.Contains("does not accept a null value", error.Message);
        Assert.Equal(requests, backend.Requests.Count);
    }

    [Theory]
    [InlineData("--size", "Standard_D4s_v5")]
    [InlineData("--admin-password", "Different-Synthetic-Only!42")]
    [InlineData("--zone", "1")]
    [InlineData("--tags", "Owner=different")]
    public void OutputFixture_RejectsInputsOutsideCapturedPlanBeforeAnyHttp(string flag, string value)
    {
        using var backend = new CaptureBackend("NewWindows", detailedResponses: true, templateBased: true);
        using var host = new ScenarioHost(ClientType.CLI,
            new RecordPlaybackInterceptor(RecorderMode.Record, new SessionRecord()),
            backend, extensions: [OutputFixture("NewWindows")]);
        string[] arguments = CapturedArguments("NewWindows");
        int index = Array.IndexOf(arguments, flag);
        if (index >= 0)
            arguments[index + 1] = value;
        else
            arguments = [.. arguments, flag, value];
        var error = Assert.Throws<InvalidInputException>(() => host.RunCli(arguments));
        Assert.Contains("fixed captured plans", error.Message);
        Assert.Empty(backend.Requests);
        Assert.Empty(host.Outputs);
    }

    private static VirtualMachine RunOutputScenario(string scenario, ClientType surface, bool templateBased)
    {
        using var backend = new CaptureBackend(scenario, detailedResponses: true, templateBased);
        using var host = new ScenarioHost(surface,
            new RecordPlaybackInterceptor(RecorderMode.Record, new SessionRecord()),
            backend, extensions: [templateBased ? OutputFixture(scenario) : ExtensionUnderTest.Compute]);
        IReadOnlyList<object> output = surface == ClientType.CLI
            ? host.RunCli(CapturedArguments(scenario))
            : host.RunPowerShellCmdlet<NewVMCmdlet>(PowerShellParameters(scenario));
        var vm = Assert.IsType<VirtualMachine>(Assert.Single(output));
        Assert.Equal("poc-vm", vm.Name);
        Assert.Equal(templateBased ? 1 : 0, backend.SubmissionCount);
        Assert.Equal(templateBased ? 1 : 0, backend.PollCount);
        int resourceCount = scenario == "ExistingNic" ? 1 : scenario == "ExistingDependencies" ? 2 : 5;
        Assert.Equal(templateBased ? 0 : resourceCount, backend.Writes.Count);
        Assert.Equal(1, backend.DetailedVmReadCount);
        Assert.EndsWith(scenario == "ExistingNic" ? "/networkInterfaces/existing-nic" :
            scenario == "ExistingDependencies" ? "/publicIPAddresses/existing-pip" : "/publicIPAddresses/poc-vmPublicIP",
            backend.Requests[^1]);
        return vm;
    }

    private static ExtensionUnderTest OutputFixture(string scenario) => ExtensionUnderTest.Compute with
    {
        Assembly = typeof(ExtensionIndex).Assembly,
        RegisterServices = services => services.AddSingleton(new VmBicepOutputOptions(scenario)),
    };

    private static string[] CapturedArguments(string scenario) =>
        VmBicepFixtureAssets.Read("VmBicepNormalizedRequests.json")["scenarios"]![scenario]!["arguments"]!.Deserialize<string[]>()!;

    private static Dictionary<string, object> PowerShellParameters(string scenario)
    {
        var parameters = new Dictionary<string, object>
        {
            ["SubscriptionId"] = Subscription, ["ResourceGroupName"] = Group, ["Name"] = "poc-vm",
            ["Location"] = "australiaeast", ["VmSize"] = "Standard_D2s_v5", ["AdminUsername"] = "pocuser",
            ["Tags"] = new Hashtable { ["Owner"] = "offline-poc" }, ["StorageSku"] = "Premium_LRS",
            ["OSDiskDeleteOption"] = "Delete",
        };
        if (scenario == "NewLinux")
        {
            parameters["Image"] = "Canonical:0001-com-ubuntu-server-jammy:22_04-lts-gen2:1.0.0";
            parameters["SshKeyValues"] = new[] { "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA offline-poc" };
        }
        else
            parameters["AdminPassword"] = "Synthetic-Offline-Only!42";
        if (scenario == "ExistingNic")
            parameters["NetworkInterfaceId"] = new[] { Prefix + "networkInterfaces/existing-nic" };
        else
            parameters["VirtualNetworkName"] = "poc-vnet";
        if (scenario == "ExistingDependencies")
        {
            parameters["SecurityGroupName"] = Prefix + "networkSecurityGroups/existing-nsg";
            parameters["PublicIpAddressName"] = Prefix + "publicIPAddresses/existing-pip";
        }
        return parameters;
    }

    [Fact]
    public void ExistingCustomization_MatchesNormalizedTemplateInputs()
    {
        var scenarios = new JsonObject();
        foreach (string scenario in new[] { "NewWindows", "NewLinux", "ExistingNic", "ExistingDependencies" })
        {
            using var backend = new CaptureBackend(scenario);
            using var host = new ScenarioHost(ClientType.CLI,
                new RecordPlaybackInterceptor(RecorderMode.Record, new SessionRecord()),
                backend, extensions: [ExtensionUnderTest.Compute]);
            List<string> arguments =
            [
                "vm", "create", "--subscription-id", Subscription, "--resource-group", Group,
                "--name", "poc-vm", "--location", "australiaeast", "--size", "Standard_D2s_v5",
                "--admin-username", "pocuser", "--tags", "Owner=offline-poc", "--storage-sku", "Premium_LRS",
                "--os-disk-delete-option", "Delete",
            ];
            if (scenario == "NewLinux")
                arguments.AddRange(["--image", "Canonical:0001-com-ubuntu-server-jammy:22_04-lts-gen2:1.0.0",
                    "--ssh-key-values", "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA offline-poc"]);
            else
                arguments.AddRange(["--admin-password", "Synthetic-Offline-Only!42"]);
            if (scenario == "ExistingNic")
                arguments.AddRange(["--nics", Prefix + "networkInterfaces/existing-nic"]);
            else
                arguments.AddRange(["--virtual-network-name", "poc-vnet"]);
            if (scenario == "ExistingDependencies")
                arguments.AddRange(["--nsg", Prefix + "networkSecurityGroups/existing-nsg",
                    "--public-ip-address", Prefix + "publicIPAddresses/existing-pip"]);

            var vm = Assert.IsType<VirtualMachine>(Assert.Single(host.RunCli(arguments.ToArray())));
            Assert.Equal("poc-vm", vm.Name);
            int expected = scenario == "ExistingNic" ? 1 : scenario == "ExistingDependencies" ? 2 : 5;
            Assert.Equal(expected, backend.Writes.Count);
            scenarios[scenario] = new JsonObject
            {
                ["arguments"] = JsonSerializer.SerializeToNode(arguments),
                ["existingResources"] = JsonSerializer.SerializeToNode(backend.ExistingResourceIds.Order(StringComparer.Ordinal)),
                ["resources"] = new JsonArray(backend.Writes.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => (JsonNode)pair.Value).ToArray()),
            };
        }
        var actual = new JsonObject
        {
            ["schemaVersion"] = "1.0.0",
            ["subscriptionId"] = Subscription,
            ["resourceGroup"] = Group,
            ["location"] = "australiaeast",
            ["scenarios"] = scenarios,
        };
        string? capture = Environment.GetEnvironmentVariable("AZCLIPS_VM_CAPTURE_FILE");
        if (capture is not null)
        {
            File.WriteAllText(Path.GetFullPath(capture),
                actual.ToJsonString(new JsonSerializerOptions { WriteIndented = true }).ReplaceLineEndings("\n") + "\n");
            return;
        }
        using Stream stream = typeof(VmBicepCompositionTests).Assembly.GetManifestResourceStream("VmBicepNormalizedRequests.json")
            ?? throw new InvalidOperationException("The generated VM normalization baseline is missing.");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(stream), actual), "VM customization changed; regenerate and review the offline baseline.");
    }

    private sealed class CaptureBackend : HttpMessageHandler
    {
        private readonly ConcurrentDictionary<string, JsonObject> resources = new(StringComparer.OrdinalIgnoreCase);
        private readonly string scenario;
        private readonly bool detailedResponses;
        private readonly bool templateBased;
        private readonly string? fault;
        private const string DeploymentPath = $"/subscriptions/{Subscription}/resourceGroups/{Group}/providers/Microsoft.Resources/deployments/vm-template-output-poc";
        private const string OperationPath = DeploymentPath + "/operations/offline-output";
        internal ConcurrentDictionary<string, JsonObject> Writes { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal List<string> ExistingResourceIds { get; } = [];
        internal List<string> Requests { get; } = [];
        internal int SubmissionCount { get; private set; }
        internal int PollCount { get; private set; }
        internal int DetailedVmReadCount { get; private set; }

        internal CaptureBackend(string scenario, bool detailedResponses = false, bool templateBased = false, string? fault = null)
        {
            this.scenario = scenario;
            this.detailedResponses = detailedResponses;
            this.templateBased = templateBased;
            this.fault = fault;
            if (scenario == "ExistingNic")
                Seed("networkInterfaces/existing-nic", new JsonObject
                {
                    ["ipConfigurations"] = detailedResponses
                        ? new JsonArray(new JsonObject { ["name"] = "existing-ipconfig", ["properties"] = new JsonObject() })
                        : new JsonArray(),
                });
            if (scenario == "ExistingDependencies")
            {
                Seed("networkSecurityGroups/existing-nsg", new JsonObject());
                Seed("publicIPAddresses/existing-pip", new JsonObject());
                Seed("virtualNetworks/poc-vnet", new JsonObject
                {
                    ["subnets"] = new JsonArray(new JsonObject
                    {
                        ["name"] = "default", ["id"] = Prefix + "virtualNetworks/poc-vnet/subnets/default",
                        ["properties"] = new JsonObject(),
                    }),
                });
                ExistingResourceIds.Add(Prefix + "virtualNetworks/poc-vnet/subnets/default");
            }
        }

        private void Seed(string suffix, JsonObject properties)
        {
            ExistingResourceIds.Add(Prefix + suffix);
            Store(Prefix + suffix, new JsonObject
            {
                ["id"] = Prefix + suffix, ["name"] = suffix.Split('/').Last(), ["properties"] = properties,
            });
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
            Requests.Add($"{request.Method} {path}");
            if (templateBased && path.Equals(DeploymentPath, StringComparison.OrdinalIgnoreCase))
            {
                if (request.Method == HttpMethod.Put)
                {
                    Assert.Equal(0, SubmissionCount++);
                    var submitted = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!["properties"]!;
                    var (template, parameters) = VmBicepFixtureAssets.Load(scenario);
                    Assert.Equal("Incremental", submitted["mode"]!.GetValue<string>());
                    Assert.True(JsonNode.DeepEquals(template, submitted["template"]), "Deployment did not submit the pinned compiled ARM.");
                    Assert.True(JsonNode.DeepEquals(parameters, submitted["parameters"]), "Deployment changed the snapshot parameter input.");
                    var accepted = Json("""{"properties":{"provisioningState":"Accepted"}}""", HttpStatusCode.Accepted);
                    accepted.Headers.Add("Azure-AsyncOperation", $"https://management.azure.com{OperationPath}?api-version=2025-04-01");
                    return accepted;
                }
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal(1, PollCount);
                return Json(JsonSerializer.Serialize(new
                {
                    id = DeploymentPath, name = "vm-template-output-poc",
                    properties = new
                    {
                        provisioningState = "Succeeded",
                        outputs = new { deploymentOnly = new { type = "string", value = "not-a-vm" } },
                    },
                }));
            }
            if (templateBased && path.Equals(OperationPath, StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal(0, PollCount++);
                if (fault == "DeploymentFailed")
                    return Json("""{"status":"Failed","error":{"code":"OfflineDeploymentFailure","message":"Synthetic deployment failure."}}""");
                MaterializeDeployment();
                return Json("""{"status":"Succeeded"}""");
            }
            if (request.Method == HttpMethod.Get && path.Contains("/publishers/", StringComparison.Ordinal))
                return Json("""{"name":"1.0.0","properties":{"osDiskImage":{"operatingSystem":"Linux"},"hyperVGeneration":"V2","features":[{"name":"SecurityType","value":"TrustedLaunchSupported"}]}}""");
            Assert.StartsWith($"/subscriptions/{Subscription}/resourceGroups/{Group}/providers/", path);
            if (request.Method == HttpMethod.Put)
            {
                Assert.False(templateBased, "A template-backed command must not fall back to direct resource PUTs.");
                string[] segments = path.Split('/');
                string type = segments[6] + "/" + segments[7];
                string symbol = segments[7] switch
                {
                    "virtualNetworks" => "vnet",
                    "networkSecurityGroups" => "nsg",
                    "publicIPAddresses" => "publicIp",
                    "networkInterfaces" => "nic",
                    "virtualMachines" => "vm",
                    _ => throw new InvalidOperationException($"Unexpected mutation: {request.Method} {path}"),
                };
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
                Assert.True(Writes.TryAdd(symbol, new JsonObject
                {
                    ["symbol"] = symbol, ["type"] = type, ["name"] = segments[8],
                    ["apiVersion"] = request.RequestUri.Query["?api-version=".Length..],
                    ["body"] = body.DeepClone(),
                }));
                body["id"] = path;
                body["name"] = segments[8];
                body["type"] = type;
                if (symbol == "vnet")
                    foreach (JsonNode? subnet in body["properties"]!["subnets"]!.AsArray())
                        subnet!["id"] = $"{path}/subnets/{subnet["name"]!.GetValue<string>()}";
                Store(path, body);
                return Json(body.ToJsonString());
            }
            Assert.Equal(HttpMethod.Get, request.Method);
            if (detailedResponses && path.Contains("/Microsoft.Compute/virtualMachines/", StringComparison.Ordinal))
            {
                string? expand = HttpUtility.ParseQueryString(request.RequestUri.Query)["$expand"];
                if (expand is null)
                {
                    Assert.False(templateBased, "The template output path must request VM details.");
                    JsonObject plain = resources[path].DeepClone().AsObject();
                    plain["properties"]!.AsObject().Remove("instanceView");
                    return Json(plain.ToJsonString());
                }
                Assert.Equal("instanceView", expand);
                DetailedVmReadCount++;
                if (fault == "FinalVmGetForbidden") return Json("{}", HttpStatusCode.Forbidden);
                if (fault == "FinalVmGetEmpty") return Json("null");
                if (fault == "FinalVmGetDifferentResource")
                {
                    JsonObject wrong = resources[path].DeepClone().AsObject();
                    wrong["id"] = path + "-different";
                    return Json(wrong.ToJsonString());
                }
            }
            if ((fault == "NicGetForbidden" && path.Contains("/networkInterfaces/", StringComparison.Ordinal)) ||
                (fault == "PublicIpGetForbidden" && path.Contains("/publicIPAddresses/", StringComparison.Ordinal)))
                return Json("{}", HttpStatusCode.Forbidden);
            if (resources.TryGetValue(path, out JsonObject? resource))
                return Json(resource.ToJsonString());
            Assert.EndsWith("/Microsoft.Network/virtualNetworks/poc-vnet", path);
            return Json("""{"error":{"code":"ResourceNotFound"}}""", HttpStatusCode.NotFound);
        }

        private void MaterializeDeployment()
        {
            var (_, parameters) = VmBicepFixtureAssets.Load(scenario);
            JsonNode snapshot = VmBicepFixtureAssets.Read("VmComposition.Snapshots.json")["cases"]![scenario]!;
            Assert.Empty(snapshot["diagnostics"]!.AsArray());
            foreach (JsonNode? predicted in snapshot["predictedResources"]!.AsArray())
            {
                JsonObject body = predicted!.DeepClone().AsObject();
                string id = body["id"]!.GetValue<string>();
                Assert.DoesNotContain(id, ExistingResourceIds);
                body.Remove("apiVersion");
                if (body["type"]!.GetValue<string>() == "Microsoft.Compute/virtualMachines")
                {
                    Assert.Equal("[parameters('vm_properties_osProfile')]", body["properties"]!["osProfile"]!.GetValue<string>());
                    // The independent evaluator leaves secure parameters unresolved; simulate only ARM's binding here.
                    body["properties"]!["osProfile"] = parameters["vm_properties_osProfile"]!["value"]!.DeepClone();
                }
                Store(id, body);
            }
        }

        private void Store(string path, JsonObject body)
        {
            if (detailedResponses)
            {
                JsonObject properties = body["properties"]!.AsObject();
                properties["provisioningState"] = "Succeeded";
                if (path.Contains("/Microsoft.Compute/virtualMachines/", StringComparison.Ordinal))
                {
                    properties["osProfile"]!.AsObject().Remove("adminPassword");
                    properties["instanceView"] = JsonNode.Parse("""
                        {"statuses":[{"code":"ProvisioningState/succeeded","displayStatus":"Provisioning succeeded"},
                        {"code":"PowerState/running","displayStatus":"VM running"}],"osName":"Offline test OS","osVersion":"1.0"}
                        """);
                }
                if (path.Contains("/networkInterfaces/", StringComparison.Ordinal))
                {
                    properties["macAddress"] = "00-0D-3A-00-00-01";
                    foreach (JsonNode? ipConfiguration in properties["ipConfigurations"]!.AsArray())
                        ipConfiguration!["properties"]!["privateIPAddress"] = "10.0.0.4";
                }
                if (path.Contains("/publicIPAddresses/", StringComparison.Ordinal))
                {
                    properties["ipAddress"] = "203.0.113.42";
                    properties["dnsSettings"] = new JsonObject { ["fqdn"] = $"{body["name"]!.GetValue<string>()}.offline-poc.example" };
                }
            }
            resources[path] = body;
        }

        private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

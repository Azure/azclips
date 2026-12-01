using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Compute.Models;
using Tests.Recording;

namespace Scenario.Tests;

[Collection("Scenario Tests")]
public class VmBicepCompositionTests
{
    private const string Subscription = "00000000-0000-0000-0000-000000000000";
    private const string Group = "vm-template-poc";
    private const string Prefix = $"/subscriptions/{Subscription}/resourceGroups/{Group}/providers/Microsoft.Network/";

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
        internal ConcurrentDictionary<string, JsonObject> Writes { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal List<string> ExistingResourceIds { get; } = [];

        internal CaptureBackend(string scenario)
        {
            if (scenario == "ExistingNic")
                Seed("networkInterfaces/existing-nic", new JsonObject { ["ipConfigurations"] = new JsonArray() });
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
            resources[Prefix + suffix] = new JsonObject
            {
                ["id"] = Prefix + suffix, ["name"] = suffix.Split('/').Last(), ["properties"] = properties,
            };
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
            if (request.Method == HttpMethod.Get && path.Contains("/publishers/", StringComparison.Ordinal))
                return Json("""{"name":"1.0.0","properties":{"osDiskImage":{"operatingSystem":"Linux"},"hyperVGeneration":"V2","features":[{"name":"SecurityType","value":"TrustedLaunchSupported"}]}}""");
            Assert.StartsWith($"/subscriptions/{Subscription}/resourceGroups/{Group}/providers/", path);
            if (request.Method == HttpMethod.Put)
            {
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
                resources[path] = body;
                return Json(body.ToJsonString());
            }
            Assert.Equal(HttpMethod.Get, request.Method);
            if (resources.TryGetValue(path, out JsonObject? resource))
                return Json(resource.ToJsonString());
            Assert.EndsWith("/Microsoft.Network/virtualNetworks/poc-vnet", path);
            return Json("""{"error":{"code":"ResourceNotFound"}}""", HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

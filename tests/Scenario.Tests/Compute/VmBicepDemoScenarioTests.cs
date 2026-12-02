using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BicepCreateDemo;
using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Compute.Models;
using Tests.Common.Utilities;
using Tests.Recording;
using static Scenario.Tests.VmBicepLiveScenarioTests;

namespace Scenario.Tests;

[Collection("Scenario Tests")]
public class VmBicepDemoScenarioTests
{
    private const string Subscription = "00000000-0000-0000-0000-000000000000";
    private const string Group = "scenario-vm-bicep-demo-0123456789ab";
    private const string Prefix = "AZCLIPS_VM_BICEP_DEMO_";

    [Fact]
    public void DemoPlanning_CapturesFiveInputsWithoutForwardingMutationsOrProducingVmOutput()
    {
        using var image = new ImageFixtureHandler();
        using var planner = new VmBicepDemoPlanningHandler(Subscription, Group, image);
        var interceptor = new RecordPlaybackInterceptor(RecorderMode.Record, new SessionRecord());
        using var host = new ScenarioHost(ClientType.CLI, interceptor, planner, extensions: [ExtensionUnderTest.Compute]);
        Assert.Throws<VmBicepDemoPlanCompleteException>(() =>
            host.RunCli(VmCreateScenarioTests.CliArgs(Subscription, Group, "Synthetic-Demo-Only!42")));
        JsonObject inputs = CaptureResources(interceptor.Sent, Subscription, Group);
        Assert.True(JsonNode.DeepEquals(inputs, planner.Capture(Subscription, Group)));
        Assert.Equal(5, inputs["resources"]!.AsArray().Count);
        Assert.Equal(5, planner.PlannedResources);
        Assert.Equal(2, image.Requests);
        Assert.Equal(2, planner.ForwardedReads);
        Assert.All(planner.ForwardedMethods, method => Assert.Equal(HttpMethod.Get, method));
        Assert.Empty(host.Outputs);
        Assert.All(inputs["resources"]!.AsArray(), resource => Assert.DoesNotContain("provisioningState", resource!["body"]!.ToJsonString()));
    }

    [Fact]
    public async Task StandaloneExporter_UsesCurrentCustomizationWithoutForwardingWrites()
    {
        using var image = new ImageFixtureHandler();
        var request = new VmPlanRequest(Subscription, Group, "Synthetic-Demo-Only!42",
            "synthetic-token", DateTimeOffset.UtcNow.AddHours(1), Subscription);
        JsonObject result = await VmPlanExporter.ExportAsync(request, image, CancellationToken.None);
        Assert.Equal(5, result["plannedResourceCount"]!.GetValue<int>());
        Assert.Equal(0, result["planningForwardedMutations"]!.GetValue<int>());
        Assert.Equal(2, image.Requests);
        Assert.DoesNotContain(request.Password, result["command"]!.ToJsonString());
        var resources = result["capture"]!["resources"]!.AsArray();
        Assert.Equal(5, resources.Count);
        var vm = resources.Single(value => value!["symbol"]!.GetValue<string>() == "vm")!;
        Assert.Equal(request.Password, vm["body"]!["properties"]!["osProfile"]!["adminPassword"]!.GetValue<string>());
        Assert.All(resources, resource => Assert.Null(resource!["body"]!["id"]));
    }

    [Theory]
    [InlineData("POST", "/providers/Microsoft.Resources/deployments/unexpected")]
    [InlineData("DELETE", "/providers/Microsoft.Network/networkInterfaces/scenario-vmVMNic")]
    [InlineData("GET", "/providers/Microsoft.Compute/virtualMachines/unqualified")]
    public async Task DemoPlanning_RejectsUnsupportedOperationsBeforeForwarding(string method, string suffix)
    {
        using var image = new ImageFixtureHandler();
        using var client = new HttpClient(new VmBicepDemoPlanningHandler(Subscription, Group, image));
        using var request = new HttpRequestMessage(new HttpMethod(method),
            $"https://management.azure.com/subscriptions/{Subscription}/resourceGroups/{Group}{suffix}?api-version=2025-05-01");
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.SendAsync(request));
        Assert.Equal(0, image.Requests);
    }

    [DemoLiveFact]
    public async Task TemplateOnlyDemo_CreatesOneVm()
    {
        string subscription = Environment.GetEnvironmentVariable("AZCLIPS_VM_BICEP_LIVE_SUBSCRIPTION")
            ?? throw new InvalidOperationException("The authorized subscription is required.");
        if (!Guid.TryParse(subscription, out _)) throw new InvalidOperationException("Invalid authorized subscription.");
        string group = Required("GROUP");
        if (!Regex.IsMatch(group, "^scenario-vm-bicep-demo-[a-f0-9]{12}$"))
            throw new InvalidOperationException("The demo requires a fresh, uniquely named owned group.");
        string reportPath = Path.GetFullPath(Required("REPORT"));
        string bindingsDirectory = Path.GetFullPath(Required("BINDINGS"));
        string password = "Ax!9" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        string[] arguments = VmCreateScenarioTests.CliArgs(subscription, group, password);
        string[] redactedArguments = arguments.Select(value => value == password ? "<in-memory>" : value).ToArray();
        var report = new JsonObject
        {
            ["startedUtc"] = DateTimeOffset.UtcNow.ToString("O"), ["group"] = group,
            ["command"] = JsonSerializer.SerializeToNode(redactedArguments),
        };
        var errors = new List<Exception>();
        bool owned = false;
        try
        {
            WriteDemoOutput(Console.Out, "\nAzClips VM create command (demo host; password kept in memory):\n" +
                string.Join(" ", redactedArguments), password);
            using (var preflight = LiveHost(Recorder()))
            using (var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5)))
                Assert.True(IsAbsent(preflight, subscription, group, deadline.Token), "Refusing an existing group.");

            var planningCapture = Recorder();
            using var planner = new VmBicepDemoPlanningHandler(subscription, group, new HttpClientHandler());
            using (var planning = LiveHost(planningCapture, backend: planner))
            using (var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5)))
            {
                Assert.Throws<VmBicepDemoPlanCompleteException>(() => planning.RunCli(deadline.Token, arguments));
                Assert.Empty(planning.Outputs);
            }
            JsonObject inputs = CaptureResources(planningCapture.Sent, subscription, group);
            report["plannedResourceCount"] = planner.PlannedResources;
            report["imageMetadataReads"] = planner.ForwardedReads;
            int planningMutations = planner.ForwardedMethods.Count(method => method != HttpMethod.Get);
            Assert.Equal(0, planningMutations);
            report["planningForwardedMutations"] = planningMutations;
            JsonObject composed;
            using (var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5)))
                composed = JsonNode.Parse(await RunTool("node",
                    [Path.Combine(RepoLocator.GetRepoRoot(), "toolkit", "tools", "typespec-bicep", "vm-live-compose.mjs"), bindingsDirectory],
                    inputs.ToJsonString(), deadline.Token))!.AsObject();
            string bicep = composed["source"]!.GetValue<string>();
            string arm = composed["template"]!.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            Assert.DoesNotContain(password, bicep);
            Assert.DoesNotContain(password, arm);
            File.WriteAllText(Path.ChangeExtension(reportPath, "bicep"), bicep);
            File.WriteAllText(Path.ChangeExtension(reportPath, "arm.json"), arm);
            report["templateSha256"] = composed["templateSha256"]!.DeepClone();
            report["dependencies"] = composed["edges"]!.DeepClone();
            var plan = new VmBicepCapturedPlan(composed["template"]!.AsObject(), composed["parameters"]!.AsObject(),
                arguments, "vm-bicep-demo");
            var deploymentCapture = Recorder();
            using (var host = LiveHost(deploymentCapture, plan))
            using (var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(30)))
            {
                Assert.True(IsAbsent(host, subscription, group, deadline.Token), "Group appeared before creation.");
                owned = true;
                CreateGroup(host, subscription, group, deadline.Token);
                var vm = Assert.IsType<VirtualMachine>(Assert.Single(host.RunCli(deadline.Token, arguments)));
                AssertOwnDetailedRead(host, vm, subscription, group, deadline.Token);
                report["vm"] = JsonSerializer.SerializeToNode(vm, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                WriteDemoOutput(Console.Out, "\nRESULT: actual VM command output\n" +
                    report["vm"]!.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), password);
                int deployments = deploymentCapture.Sent.Count(request => request.Method == "PUT" &&
                    new Uri(request.Uri).AbsolutePath.Contains("/Microsoft.Resources/deployments/", StringComparison.OrdinalIgnoreCase));
                int direct = deploymentCapture.Sent.Count(request => request.Method == "PUT" &&
                    new Uri(request.Uri).AbsolutePath.Contains("/providers/", StringComparison.OrdinalIgnoreCase) &&
                    !new Uri(request.Uri).AbsolutePath.Contains("/Microsoft.Resources/deployments/", StringComparison.OrdinalIgnoreCase));
                Assert.Equal(1, deployments);
                Assert.Equal(0, direct);
                report["deploymentPuts"] = deployments;
                report["directResourcePuts"] = direct;
            }
        }
        catch (Exception error)
        {
            errors.Add(new InvalidOperationException(error.ToString().Replace(password, "[REDACTED]", StringComparison.Ordinal)));
        }
        finally
        {
            try
            {
                using var host = LiveHost(Recorder());
                using var cleanup = new CancellationTokenSource(TimeSpan.FromMinutes(15));
                if (owned)
                {
                    WriteDemoOutput(Console.Out, $"\nCLEANUP: deleting owned resource group '{group}' (VM and network).", password);
                    host.RunCli(cleanup.Token, "group", "delete", "--subscription-id", subscription, "--name", group);
                }
                while (!IsAbsent(host, subscription, group, cleanup.Token))
                {
                    if (!owned) throw new InvalidOperationException("Refusing to delete an unowned group.");
                    await Task.Delay(TimeSpan.FromSeconds(5), cleanup.Token);
                }
                report["cleanup"] = "confirmed-absent";
                WriteDemoOutput(Console.Out, "\nCleanup: confirmed-absent.", password);
            }
            catch (Exception error)
            {
                report["cleanup"] = "failed";
                errors.Add(new InvalidOperationException(error.ToString().Replace(password, "[REDACTED]", StringComparison.Ordinal)));
            }
        }
        report["status"] = errors.Count == 0 ? "Passed" : "Failed";
        report["completedUtc"] = DateTimeOffset.UtcNow.ToString("O");
        report["failures"] = new JsonArray(errors.Select(error => (JsonNode)JsonValue.Create(error.Message)!).ToArray());
        string json = report.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        Assert.DoesNotContain(password, json);
        File.WriteAllText(reportPath, json);
        if (errors.Count != 0) throw new AggregateException("Template-only demo or cleanup failed.", errors);
    }

    [Fact]
    public void DemoOutput_RejectsCredentialsBeforeWriting()
    {
        const string password = "Synthetic-Demo-Only!42";
        using var output = new StringWriter();
        Assert.Throws<InvalidOperationException>(() =>
            WriteDemoOutput(output, $$"""{"adminPassword":"{{password}}"}""", password));
        Assert.Equal("", output.ToString());
        WriteDemoOutput(output, "vm create --admin-password <in-memory>", password);
        Assert.Contains("vm create --admin-password <in-memory>", output.ToString());
        Assert.DoesNotContain(password, output.ToString());
        WriteDemoOutput(Console.Out, "OFFLINE demo presentation check:\n" + output, password);
    }

    private static void WriteDemoOutput(TextWriter output, string text, string password)
    {
        if (text.Contains(password, StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to print live credentials.");
        output.WriteLine(text);
        output.Flush();
    }

    private static RecordPlaybackInterceptor Recorder() => new(RecorderMode.Record, new SessionRecord());
    private static string Required(string name) => Environment.GetEnvironmentVariable(Prefix + name)
        ?? throw new InvalidOperationException($"Required demo input '{Prefix + name}' is missing.");

    private sealed class DemoLiveFactAttribute : FactAttribute
    {
        public DemoLiveFactAttribute()
        {
            if (Environment.GetEnvironmentVariable(Prefix + "AUTHORIZED") != "1")
                Skip = "Requires explicit one-VM cost/scope/owned-group cleanup authorization.";
        }
    }

    private sealed class ImageFixtureHandler : HttpMessageHandler
    {
        internal int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Requests++;
            string json = request.RequestUri!.AbsolutePath.EndsWith("/versions", StringComparison.OrdinalIgnoreCase)
                ? """[{"name":"20348.4350.261101"}]"""
                : """{"name":"20348.4350.261101","properties":{"osDiskImage":{"operatingSystem":"Windows"},"hyperVGeneration":"V2","features":[{"name":"SecurityType","value":"TrustedLaunchSupported"}]}}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}

using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;
using Core.ArgumentParsing;
using Core.Cli;
using Core.Cli.Parser;
using Core.DependencyInjection;
using Microsoft.Azure.Azclips.Extensions.Compute.Models;
using Microsoft.Azure.Azclips.Extensions.Compute.Processors;
using Microsoft.Azure.Azclips.Extensions.Resources.Models;
using Microsoft.Azure.Azclips.Extensions.Resources.Processors;
using ComputeIndex = Microsoft.Azure.Azclips.Extensions.Compute.ExtensionIndex;

namespace Scenario.Tests;

// Only hosts explicitly selecting the test assembly load this index.
public sealed class ExtensionIndex : IExtensionIndex
{
    private readonly ComputeIndex index = new();

    public CommandMetadata GetCommandMetadata(string name, ClientType clientType)
    {
        CommandMetadata command = index.GetCommandMetadata(name, clientType);
        return command.ProcessorType == typeof(NewVMProcessor_Orchestrator)
            ? command with { ProcessorType = typeof(VmBicepOutputProcessor) }
            : command;
    }

    public IReadOnlyDictionary<string, CommandMetadata> GetCommandTable(ClientType clientType) => index.GetCommandTable(clientType);
    public IEnumerable<CommandMetadata> GetAllCommands(ClientType clientType) => index.GetAllCommands(clientType);
    public IEnumerable<string> GetCommandKeys(ClientType clientType) => index.GetCommandKeys(clientType);
}

internal sealed record VmBicepCapturedPlan(
    JsonObject Template, JsonObject Parameters, string[] Arguments, string DeploymentName);

internal sealed record VmBicepOutputOptions(string Scenario, VmBicepCapturedPlan? CapturedPlan = null);

internal static class VmBicepFixtureAssets
{
    internal static JsonObject Read(string name) => JsonNode.Parse(ReadBytes(name))!.AsObject();

    private static byte[] ReadBytes(string name)
    {
        using Stream stream = typeof(VmBicepFixtureAssets).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing VM POC fixture: {name}");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    internal static (JsonObject Template, JsonObject Parameters) Load(string scenario)
    {
        JsonObject snapshots = Read("VmComposition.Snapshots.json");
        if (snapshots["cases"]![scenario] is null)
            throw new InvalidInputException($"Unsupported VM output POC plan: {scenario}");
        byte[] template = ReadBytes($"VmComposition.{scenario}.json");
        byte[] parameters = ReadBytes($"VmComposition.{scenario}.parameters.json");
        foreach (var (bytes, hashProperty) in new[] { (template, "templateSha256"), (parameters, "parametersSha256") })
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != snapshots[hashProperty]![scenario]!.GetValue<string>())
                throw new InvalidOperationException($"VM POC {hashProperty} does not match the independent snapshot.");
        return (JsonNode.Parse(template)!.AsObject(), JsonNode.Parse(parameters)!.AsObject());
    }

    internal static void ValidateParameters(JsonObject template, JsonObject parameters)
    {
        JsonObject definitions = template["parameters"]?.AsObject()
            ?? throw new InvalidInputException("The VM POC template has no parameter definitions.");
        foreach (var (name, definition) in definitions)
            if (!parameters.ContainsKey(name) && definition?.AsObject().ContainsKey("defaultValue") != true)
                throw new InvalidInputException($"Required VM POC parameter '{name}' is missing.");
        foreach (var (name, value) in parameters)
        {
            if (!definitions.ContainsKey(name) || value is not JsonObject supplied || !supplied.ContainsKey("value"))
                throw new InvalidInputException($"VM POC parameter '{name}' is unknown or has no explicit value.");
            if (supplied["value"] is null && definitions[name]?["nullable"]?.GetValue<bool>() != true)
                throw new InvalidInputException($"VM POC parameter '{name}' does not accept a null value.");
        }
    }
}

public sealed class VmBicepOutputProcessor : NewVMProcessor_Orchestrator
{
    public override async Task ProcessAsync()
    {
        Publisher.Token.ThrowIfCancellationRequested();
        await BeforeProcessAsync();
        await Publisher.Publish(Events.ProcessorProcessAsyncStart);
        try
        {
            VmBicepOutputOptions options = AzclipsServiceProvider.GetRequiredService<VmBicepOutputOptions>();
            var (template, parameters) = options.CapturedPlan is { } captured
                ? (captured.Template, captured.Parameters)
                : VmBicepFixtureAssets.Load(options.Scenario);
            VmBicepFixtureAssets.ValidateParameters(template, parameters);
            ValidateCapturedInputs(options.Scenario, parameters, options.CapturedPlan?.Arguments);

            var deploymentOutput = new CapturedOutput<DeploymentExtended>();
            var deployment = new OutputDeploymentProcessor
            {
                SubscriptionId = SubscriptionId,
                ResourceGroupName = ResourceGroupName,
                Name = options.CapturedPlan?.DeploymentName ?? "vm-template-output-poc",
                Properties = new DeploymentProperties
                {
                    Mode = "Incremental",
                    Template = JsonSerializer.SerializeToElement(template),
                    Parameters = parameters.ToDictionary(pair => pair.Key,
                        pair => new DeploymentParameter { Value = JsonSerializer.SerializeToElement(pair.Value!["value"]) }),
                },
            };
            deployment.Init(ChildContext(deploymentOutput));
            await deployment.ProcessAsync();
            DeploymentExtended result = deploymentOutput.Value
                ?? throw new InvalidOperationException("The VM output POC deployment returned no result.");
            if (result.Properties is not { } properties ||
                !string.Equals(properties.ProvisioningState, "Succeeded", StringComparison.OrdinalIgnoreCase) ||
                properties.Error is not null)
                throw new InvalidOperationException("The VM output POC deployment did not succeed.");
            Publisher.Token.ThrowIfCancellationRequested();

            // Reuse the same detailed-read helpers as vm create, without returning deployment metadata.
            var vmOutput = new CapturedOutput<VirtualMachine>();
            var get = new GetVMProcessor_Orchestrator
            {
                SubscriptionId = SubscriptionId,
                ResourceGroupName = ResourceGroupName,
                Name = Name,
                ShowDetails = true,
            };
            get.Init(ChildContext(vmOutput));
            await get.ProcessAsync();
            VirtualMachine vm = vmOutput.Value
                ?? throw new InvalidOperationException("The VM output POC final read returned no resource.");
            string expectedId = $"/subscriptions/{SubscriptionId}/resourceGroups/{ResourceGroupName}/providers/Microsoft.Compute/virtualMachines/{Name}";
            if (!string.Equals(vm.Id, expectedId, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(vm.Name, Name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The VM output POC final read returned a different resource.");
            Publisher.Token.ThrowIfCancellationRequested();
            await WriteOutput(vm, Publisher.Token);
        }
        finally
        {
            await Publisher.Publish(Events.ProcessorProcessAsyncEnd);
        }
    }

    private void ValidateCapturedInputs(string scenario, JsonObject parameters, string[]? capturedArguments = null)
    {
        string[] captured = capturedArguments ?? VmBicepFixtureAssets.Read("VmBicepNormalizedRequests.json")
            ["scenarios"]![scenario]!["arguments"]!.Deserialize<string[]>()!;
        var (name, arguments) = new ExtensionParser().Parse(captured);
        var expected = new NewVMProcessor_Orchestrator();
        var logging = AzclipsServiceProvider.GetRequiredService<ILoggingService>();
        var binder = new ArgumentParsingService(new CLIArgumentParsingProvider(new PropertyParser(logging), logging),
            AzclipsServiceProvider.GetRequiredService<IProfileService>());
        binder.BindArgumentsToProcessor(expected, arguments, new ComputeIndex().GetCommandMetadata(name, ClientType.CLI), ResolvedProfile);
        foreach (PropertyInfo property in typeof(NewVMProcessor_Orchestrator).GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            if (JsonNode.DeepEquals(JsonSerializer.SerializeToNode(property.GetValue(expected)),
                JsonSerializer.SerializeToNode(property.GetValue(this))))
                continue;
            // New-AzVM packs Hashtable tags into one JSON argument instead of CLI KEY=VALUE tokens.
            if (property.Name == nameof(TagsInput) && TagsInput is [var packed] &&
                packed == parameters["vm_tags"]!["value"]!.ToJsonString())
                continue;
            throw new InvalidInputException($"The VM output POC supports only its fixed captured plans; input '{property.Name}' differs.");
        }
        if (Profile is not null)
            throw new InvalidInputException("The VM output POC does not accept a named profile.");
    }

    private ProcessorContext ChildContext(IOutputHandler output) => new(HttpPipeline, Publisher, AuthHandler, output, ResolvedProfile);

    private sealed class OutputDeploymentProcessor : NewResourceGroupDeploymentProcessor
    {
        protected override void AfterInit() =>
            JsonOptions = new(JsonOptions) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    }

    private sealed class CapturedOutput<T> : IOutputHandler where T : class
    {
        internal T? Value { get; private set; }
        public OutputStreamDelegate WriteOutput { get; set; }

        internal CapturedOutput()
        {
            WriteOutput = (value, _) =>
            {
                if (value is not T result || Value is not null)
                    throw new InvalidOperationException($"The VM output POC expected exactly one {typeof(T).Name}.");
                Value = result;
                return Task.CompletedTask;
            };
        }
    }
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Core.Abstractions;
using Core.Agent.Tools.Resource.Cache;
using Core.Cli.Telemetry;
using Core.Configuration.Abstractions;
using Core.Configuration.Implementation;
using Core.Configuration.Schema;
using Core.Telemetry.Buffering;
using Core.Telemetry.Export;
using Core.Telemetry.Instrumentation;
using Core.Telemetry.Policy;
using Moq;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Xunit;

namespace Cli.Tests;

// Agent tools that run in the CLI process, such as `az agent tool resource find`, record tool.* spans
// only through the Agent layer scope, never on the "CLI" source. These tests read a real config.json,
// run the real tool scope, and inspect the buffer that the detached uploader sends.
public sealed class CliTelemetryProviderTests : IDisposable
{
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory("azclips-cli-telemetry-");

    private string TraceDirectory => Path.Combine(_home.FullName, "traces");

    public void Dispose() => _home.Delete(recursive: true);

    [Fact]
    public void AgentToolSpan_IsNotBufferedOnTheCliSource_WhenTelemetryIsEnabled()
    {
        var provider = CreateProvider("{}");
        try
        {
            RunFindResourcesTool();
        }
        finally
        {
            provider.TracerProvider.Dispose();
        }

        Assert.DoesNotContain("\"tool.find_resources\"", ReadBufferedTraces());
    }

    [Fact]
    public void AgentToolSpan_IsNotBuffered_WhenTelemetryIsDisabled()
    {
        CreateProvider("""{"telemetry":{"enabled":false}}""");

        RunFindResourcesTool();

        Assert.Empty(ReadBufferedTraces());
    }

    [Fact]
    public void UnreadableConfiguration_DoesNotThrow_AndBuffersNothing()
    {
        CreateProvider("""{"telemetry":""");

        RunFindResourcesTool();

        Assert.Empty(ReadBufferedTraces());
    }

    [Theory]
    [InlineData(null, "none")]
    [InlineData("COPILOT_CLI", "copilot-cli")]
    [InlineData("AGENT_CLI", "generic_agent")]
    public void InvocationSpans_ExportAgentClassification(string? marker, string expectedAgent)
    {
        var exported = new List<ExportedActivity>();
        var environment = new Mock<IEnvironment>();
        if (marker is not null)
        {
            environment.Setup(e => e.GetEnvironmentVariable(marker)).Returns("private-environment-value");
        }
        var provider = CreateProvider("{}", new CapturingTelemetrySender(exported), environment.Object);
        using var telemetry = CreateTelemetry(provider);
        using (var root = telemetry.StartRootActivity())
        {
            Assert.NotNull(root);
            using var child = telemetry.StartActivity("AzureCLI.ProcessCommand");
            Assert.NotNull(child);
        }
        using (var independent = telemetry.StartIndependentRootActivity("CLI.Activity.AiRecoverySkipped"))
        {
            Assert.NotNull(independent);
        }

        Assert.Equal(3, exported.Count);
        Assert.All(exported, activity =>
        {
            Assert.Equal(expectedAgent, activity.Tags[TelemetryTags.CodingAgent]);
            Assert.DoesNotContain("private-environment-value", activity.Tags.Values);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvocationSpans_BufferAgentClassification(bool agentInitiated)
    {
        var environment = new Mock<IEnvironment>();
        environment.Setup(e => e.GetEnvironmentVariable("COPILOT_GITHUB_TOKEN"))
            .Returns(agentInitiated ? "private-token-value" : null);
        var provider = CreateProvider("{}", environment: environment.Object);
        using var telemetry = CreateTelemetry(provider);
        using (var root = telemetry.StartRootActivity())
        {
            Assert.NotNull(root);
            using var child = telemetry.StartActivity("AzureCLI.ProcessCommand");
            Assert.NotNull(child);
        }

        var buffered = ReadBufferedTraces();
        Assert.DoesNotContain("private-token-value", buffered);
        var batches = buffered.Split("--- Batch at ", StringSplitOptions.RemoveEmptyEntries)
            .Where(batch => !string.IsNullOrWhiteSpace(batch))
            .ToArray();
        Assert.Equal(2, batches.Length);
        foreach (var batch in batches)
        {
            using var json = JsonDocument.Parse(batch[batch.IndexOf('[')..]);
            var record = Assert.Single(json.RootElement.EnumerateArray());
            var tags = record.GetProperty("tags").EnumerateArray()
                .ToDictionary(tag => tag.GetProperty("Key").GetString()!, tag => tag.GetProperty("Value"));
            Assert.Equal(agentInitiated ? "copilot-cli" : "none", tags[TelemetryTags.CodingAgent].GetString());
        }
    }

    [Fact]
    public void DisabledTelemetry_DoesNotInspectAgentEnvironment_OrEmitSpans()
    {
        var environment = new Mock<IEnvironment>(MockBehavior.Strict);
        var provider = CreateProvider("""{"telemetry":{"enabled":false}}""", environment: environment.Object);
        using var telemetry = CreateTelemetry(provider);

        Assert.Empty(provider.ActivityTags);
        Assert.Null(telemetry.StartRootActivity());
        Assert.Empty(ReadBufferedTraces());
    }

    [Fact]
    public async Task FailedHttpActivity_DirectExporterDoesNotReceiveExceptionDetails()
    {
        var exported = new List<ExportedActivity>();
        var provider = CreateProvider("{}", new CapturingTelemetrySender(exported));
        try
        {
            using var root = provider.ActivitySource.StartActivity("CLI.Activity.Root");
            root!.SetTag(TelemetryTags.ProductName, ClientType.CLI.ToString());
            // Fail the connection inside the process, with no server and no short timeout. A real
            // server made the error depend on timing and on the OS, so the test failed on busy runners.
            using var handler = new SocketsHttpHandler
            {
                ConnectCallback = (_, _) => throw new IOException("Simulated connection failure."),
            };
            using var client = new HttpClient(handler);

            await Assert.ThrowsAsync<HttpRequestException>(
                () => client.GetAsync("http://127.0.0.1/private/path"));

            var http = Assert.Single(exported, activity =>
                activity.Name == "System.Net.Http.HttpRequestOut");
            Assert.Equal(ActivityStatusCode.Error, http.Status);
            Assert.Null(http.StatusDescription);
            var eventTags = http.Events.SelectMany(activityEvent => activityEvent.Tags).ToArray();
            Assert.DoesNotContain(
                eventTags,
                tag => (tag.Key is "exception.message" or "exception.stacktrace")
                    && tag.Value is not null);
            Assert.DoesNotContain(
                eventTags,
                tag => tag.Value?.ToString()?.Contains("/private/path", StringComparison.Ordinal) == true);
        }
        finally
        {
            provider.TracerProvider.Dispose();
            provider.ActivitySource.Dispose();
        }
    }

    private CLITelemetryProvider CreateProvider(
        string configurationText,
        ITelemetrySender? sender = null,
        IEnvironment? environment = null)
    {
        var configuration = CreateConfiguration(configurationText);

        return new CLITelemetryProvider(
            [
                new DefaultActivityNameFilterProcessor(new DefaultTelemetryActivityNameFilter()),
                new DefaultTelemetryPropertyFilterProcessor(new DefaultTelemetryPropertyFilter()),
            ],
            sender ?? new FileTelemetrySender(new FixedTraceDirectory(TraceDirectory)),
            configuration,
            new CodingAgentTelemetry(environment ?? Mock.Of<IEnvironment>()));
    }

    private IConfigurationService CreateConfiguration(string? configurationText = null)
    {
        var configurationPath = Path.Combine(_home.FullName, "config.json");
        if (configurationText is not null)
            File.WriteAllText(configurationPath, configurationText);
        var schema = new ConfigurationSchema();
        return new ConfigurationService(
            new FixedPathConfigurationProvider(configurationPath), schema, new DefaultConfigurationValidator(schema));
    }

    private TelemetryService CreateTelemetry(CLITelemetryProvider provider) =>
        new(provider, CreateConfiguration(),
            new ClientMetadata(ClientType.CLI, "00000000-0000-0000-0000-000000000000"),
            Mock.Of<IAssemblyLoadingService>(service => service.GetProductVersion() == "1.0.0"));

    private static void RunFindResourcesTool()
    {
        // With the command's own root span off, the tool span starts as a root, as in the CLI.
        Activity.Current = null;
        using (ToolInvocationLog.Start("find_resources", "pattern=probe-rg kind=resourceGroup"))
        {
        }
    }

    private string ReadBufferedTraces() =>
        Directory.Exists(TraceDirectory)
            ? string.Concat(Directory.EnumerateFiles(TraceDirectory, "*", SearchOption.AllDirectories).Select(File.ReadAllText))
            : string.Empty;

    private sealed class FixedTraceDirectory(string path) : ITraceDirectoryProvider
    {
        public string GetTraceDirectory() => path;
    }

    private sealed class FixedPathConfigurationProvider(string path) : IConfigurationProvider
    {
        public string GetConfigFilePath() => path;

        public Task<JsonObject> ReadAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Only GetConfiguration reads are under test.");

        public Task WriteAsync(JsonObject configuration, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Only GetConfiguration reads are under test.");
    }

    private sealed class CapturingTelemetrySender(List<ExportedActivity> exported) : ITelemetrySender
    {
        public void ConfigureExporter(TracerProviderBuilder builder) =>
            builder.AddProcessor(new SimpleActivityExportProcessor(new SnapshotExporter(exported)));
    }

    private sealed class SnapshotExporter(List<ExportedActivity> exported) : BaseExporter<Activity>
    {
        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var activity in batch)
            {
                exported.Add(new ExportedActivity(
                    activity.OperationName,
                    activity.Status,
                    activity.StatusDescription,
                    activity.TagObjects.ToDictionary(tag => tag.Key, tag => tag.Value),
                    [.. activity.Events]));
            }

            return ExportResult.Success;
        }
    }

    private sealed record ExportedActivity(
        string Name,
        ActivityStatusCode Status,
        string? StatusDescription,
        Dictionary<string, object?> Tags,
        ActivityEvent[] Events);
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using static Core.Telemetry.Tests.TelemetryLayerTestEnvironment;

namespace Core.Telemetry.Tests;

public class LocalCollectorLayerTests
{
    private static readonly Uri Endpoint = new("http://localhost:4317");

    [Fact]
    public async Task Publish_ReplaysTheRecordsAFileWouldHold_AndWritesNoFile()
    {
        await using var fileTest = new TelemetryLayerTestEnvironment(layer: NewLayer());
        var fileScope = fileTest.Create();
        Assert.Equal(TelemetryLayerCompletion.Published, await EmitAsync(fileScope));
        var fileRecords = fileTest.Read(fileScope);

        var layer = NewLayer();
        var sink = new CapturingSink();
        var reports = new List<string>();
        await using var test = new TelemetryLayerTestEnvironment(clock => new TelemetryLayerScopeOptions
        {
            TimeProvider = clock, Diagnostic = _ => { },
            FileSystem = new LocalCollectorLayerFileSystem(
                [layer], new LocalCollector(Endpoint, _ => true, reports.Add), sink),
        }, layer);
        var scope = test.Create();

        Assert.Equal(TelemetryLayerCompletion.Published, await EmitAsync(scope));

        Assert.Equal(1, sink.Exports);
        Assert.Equal(layer.ServiceName, sink.Service);
        Assert.Equal(UploadRegion.EU, sink.Region);
        Assert.Equal(TraceReplayProfile.ManagedLayer, sink.Profile);
        Assert.Equal(
            fileRecords.Select(entry => entry.OperationName).Order(),
            sink.Entries.Select(entry => entry.OperationName).Order());
        Assert.Empty(reports);
        Assert.False(Directory.Exists(test.Root));
    }

    [Fact]
    public async Task Publish_DropsTheRecordsAndReports_WhenTheCollectorIsUnreachable()
    {
        var layer = NewLayer();
        var sink = new CapturingSink();
        var reports = new List<string>();
        await using var test = new TelemetryLayerTestEnvironment(clock => new TelemetryLayerScopeOptions
        {
            TimeProvider = clock, Diagnostic = _ => { },
            FileSystem = new LocalCollectorLayerFileSystem(
                [layer], new LocalCollector(Endpoint, _ => false, reports.Add), sink),
        }, layer);
        var scope = test.Create();

        Assert.Equal(TelemetryLayerCompletion.Published, await EmitAsync(scope));

        Assert.Equal(0, sink.Exports);
        Assert.Equal(
            "Local telemetry collector isn't reachable at localhost:4317; telemetry from this command was dropped.",
            Assert.Single(reports));
        // A dropped export must not surface as a failed publication on stderr.
        Assert.DoesNotContain("rename_failed", scope.Diagnostics);
        Assert.False(Directory.Exists(test.Root));
    }

    [Fact]
    public async Task Publish_DropsTheRecordsAndReports_WhenTheExportThrows()
    {
        var layer = NewLayer();
        var reports = new List<string>();
        await using var test = new TelemetryLayerTestEnvironment(clock => new TelemetryLayerScopeOptions
        {
            TimeProvider = clock, Diagnostic = _ => { },
            FileSystem = new LocalCollectorLayerFileSystem(
                [layer], new LocalCollector(Endpoint, _ => true, reports.Add), new ThrowingSink()),
        }, layer);
        var scope = test.Create();

        Assert.Equal(TelemetryLayerCompletion.Published, await EmitAsync(scope));

        Assert.Equal(
            $"Local {layer.ServiceName} telemetry couldn't be exported; it was dropped.",
            Assert.Single(reports));
        Assert.DoesNotContain("rename_failed", scope.Diagnostics);
        Assert.False(Directory.Exists(test.Root));
    }

    [Theory]
    [InlineData(false, typeof(LayerTraceFileSystem))]
    [InlineData(true, typeof(LocalCollectorLayerFileSystem))]
    public void CreateOptions_KeepsLayerRecordsInMemory_OnlyWhenRulesAreBypassed(bool bypassRules, Type fileSystem)
    {
        var options = TelemetryLayerScopeFactory.CreateOptions(
            TimeProvider.System, new TelemetryLayerCatalog(), bypassRules, _ => { });

        Assert.IsType(fileSystem, options.FileSystem);
    }

    private static TelemetryLayer NewLayer() => new(
        "TestLayer" + Guid.NewGuid().ToString("N"), "testlayer", "test-v1",
        ["Test.Root", "Test.Child", "Test.Other"], ["ProfileService."]);

    private static async Task<TelemetryLayerCompletion> EmitAsync(LayerTelemetryScope scope)
    {
        using (scope.Telemetry.StartIndependentRootActivity("Test.Root"))
        using (scope.Telemetry.StartActivity("Test.Child")) { }
        return await scope.CompleteAsync().WaitAsync(TestTimeout);
    }

    private sealed class CapturingSink : ITraceExportSink
    {
        internal int Exports { get; private set; }
        internal string? Service { get; private set; }
        internal UploadRegion? Region { get; private set; }
        internal TraceReplayProfile Profile { get; private set; }
        internal List<TraceEntry> Entries { get; } = [];

        public bool TryExport(
            string serviceName, IReadOnlyList<TraceEntry> entries,
            UploadRegion? uploadRegion = null, TraceReplayProfile profile = TraceReplayProfile.Legacy,
            TraceReplayContext? replayContext = null)
        {
            Exports++;
            Service = serviceName;
            Region = uploadRegion;
            Profile = profile;
            Entries.AddRange(entries);
            return true;
        }
    }

    private sealed class ThrowingSink : ITraceExportSink
    {
        public bool TryExport(
            string serviceName, IReadOnlyList<TraceEntry> entries,
            UploadRegion? uploadRegion = null, TraceReplayProfile profile = TraceReplayProfile.Legacy,
            TraceReplayContext? replayContext = null) =>
            throw new IOException("The exporter failed.");
    }
}

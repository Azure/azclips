// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Core.Telemetry.Tests;

public class DirectTelemetrySenderTests
{
    private static readonly Uri Endpoint = new("http://localhost:4317");

    [Fact]
    public void ConfigureExporter_BuildsProvider_WithoutThrowing()
    {
        var sender = new DirectTelemetrySender();
        var builder = Sdk.CreateTracerProviderBuilder().AddSource("test-source");

        sender.ConfigureExporter(builder);

        using var provider = builder.Build();
        Assert.NotNull(provider);
    }

    [Fact]
    public void LocalMode_ExportsAsTheClient_WhenTheCollectorIsReachable()
    {
        var exported = new List<string>();
        var reports = new List<string>();
        Uri? exporterEndpoint = null;
        var sender = new DirectTelemetrySender(
            new LocalCollector(Endpoint, _ => true, reports.Add), "CLI",
            (builder, endpoint) =>
            {
                exporterEndpoint = endpoint;
                builder.AddProcessor(new SimpleActivityExportProcessor(new NameExporter(exported)));
            });
        var sourceName = nameof(LocalMode_ExportsAsTheClient_WhenTheCollectorIsReachable);
        // CLITelemetryProvider names the service after the process before the sender runs.
        var builder = Sdk.CreateTracerProviderBuilder()
            .AddSource(sourceName)
            .ConfigureResource(resource => resource.AddService("az"));

        sender.ConfigureExporter(builder);
        using (var provider = builder.Build()!)
        {
            using var source = new ActivitySource(sourceName);
            using (source.StartActivity("command")) { }
            Assert.Equal("CLI", ServiceName(provider));
        }

        Assert.Equal("command", Assert.Single(exported));
        Assert.Equal(Endpoint, exporterEndpoint);
        Assert.Empty(reports);
    }

    [Fact]
    public void LocalMode_AddsNoExporterAndReports_WhenTheCollectorIsUnreachable()
    {
        var reports = new List<string>();
        var exporterAdded = false;
        var sender = new DirectTelemetrySender(
            new LocalCollector(Endpoint, _ => false, reports.Add), "TUI",
            (_, _) => exporterAdded = true);
        var builder = Sdk.CreateTracerProviderBuilder().AddSource("test-source");

        sender.ConfigureExporter(builder);
        using var provider = builder.Build()!;

        Assert.False(exporterAdded);
        Assert.Equal(
            "Local telemetry collector isn't reachable at localhost:4317; telemetry from this command was dropped.",
            Assert.Single(reports));
        Assert.Equal("TUI", ServiceName(provider));
    }

    private static string? ServiceName(TracerProvider provider) =>
        provider.GetResource().Attributes.Single(attribute => attribute.Key == "service.name").Value as string;

    private sealed class NameExporter(List<string> names) : BaseExporter<Activity>
    {
        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var activity in batch)
                names.Add(activity.DisplayName);
            return ExportResult.Success;
        }
    }
}

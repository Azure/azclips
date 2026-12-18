// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Core.Telemetry;

/// <summary>
/// Exports traces inline via the TracerProvider pipeline, one exporter per resolved
/// target. No file buffering or replay. In local mode the CLI and TUI use it to send their
/// spans straight to the local collector.
/// </summary>
public class DirectTelemetrySender : ITelemetrySender
{
    private readonly LocalMode? _local;

    public DirectTelemetrySender()
    {
    }

    /// <param name="collector">The local collector, checked once when the pipeline is built.</param>
    /// <param name="serviceName">
    /// The client type, so Jaeger lists <c>CLI</c> or <c>TUI</c> instead of the process name.
    /// </param>
    /// <param name="addExporter">Adds the exporter; tests replace the OTLP exporter.</param>
    internal DirectTelemetrySender(
        LocalCollector collector,
        string serviceName,
        Action<TracerProviderBuilder, Uri>? addExporter = null)
    {
        ArgumentNullException.ThrowIfNull(collector);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        _local = new(collector, serviceName, addExporter ?? TelemetryExporters.AddLocalCollectorExporter);
    }

    public void ConfigureExporter(TracerProviderBuilder builder)
    {
        if (_local is null)
        {
            // Omit fixed metadata so long-lived providers route each Activity independently.
            TelemetryExporters.AddTraceExporters(
                builder,
                TelemetryTargetResolver.Resolve());
            return;
        }

        // The provider names the service after the process first; this later name wins.
        builder.ConfigureResource(resource => resource.AddService(_local.ServiceName));
        builder.SetSampler(new AlwaysOnSampler());
        if (_local.Collector.TryReach())
            _local.AddExporter(builder, _local.Collector.Endpoint);
    }

    private sealed record LocalMode(
        LocalCollector Collector, string ServiceName, Action<TracerProviderBuilder, Uri> AddExporter);
}

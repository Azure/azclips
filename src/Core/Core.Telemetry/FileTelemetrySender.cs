// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using OpenTelemetry;
using OpenTelemetry.Trace;

namespace Core.Telemetry;

/// <summary>
/// Buffers traces to local files. A detached process replays them via
/// <see cref="TelemetryUpload"/>. Writes nothing when the telemetry rules are bypassed.
/// </summary>
public class FileTelemetrySender : ITelemetrySender
{
    private readonly ITraceDirectoryProvider _traceDirectory;
    private readonly bool _bypassRules;

    public FileTelemetrySender(ITraceDirectoryProvider traceDirectory)
        : this(traceDirectory, TelemetryTargetResolver.BypassesRules)
    {
    }

    internal FileTelemetrySender(ITraceDirectoryProvider traceDirectory, bool bypassRules)
    {
        _traceDirectory = traceDirectory;
        _bypassRules = bypassRules;
    }

    public void ConfigureExporter(TracerProviderBuilder builder)
    {
        // Local mode keeps unfiltered telemetry off disk. AddClientTelemetrySender exports it
        // directly, so a host that still registers this sender writes nothing.
        if (_bypassRules)
            return;

        // Resolved per export, so the destination can differ between exports from one sender.
        builder.AddProcessor(
            new SimpleActivityExportProcessor(
                new FileExporter(_traceDirectory.GetTraceDirectory())));
    }
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using Core.Abstractions;
using Core.Telemetry;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using System.Management.Automation;

namespace Microsoft.Azure.Azclips.Cmdlets.Accounts.Telemetry;

public class PSTelemetryProvider : DefaultTelemetryProvider
{
    public override string ShellType => "pwsh";

    public override IReadOnlyCollection<KeyValuePair<string, object?>> ActivityTags { get; } =
    [
        new(TelemetryTags.PowerShellVersion, PSVersionInfo.PSVersion.ToString()),
        new(TelemetryTags.CodingAgent,
            CodingAgentDetector.Detect(Environment.GetEnvironmentVariable) ?? CodingAgentDetector.None),
    ];

    // The Enabled check no longer lives here — TelemetryService gates every
    // Start*Activity call at runtime so telemetry.enabled changes take effect on
    // the next cmdlet without requiring a module reload.
    public PSTelemetryProvider(
        IEnumerable<BaseProcessor<Activity>> filterProcessors,
        ITelemetrySender sender,
        IConfigurationService configuration)
    {
        ActivitySource = new ActivitySource(ClientType.PowerShell.ToString());
        var builder = Sdk.CreateTracerProviderBuilder()
            .AddSource(ClientType.PowerShell.ToString())
            .ConfigureResource(r => r.AddService(ProcessUtils.GetRunningProcess()));

        builder.AddHttpClientInstrumentation(options =>
        {
            options.FilterHttpRequestMessage = _ => HttpActivityEnricher.ShouldCollect(configuration);
            // Direct exporters cannot filter ActivityEvent attributes safely.
            options.RecordException = false;
            options.EnrichWithHttpRequestMessage = HttpActivityEnricher.Enrich;
        });

        foreach (var processor in filterProcessors)
        {
            builder.AddProcessor(processor);
        }

        sender.ConfigureExporter(builder);
        TracerProvider = builder.Build();
    }
}

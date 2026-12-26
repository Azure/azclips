// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using Core.Abstractions;
using OpenTelemetry.Trace;

namespace Core.Telemetry.Instrumentation;

public class DefaultTelemetryProvider : ITelemetryProvider
{
    private readonly ICodingAgentTelemetry _codingAgentTelemetry;

    public ActivitySource ActivitySource { get; protected init; }
    public TracerProvider TracerProvider { get; protected init; }
    public virtual string? ShellType => null;
    public virtual IReadOnlyCollection<KeyValuePair<string, object?>> ActivityTags => [];

    // Shared by CLI/PS/TUI so each provider doesn't redo coding-agent detection itself.
    public virtual IReadOnlyCollection<KeyValuePair<string, object?>> GetDynamicActivityTags() =>
        [new(TelemetryTags.CodingAgent, _codingAgentTelemetry.Resolve())];

    public DefaultTelemetryProvider(ICodingAgentTelemetry codingAgentTelemetry)
    {
        _codingAgentTelemetry = codingAgentTelemetry;
        ActivitySource = new ActivitySource("Default");
        TracerProvider = TracerProvider.Default;
    }
}

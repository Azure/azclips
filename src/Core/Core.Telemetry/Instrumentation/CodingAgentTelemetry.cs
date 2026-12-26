// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Telemetry.Instrumentation;

// azclips-specific wrapper around the ported CodingAgentDetector (CodingAgentDetector.cs).
// Keeping this separate means CodingAgentDetector.cs itself stays a clean port, so a future
// swap to an Aspire NuGet package only needs to change what this file constructs.
public sealed class CodingAgentTelemetry(IEnvironment environment) : ICodingAgentTelemetry
{
    // Emitted when no known agent marker is detected, so new human traffic is
    // distinguishable from older builds that did not send codingAgent at all.
    public const string None = "none";

    public string Resolve() => new CodingAgentDetector(environment).GetCodingAgent() ?? None;
}

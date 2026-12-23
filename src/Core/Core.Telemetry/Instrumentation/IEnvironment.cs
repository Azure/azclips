// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Telemetry.Instrumentation;

// Minimal subset of environment access CodingAgentDetector needs. Mirrors the shape of
// Aspire's IEnvironment (https://github.com/microsoft/aspire/blob/main/src/Aspire.Cli/IEnvironment.cs)
// so that if Aspire ships this detector in a public package, swapping our local port for
// theirs only touches this file and CodingAgentDetector.cs, not any caller.
public interface IEnvironment
{
    string? GetEnvironmentVariable(string variable);
}

public sealed class SystemEnvironment : IEnvironment
{
    public string? GetEnvironmentVariable(string variable) => Environment.GetEnvironmentVariable(variable);
}

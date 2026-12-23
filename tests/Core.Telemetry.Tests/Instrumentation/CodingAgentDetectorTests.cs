// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Telemetry.Instrumentation;
using Xunit;

namespace Core.Telemetry.Tests.Instrumentation;

public sealed class CodingAgentDetectorTests
{
    [Theory]
    [InlineData("CLAUDECODE", "claude")]
    [InlineData("COPILOT_CLI", "copilot-cli")]
    [InlineData("CODEX_CLI", "codex")]
    [InlineData("AGENT_CLI", "generic_agent")]
    public void GetCodingAgent_RecognizesPresenceMarkers_WithoutReturningValues(string variable, string agent)
    {
        Assert.Equal(agent, Detect(new() { [variable] = "/private/value-not-for-telemetry" }));
    }

    [Fact]
    public void GetCodingAgent_IgnoresEmptyMarkers_ExceptOpenCodePid()
    {
        Assert.Null(Detect(new() { ["COPILOT_CLI"] = "" }));
        Assert.Equal("opencode", Detect(new() { ["OPENCODE_PID"] = "" }));
    }

    [Theory]
    [InlineData("AI_AGENT", "github_copilot_vscode_agent", "copilot-vscode")]
    [InlineData("OR_APP_NAME", "Aider", "aider")]
    [InlineData("OPENCODE", "1", "opencode")]
    [InlineData("OPENCODE", "0", null)]
    [InlineData("AI_AGENT", "unknown", null)]
    public void GetCodingAgent_RequiresKnownValues(string variable, string value, string? agent)
    {
        Assert.Equal(agent, Detect(new() { [variable] = value }));
    }

    [Fact]
    public void GetCodingAgent_ReturnsAllMatchesInStableOrder_WithoutDuplicates()
    {
        Assert.Equal("claude, copilot-cli, generic_agent", Detect(new()
        {
            ["AGENT_CLI"] = "1",
            ["COPILOT_CLI"] = "1",
            ["COPILOT_MODEL"] = "private-model",
            ["CLAUDECODE"] = "1",
        }));
    }

    [Fact]
    public void GetCodingAgent_ReturnsNull_WhenNoKnownMarkersExist()
    {
        Assert.Null(Detect(new() { ["TERM_PROGRAM"] = "vscode", ["CI"] = "true" }));
    }

    private static string? Detect(Dictionary<string, string> environment) =>
        new CodingAgentDetector(new StubEnvironment(environment)).GetCodingAgent();

    private sealed class StubEnvironment(Dictionary<string, string> values) : IEnvironment
    {
        public string? GetEnvironmentVariable(string variable) => values.GetValueOrDefault(variable);
    }
}

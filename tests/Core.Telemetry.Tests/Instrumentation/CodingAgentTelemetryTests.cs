// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Telemetry.Instrumentation;
using Moq;
using Xunit;

namespace Core.Telemetry.Tests.Instrumentation;

public sealed class CodingAgentTelemetryTests
{
    [Fact]
    public void Resolve_ReturnsNone_WhenNoKnownMarkersExist()
    {
        var environment = new Mock<IEnvironment>();
        environment.Setup(e => e.GetEnvironmentVariable(It.IsAny<string>())).Returns((string?)null);

        Assert.Equal(CodingAgentTelemetry.None, new CodingAgentTelemetry(environment.Object).Resolve());
    }

    [Fact]
    public void Resolve_ReturnsAgentName_WhenMarkerPresent()
    {
        var environment = new Mock<IEnvironment>();
        environment.Setup(e => e.GetEnvironmentVariable("CLAUDECODE")).Returns("1");
        var telemetry = new CodingAgentTelemetry(environment.Object);

        Assert.Equal("claude", telemetry.Resolve());
    }

    [Fact]
    public void SystemEnvironment_DelegatesToProcessEnvironment()
    {
        const string variable = "AZCLIPS_CODING_AGENT_DETECTOR_TEST_VAR";
        Environment.SetEnvironmentVariable(variable, "probe-value");
        try
        {
            Assert.Equal("probe-value", new SystemEnvironment().GetEnvironmentVariable(variable));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }
}

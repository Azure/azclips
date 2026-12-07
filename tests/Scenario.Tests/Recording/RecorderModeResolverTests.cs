using Tests.Recording;

namespace Scenario.Tests;

/// <summary>
/// Covers the <c>AZURE_TEST_MODE</c> switch: default to playback, accept explicit mode names
/// case-insensitively, and reject anything else. Lives in the scenario collection because
/// <see cref="RecorderModeResolver.FromEnvironment"/> reads a process-wide variable.
/// </summary>
[Collection("Scenario Tests")]
public class RecorderModeResolverTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_DefaultsToPlayback_WhenUnset(string? value)
    {
        Assert.Equal(RecorderMode.Playback, RecorderModeResolver.Parse(value));
    }

    [Theory]
    [InlineData("Record", RecorderMode.Record)]
    [InlineData("record", RecorderMode.Record)]
    [InlineData("RECORD", RecorderMode.Record)]
    [InlineData("  Record  ", RecorderMode.Record)]
    [InlineData("Playback", RecorderMode.Playback)]
    [InlineData("playback", RecorderMode.Playback)]
    [InlineData("Live", RecorderMode.Live)]
    [InlineData("live", RecorderMode.Live)]
    [InlineData("LIVE", RecorderMode.Live)]
    [InlineData("  Live  ", RecorderMode.Live)]
    public void Parse_MapsModeNames_CaseInsensitively(string value, RecorderMode expected)
    {
        Assert.Equal(expected, RecorderModeResolver.Parse(value));
    }

    [Theory]
    [InlineData("Recrod")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("999")]
    [InlineData("Record,Playback")]
    [InlineData("Record,Live")]
    public void Parse_Throws_OnUnrecognizedValue(string value)
    {
        var exception = Assert.Throws<ArgumentException>(() => RecorderModeResolver.Parse(value));
        Assert.Contains(RecorderModeResolver.EnvironmentVariable, exception.Message);
        Assert.Contains(value, exception.Message);
    }

    [Fact]
    public void FromEnvironment_ReadsTheVariable_AndRestores()
    {
        var original = Environment.GetEnvironmentVariable(RecorderModeResolver.EnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(RecorderModeResolver.EnvironmentVariable, null);
            Assert.Equal(RecorderMode.Playback, RecorderModeResolver.FromEnvironment());

            Environment.SetEnvironmentVariable(RecorderModeResolver.EnvironmentVariable, "Record");
            Assert.Equal(RecorderMode.Record, RecorderModeResolver.FromEnvironment());

            Environment.SetEnvironmentVariable(RecorderModeResolver.EnvironmentVariable, "Live");
            Assert.Equal(RecorderMode.Live, RecorderModeResolver.FromEnvironment());
        }
        finally
        {
            Environment.SetEnvironmentVariable(RecorderModeResolver.EnvironmentVariable, original);
        }
    }

    [Fact]
    public void ModeValues_PreserveExistingRecordAndPlaybackValues()
    {
        Assert.Equal(0, (int)RecorderMode.Record);
        Assert.Equal(1, (int)RecorderMode.Playback);
        Assert.Equal(2, (int)RecorderMode.Live);
    }
}

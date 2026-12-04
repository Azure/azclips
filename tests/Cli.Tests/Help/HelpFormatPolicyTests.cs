// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Cli.Help;
using Core.Cli.Parser;

namespace Cli.Tests;

public class HelpFormatPolicyTests
{
    [Theory]
    [InlineData("terminal", null, HelpFormat.Terminal)]
    [InlineData("online", null, HelpFormat.Online)]
    [InlineData("online", HelpFormat.Terminal, HelpFormat.Terminal)]
    [InlineData("terminal", HelpFormat.Online, HelpFormat.Online)]
    public void Resolve_ExplicitThenConfiguredThenDefault(string preference, HelpFormat? selected, HelpFormat expected)
    {
        var request = new HelpRequest(["vm", "list"]) { IsExplicit = true, Format = selected };
        Assert.Equal(expected, HelpFormatPolicy.Resolve(request, () => preference));
    }

    [Theory]
    [InlineData("")]
    [InlineData("version")]
    [InlineData("--version")]
    public void Resolve_RootAndVersionIgnorePreference(string path)
    {
        var request = new HelpRequest(path.Length == 0 ? [] : [path]) { IsExplicit = true };
        Assert.Equal(HelpFormat.Terminal, HelpFormatPolicy.Resolve(request,
            () => throw new InvalidOperationException("Preference must not be read.")));
        Assert.Equal(HelpFormat.Online, HelpFormatPolicy.Resolve(request with { Format = HelpFormat.Online },
            () => throw new InvalidOperationException("Explicit mode must not read preference.")));
    }

    [Fact]
    public void Resolve_AutomaticErrorHelpNeverUsesPreferenceOrOnlineMode()
    {
        var request = ErrorHelpPolicy.CommandHelpRequest(
            new CommandInvocation("Compute", "vm create", new Dictionary<string, object>()));
        Assert.Equal(HelpFormat.Terminal, HelpFormatPolicy.Resolve(request,
            () => throw new InvalidOperationException("Automatic help must not read preference.")));
        Assert.Equal(HelpFormat.Terminal, HelpFormatPolicy.Resolve(request with { Format = HelpFormat.Online },
            () => throw new InvalidOperationException("Automatic help must ignore an online mode.")));
    }

    [Fact]
    public void Resolve_InvalidPreferenceIsNotSilentlyIgnored()
    {
        var error = Assert.ThrowsAny<AzclipsErrorException>(() =>
            HelpFormatPolicy.Resolve(new HelpRequest(["vm"]) { IsExplicit = true }, () => "invalid"));
        Assert.Equal(2, error.ExitCode);
        Assert.Contains("terminal, online", error.Message);
    }
}

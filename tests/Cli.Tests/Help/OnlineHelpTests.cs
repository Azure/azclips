// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using Core.Abstractions;
using Core.Cli.Help;
using Core.Cli.Parser;
using Moq;

namespace Cli.Tests;

public class OnlineHelpTests
{
    [Theory]
    [InlineData("terminal", "Terminal")]
    [InlineData("ONLINE", "Online")]
    public void Preference_SelectsDestinationWithoutOverridingSections(string preference, string expected)
    {
        var request = new HelpRequest(["vm", "create"], HelpRequestOrigin.Explicit, Sections: ["examples"]);

        Assert.Equal(expected, HelpOutputPolicy.Resolve(request, () => preference).ToString());
    }

    [Theory]
    [InlineData(false, null, "Terminal")]
    [InlineData(false, "Online", "Terminal")]
    [InlineData(true, "Terminal", "Terminal")]
    [InlineData(true, "Online", "Online")]
    public void AutomaticHelpAndOverrides_DoNotReadPreference(
        bool explicitHelp, string? requested, string expected)
    {
        Assert.Equal(expected, HelpOutputPolicy.Resolve(
            new HelpRequest(["vm"],
                explicitHelp ? HelpRequestOrigin.Explicit : HelpRequestOrigin.Synthesized,
                requested is null ? null : Enum.Parse<HelpOutput>(requested)),
            () => throw new InvalidOperationException("Preference must not be read.")).ToString());
    }

    [Fact]
    public void InvalidPreference_IsActionableWhenNeeded()
    {
        var error = Assert.Throws<InvalidInputException>(() => HelpOutputPolicy.Resolve(
            new HelpRequest(["vm"], HelpRequestOrigin.Explicit), () => "browser"));

        Assert.Contains("clients.cli.help.output", error.Message);
        Assert.Contains("--help output=terminal", error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("examples")]
    [InlineData("examples,arguments")]
    public void OnlineCommand_OpensExactUrlAndDisposesHandle_WithoutRenderingTerminal(string? sections)
    {
        const string url = "https://learn.microsoft.com/cli/azure/vm?view=azure-cli-preview#az-vm-create";
        var handle = new Mock<IDisposable>(MockBehavior.Strict);
        handle.Setup(handle => handle.Dispose());
        var launches = 0;
        var browser = new StubHelpBrowserLauncher(uri =>
        {
            Assert.Equal(url, uri.AbsoluteUri);
            launches++;
            return handle.Object;
        });
        var selection = sections?.Split(',');
        var renderer = new OnlineHelpRenderer(new RuntimeHelpRenderer(selection), browser, selection is not null);

        var lines = renderer.RenderCommand(Command(url), null);

        Assert.Contains(lines, line => line.Contains(url, StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("# ", StringComparison.Ordinal));
        Assert.Equal(sections is not null, lines.Any(line => line.Contains("Section selection", StringComparison.Ordinal)));
        Assert.Equal(1, launches);
        handle.Verify(handle => handle.Dispose(), Times.Once);
    }

    [Theory]
    [InlineData("http://example.test/help")]
    [InlineData("file:///C:/help.html")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/relative/help")]
    [InlineData("not a url")]
    public void InvalidUrl_IsRejectedBeforeLaunch(string url)
    {
        var browser = UnexpectedBrowser();
        var renderer = new OnlineHelpRenderer(new RuntimeHelpRenderer(), browser, false);

        var error = Assert.Throws<InvalidInputException>(() => renderer.RenderCommand(Command(url), null));

        Assert.Contains("absolute HTTPS", error.Message);
        Assert.Contains("--help output=terminal", error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingMetadata_FallsBackToRequestedTerminalSections(bool group)
    {
        var browser = UnexpectedBrowser();
        var renderer = new OnlineHelpRenderer(new RuntimeHelpRenderer(["examples"]), browser, true);

        var lines = group
            ? new OnlineHelpRenderer(new RuntimeHelpRenderer(["commands"]), browser, true)
                .RenderGroup(new RuntimeHelpGroup("unpublished", "Group", [], []), null)
            : renderer.RenderCommand(Command(null), null);

        Assert.Contains("unavailable", lines[0]);
        Assert.Equal(group ? "# COMMANDS" : "# EXAMPLES", lines[1]);
        Assert.Equal("(none)", lines[2]);
    }

    [Fact]
    public void RootWithoutMetadata_ExplainsTerminalFallback()
    {
        var browser = UnexpectedBrowser();
        var renderer = new OnlineHelpRenderer(new RuntimeHelpRenderer(["groups"]), browser, true);

        var lines = renderer.RenderRoot([], null);

        Assert.Contains("unavailable", lines[0]);
        Assert.Contains("# GROUPS", lines);
    }

    [Fact]
    public void InapplicableSections_AreRejectedBeforeLaunch()
    {
        var browser = UnexpectedBrowser();
        var renderer = new OnlineHelpRenderer(new RuntimeHelpRenderer(["commands"]), browser, true);

        Assert.Throws<UsageErrorException>(() =>
            renderer.RenderCommand(Command("https://example.test/help"), null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LaunchFailure_IncludesUrlAndTerminalHint(bool nullProcess)
    {
        const string url = "https://example.test/help#command";
        var browser = new StubHelpBrowserLauncher(_ =>
            nullProcess ? null : throw new Win32Exception("No browser available."));
        var renderer = new OnlineHelpRenderer(new RuntimeHelpRenderer(), browser, false);

        var error = Assert.Throws<AzclipsErrorException>(() => renderer.RenderCommand(Command(url), null));

        Assert.Equal("OnlineHelpLaunchFailed", error.Code);
        Assert.Equal(1, error.ExitCode);
        Assert.Contains(url, error.Message);
        Assert.Contains("--help output=terminal", error.Message);
    }

    private static RuntimeHelpCommand Command(string? url) =>
        new("vm create", "Summary", "Description", [], [], []) { OnlineVersion = url };

    private static StubHelpBrowserLauncher UnexpectedBrowser() =>
        new(_ => throw new InvalidOperationException("Browser must not be launched."));
}

internal sealed class StubHelpBrowserLauncher(Func<Uri, IDisposable?> open) : IHelpBrowserLauncher
{
    public IDisposable? Open(Uri destination) => open(destination);
}

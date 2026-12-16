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

        Assert.Equal(sections is null
            ? [$"Opening your web browser at {url}."]
            : new[] {
                "Section selection isn't supported for online help; opening all help for 'az vm create'.",
                $"Opening your web browser at {url}."
            }, lines);
        Assert.Equal(1, launches);
        handle.Verify(handle => handle.Dispose(), Times.Once);
    }

    [Theory]
    [InlineData("vm")]
    [InlineData("deployment group")]
    public void OnlineGroupWithSections_NamesResolvedGroup(string path)
    {
        const string url = "https://example.test/help";
        var browser = new StubHelpBrowserLauncher(_ => new Mock<IDisposable>().Object);
        var renderer = new OnlineHelpRenderer(new RuntimeHelpRenderer(["subgroups"]), browser, true);

        Assert.Equal(
            [$"Section selection isn't supported for online help; opening all help for 'az {path}'.",
             $"Opening your web browser at {url}."],
            renderer.RenderGroup(new(path, "", [], []) { OnlineVersion = url }, null));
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

        var invocation = group ? "az unpublished" : "az vm create";
        Assert.Equal(
            [$"Online help is unavailable for '{invocation}'; showing terminal help instead.",
             $"No {(group ? "commands" : "examples")} are available for '{invocation}'.",
             $"Run '{invocation} --help output=terminal' to view all help."], lines);
    }

    [Fact]
    public void RootWithoutMetadata_ExplainsTerminalFallback()
    {
        var browser = UnexpectedBrowser();
        var renderer = new OnlineHelpRenderer(new RuntimeHelpRenderer(["groups"]), browser, true);

        var lines = renderer.RenderRoot([], null);

        Assert.Equal(
            ["Online help is unavailable for 'az'; showing terminal help instead.",
             "No groups are available for 'az'.",
             "Run 'az --help output=terminal' to view all help."], lines);
    }

    [Fact]
    public void InapplicableSections_AreRejectedBeforeLaunch()
    {
        var browser = UnexpectedBrowser();
        var renderer = new OnlineHelpRenderer(new RuntimeHelpRenderer(["commands"]), browser, true);

        var error = Assert.Throws<UsageErrorException>(() =>
            renderer.RenderCommand(Command("https://example.test/help"), null));

        Assert.Equal(2, error.ExitCode);
        Assert.Contains("Help section 'commands' is not available for 'az vm create'.", error.Message);
        Assert.Contains("Run 'az vm create --help output=terminal' to view all help.", error.Message);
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

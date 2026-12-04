// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Cli.Exceptions;
using Core.Cli.Help;
using Core.Extensions;
using Core.Runtime;
using Moq;

namespace Cli.Tests;

[Collection("Azclips Service Provider Tests")]
public class RuntimeHelpDispatcherTests
{
    [Theory]
    [InlineData("http://example.test/help")]
    [InlineData("file:///C:/Windows/notepad.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("relative/help")]
    [InlineData("https://example.test/custom?view=preview#command")]
    public void OnlineHelp_PackagedMarkdownIsValidatedBeforeLaunching(string url)
    {
        var verb = "online-launch-" + Guid.NewGuid().ToString("N");
        var helpDir = Path.Combine(AppContext.BaseDirectory, "help", verb);
        using var output = new StringWriter();
        var opened = new List<Uri>();
        try
        {
            Directory.CreateDirectory(helpDir);
            File.WriteAllText(Path.Combine(helpDir, "list.md"),
                $"---\nsummary: Packaged help.\nonline version: {url}\n---\n");
            var dispatcher = CreateDispatcher([MakeInfo("Test.Online", [$"{verb} list"])], output,
                openBrowser: opened.Add);
            if (url.StartsWith("https:", StringComparison.Ordinal))
            {
                Assert.Equal(0, dispatcher.RenderExtensionHelp([verb, "list"], HelpFormat.Online));
                Assert.Equal(url, Assert.Single(opened).AbsoluteUri);
            }
            else
            {
                var error = Assert.Throws<AzclipsErrorException>(() =>
                    dispatcher.RenderExtensionHelp([verb, "list"], HelpFormat.Online));
                Assert.Equal("InvalidOnlineHelpUri", error.Code);
                Assert.Empty(opened);
                Assert.Empty(output.ToString());
            }
        }
        finally
        {
            if (Directory.Exists(helpDir))
            {
                Directory.Delete(helpDir, recursive: true);
            }
        }
    }

    [Fact]
    public void OnlineHelp_NullProcessResultIsAnActionableFailure()
    {
        using var output = new StringWriter();
        var dispatcher = CreateDispatcher([MakeInfo("Test.Online", ["vm list"])], output,
            openBrowser: uri => HelpBrowser.Open(uri, startInfo =>
            {
                Assert.Equal(uri.AbsoluteUri, startInfo.FileName);
                Assert.True(startInfo.UseShellExecute);
                return null;
            }));
        var error = Assert.Throws<AzclipsErrorException>(() =>
            dispatcher.RenderExtensionHelp(["vm", "list"], HelpFormat.Online));
        Assert.Equal("OnlineHelpLaunchFailed", error.Code);
        Assert.Contains("https://learn.microsoft.com/cli/azure/vm?", error.Message);
        Assert.Contains("--help=terminal", error.Message);
    }

    [Theory]
    [InlineData("vm", "https://learn.microsoft.com/cli/azure/vm?view=azure-cli-preview")]
    [InlineData("vm list", "https://learn.microsoft.com/cli/azure/vm?view=azure-cli-preview#az-vm-list")]
    [InlineData("network vnet", "https://learn.microsoft.com/cli/azure/network/vnet?view=azure-cli-preview")]
    [InlineData("login", "https://learn.microsoft.com/cli/azure/reference-index?view=azure-cli-preview#az-login")]
    public void OnlineHelp_UsesResolvedAuthoredUrlWithoutRendering(string path, string expected)
    {
        using var output = new StringWriter();
        var opened = new List<Uri>();
        var info = MakeInfo("Test.Online", ["vm list", "network vnet list", "login"]);
        var renderer = new Mock<IHelpRenderer>(MockBehavior.Strict);
        var dispatcher = CreateDispatcher([info], output, renderer: renderer.Object, openBrowser: opened.Add);

        Assert.Equal(0, dispatcher.RenderExtensionHelp(path.Split(' '), HelpFormat.Online));
        Assert.Equal(expected, Assert.Single(opened).AbsoluteUri);
        Assert.Contains(expected, output.ToString());
        Assert.DoesNotContain("# COMMAND", output.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("version")]
    [InlineData("--version")]
    public void OnlineRootAndVersion_ExplainAndRenderTerminalWithoutOpening(string path)
    {
        using var output = new StringWriter();
        var dispatcher = CreateDispatcher([], output,
            openBrowser: _ => throw new InvalidOperationException("Must not launch."));
        Assert.Equal(0, path.Length == 0 ? dispatcher.RenderRoot(HelpFormat.Online)
            : dispatcher.RenderExtensionHelp([path], HelpFormat.Online));
        Assert.Contains("Showing terminal help instead", output.ToString());
        Assert.Contains("--help=terminal", output.ToString());
        if (path.Length > 0)
        {
            Assert.Contains("az version:", output.ToString());
        }
    }

    [Fact]
    public void OnlineHelp_LaunchFailureIncludesUrlAndTerminalEscapeHatch()
    {
        using var output = new StringWriter();
        var dispatcher = CreateDispatcher([MakeInfo("Test.Online", ["vm list"])], output,
            openBrowser: _ => throw new System.ComponentModel.Win32Exception("No URL handler."));
        var error = Assert.Throws<AzclipsErrorException>(() =>
            dispatcher.RenderExtensionHelp(["vm", "list"], HelpFormat.Online));
        Assert.Equal("OnlineHelpLaunchFailed", error.Code);
        Assert.Equal(1, error.ExitCode);
        Assert.Contains("https://learn.microsoft.com/cli/azure/vm?", error.Message);
        Assert.Contains("az vm list --help=terminal", error.Message);
        Assert.Empty(output.ToString());
    }

    [Fact]
    public void OnlineHelp_MissingAuthoredUrlDoesNotInventOne()
    {
        using var output = new StringWriter();
        var dispatcher = CreateDispatcher([MakeInfo("Test.Online", ["no-online-test list"])], output,
            openBrowser: _ => throw new InvalidOperationException("Must not launch."));
        var error = Assert.Throws<AzclipsErrorException>(() =>
            dispatcher.RenderExtensionHelp(["no-online-test", "list"], HelpFormat.Online));
        Assert.Equal("OnlineHelpUnavailable", error.Code);
        Assert.Contains("--help=terminal", error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("timing")]
    [InlineData("timing group")]
    [InlineData("timing group leaf")]
    [InlineData("timing leaf")]
    [InlineData("timing-root")]
    [InlineData("version")]
    public void HelpTiming_ShouldIncludeRenderingAndWriting(string path)
    {
        var timeline = new CommandTimingRecorder();
        var renderer = new Mock<IHelpRenderer>(MockBehavior.Strict);
        var output = new Mock<TextWriter>(MockBehavior.Strict);
        var written = new List<string>();
        var renderCalls = 0;
        void AssertTimingOpen()
        {
            var measurement = Assert.Single(timeline.Capture().Measurements,
                row => row.Name == "Help render/output");
            Assert.False(measurement.IsComplete);
        }
        string[] Render()
        {
            AssertTimingOpen();
            renderCalls++;
            return ["first line", "second line"];
        }
        renderer.Setup(renderer => renderer.RenderRoot(It.IsAny<IEnumerable<RuntimeHelpGroup>>(), It.IsAny<uint?>()))
            .Returns(Render);
        renderer.Setup(renderer => renderer.RenderGroup(It.IsAny<RuntimeHelpGroup>(), It.IsAny<uint?>()))
            .Returns(Render);
        renderer.Setup(renderer => renderer.RenderCommand(It.IsAny<RuntimeHelpCommand>(), It.IsAny<uint?>()))
            .Returns(Render);
        output.Setup(output => output.WriteLine(It.IsAny<string>()))
            .Callback<string>(line =>
            {
                AssertTimingOpen();
                written.Add(line);
            });
        var info = MakeInfo("Test.Timing", ["timing leaf", "timing group leaf", "timing-root"]);
        var dispatcher = CreateDispatcher([info], output.Object, renderer: renderer.Object, performance: timeline);

        var exit = path.Length == 0 ? dispatcher.RenderRoot() : dispatcher.RenderExtensionHelp(path.Split(' '));

        Assert.Equal(0, exit);
        Assert.Equal(1, renderCalls);
        Assert.Equal(["first line", "second line"], written);
        Assert.True(Assert.Single(timeline.Capture().Measurements,
            row => row.Name == "Help render/output").IsComplete);
    }

    [Fact]
    public void ShouldBoldHeaders_ShouldSuppressAnsiForArbitraryWriter()
    {
        using var output = new StringWriter();

        Assert.False(RuntimeHelpDispatcher.ShouldBoldHeaders(output));
    }

    [Fact]
    public void ShouldBoldHeaders_ShouldUseOutputPolicyForConsoleOut()
    {
        var originalNoColor = Environment.GetEnvironmentVariable("NO_COLOR");
        try
        {
            Environment.SetEnvironmentVariable("NO_COLOR", "1");

            Assert.False(RuntimeHelpDispatcher.ShouldBoldHeaders(Console.Out));
        }
        finally
        {
            Environment.SetEnvironmentVariable("NO_COLOR", originalNoColor);
        }
    }

    [Fact]
    public void ShouldBoldHeaders_ShouldHonorForceColorForArbitraryWriterOnlyThroughPolicyInput()
    {
        var originalNoColor = Environment.GetEnvironmentVariable("NO_COLOR");
        var originalForceColor = Environment.GetEnvironmentVariable("FORCE_COLOR");
        try
        {
            Environment.SetEnvironmentVariable("NO_COLOR", null);
            Environment.SetEnvironmentVariable("FORCE_COLOR", "1");

            Assert.False(RuntimeHelpDispatcher.ShouldBoldHeaders(new StringWriter()));
            Assert.True(ColorPolicy.ShouldEmitColor(targetIsRedirected: true));
        }
        finally
        {
            Environment.SetEnvironmentVariable("NO_COLOR", originalNoColor);
            Environment.SetEnvironmentVariable("FORCE_COLOR", originalForceColor);
        }
    }

    [Fact]
    public void RenderExtensionHelp_ShouldCombineSharedGroupContributions_AndResolveEachCommand()
    {
        var first = MakeInfo("A.First", ["shared item list", "other show"]);
        var second = MakeInfo("Z.Second", ["SHARED run"]);
        using var output = new StringWriter();
        var dispatcher = CreateDispatcher([second, first], output);

        Assert.Equal(0, dispatcher.RenderExtensionHelp(["shared"]));
        Assert.Contains("item", output.ToString());
        Assert.Contains("run", output.ToString());
        Assert.DoesNotContain("other", output.ToString());

        foreach (var path in new[] { new[] { "shared", "item", "list" }, new[] { "shared", "run" } })
        {
            output.GetStringBuilder().Clear();
            Assert.Equal(0, dispatcher.RenderExtensionHelp(path));
            Assert.Contains("# COMMAND", output.ToString());
            Assert.Contains($"az {string.Join(" ", path)}:", output.ToString());
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RenderExtensionHelp_ShouldRemainAvailable_WhenSharedCommandKeysConflict(
        bool rootOwnerLater, bool reverseDiscovery)
    {
        var first = MakeInfo("A.First", ["shared item clash", "shared item alpha"]);
        var second = MakeInfo("Z.Second", rootOwnerLater
            ? ["shared", "SHARED item CLASH", "shared item beta"]
            : ["SHARED item CLASH", "shared item beta"]);
        first.Commands["shared item clash"].Parameters.Add("from-first",
            new ParameterMetadata("First", "from-first", typeof(string), "First contributor.", false, [], []));
        second.Commands["SHARED item CLASH"].Parameters.Add("from-second",
            new ParameterMetadata("Second", "from-second", typeof(string), "Second contributor.", false, [], []));
        using var output = new StringWriter();
        var debug = new List<string>();
        var dispatcher = CreateDispatcher(reverseDiscovery ? [second, first] : [first, second], output, debug);

        Assert.Equal(0, dispatcher.RenderExtensionHelp(["shared", "item"]));
        var help = output.ToString();
        Assert.Contains("alpha:", help);
        Assert.Contains("beta:", help);
        Assert.Single(help.Split(Environment.NewLine),
            line => line.Equals("clash:", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(debug, message => message.Contains("duplicate help command", StringComparison.OrdinalIgnoreCase));

        output.GetStringBuilder().Clear();
        Assert.Equal(0, dispatcher.RenderExtensionHelp(["shared", "item", "clash"]));
        Assert.Contains(rootOwnerLater ? "--from-second:" : "--from-first:", output.ToString());
        Assert.DoesNotContain(rootOwnerLater ? "--from-first:" : "--from-second:", output.ToString());

        output.GetStringBuilder().Clear();
        Assert.Equal(0, dispatcher.RenderExtensionHelp(["shared", "item", "beta"]));
        Assert.Contains("# COMMAND", output.ToString());
    }

    [Theory]
    [InlineData("shared blob", "Test.Blobs")]
    [InlineData("shared blob show", "Test.Show")]
    [InlineData("shared blob show extra", "Test.Show")]
    [InlineData("single missing", "Test.Single")]
    public void RenderExtensionHelp_ShouldSuggestTheMostSpecificPackage_WhenNoContributorIsInstalled(
        string path, string expectedPackage)
    {
        var hints = new ExtensionHintTable
        {
            Leaves =
            {
                ["shared blob"] = new ExtensionHint { PackageId = "Test.Blobs" },
                ["shared blob show"] = new ExtensionHint { PackageId = "Test.Show" },
                ["single"] = new ExtensionHint { PackageId = "Test.Single" },
            },
        };
        using var output = new StringWriter();
        var dispatcher = CreateDispatcher([], output, hintTable: hints);

        var error = Assert.Throws<ExtensionNotInstalledException>(() =>
            dispatcher.RenderExtensionHelp(path.Split(' ')));
        Assert.Equal(expectedPackage, error.PackageId);
        Assert.Empty(output.ToString());
    }

    [Fact]
    public void TryResolveExtensionCore_ShouldPreferRootLeafOwner_WhenMultipleExtensionsShareVerb()
    {
        // Root-leaf owner sorts later by PackageId; without the root-leaf preference the wrong
        // extension would be chosen and `az config --help` would diverge from `az config` dispatch.
        var subOnly = MakeInfo("A.Sub", new[] { "config foo bar" });
        var rootOwner = MakeInfo("Z.Root", new[] { "config", "config show" });

        Assert.True(RuntimeHelpDispatcher.TryResolveExtensionCore(
            new[] { subOnly, rootOwner },
            "config",
            out var resolved));
        Assert.Equal("Z.Root", resolved.PackageId);
    }

    [Fact]
    public void TryResolveExtensionCore_ShouldTieBreakByPackageId_WhenNoRootLeafOwner()
    {
        var first = MakeInfo("A.Sub", new[] { "config foo" });
        var second = MakeInfo("Z.Sub", new[] { "config bar" });

        Assert.True(RuntimeHelpDispatcher.TryResolveExtensionCore(
            new[] { second, first },
            "config",
            out var resolved));
        Assert.Equal("A.Sub", resolved.PackageId);
    }

    [Fact]
    public void TryResolveExtensionCore_ShouldTieBreakByPackageId_WhenMultipleRootLeafOwners()
    {
        var first = MakeInfo("A.Root", new[] { "config", "config a" });
        var second = MakeInfo("Z.Root", new[] { "config", "config b" });

        Assert.True(RuntimeHelpDispatcher.TryResolveExtensionCore(
            new[] { second, first },
            "config",
            out var resolved));
        Assert.Equal("A.Root", resolved.PackageId);
    }

    [Fact]
    public void TryResolveExtensionCore_ShouldReturnFalse_WhenNoOwner()
    {
        var only = MakeInfo("A.Sub", new[] { "vm list" });

        Assert.False(RuntimeHelpDispatcher.TryResolveExtensionCore(
            new[] { only },
            "config",
            out _));
    }

    [Theory]
    [InlineData(typeof(TaggedRootProcessor), " [Preview,Experimental,Deprecated,GA]")]
    [InlineData(typeof(UntaggedRootProcessor), "")]
    [InlineData(typeof(object), "")]
    public void RenderRoot_ShouldDisplayRootCommandTags_WithoutChangingStandaloneHelp(Type processorType, string tagSuffix)
    {
        var info = MakeInfo("Test.Root", ["lifecycle-root"], processorType);
        using var output = new StringWriter();
        var dispatcher = CreateDispatcher([info], output);

        Assert.Equal(0, dispatcher.RenderRoot());
        Assert.Contains($"lifecycle-root{tagSuffix}", output.ToString().Split(Environment.NewLine));

        output.GetStringBuilder().Clear();

        Assert.Equal(0, dispatcher.RenderExtensionHelp(["lifecycle-root"]));
        var standaloneHelp = output.ToString();
        Assert.Contains("# COMMAND", standaloneHelp);
        Assert.Contains("az lifecycle-root:", standaloneHelp);
        Assert.DoesNotContain(" [", standaloneHelp);
    }

    [Fact]
    public void RenderRoot_ShouldNotLabelParentGroup_WhenOnlyChildCommandHasTags()
    {
        var info = MakeInfo("Test.Group", ["lifecycle-root lifecycle-root"], typeof(TaggedRootProcessor));
        using var output = new StringWriter();
        var dispatcher = CreateDispatcher([info], output);

        Assert.Equal(0, dispatcher.RenderRoot());
        Assert.Contains("lifecycle-root", output.ToString().Split(Environment.NewLine));
        Assert.DoesNotContain(" [", output.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RenderRoot_ShouldNotLabelRoot_WhenChildrenMakeItNonRunnable(bool childrenInAnotherExtension)
    {
        var root = MakeInfo(
            "A.Root",
            childrenInAnotherExtension ? ["lifecycle-root"] : ["lifecycle-root", "lifecycle-root create"],
            typeof(TaggedRootProcessor));
        var child = MakeInfo("Z.Child", ["LIFECYCLE-ROOT create"]);
        using var output = new StringWriter();
        var dispatcher = CreateDispatcher(childrenInAnotherExtension ? [root, child] : [root], output);

        Assert.Equal(0, dispatcher.RenderRoot());
        Assert.Contains("lifecycle-root", output.ToString().Split(Environment.NewLine));
        Assert.DoesNotContain(" [", output.ToString());
    }

    [Fact]
    public void RenderRoot_ShouldPreferRootOwner_OverExtensionThatOnlyAdvertisesVerb()
    {
        var advertised = MakeInfo("A.Advertised", ["bar create"], verbs: ["lifecycle-root", "bar"]);
        var root = MakeInfo("Z.Root", ["lifecycle-root"], typeof(TaggedRootProcessor));
        using var output = new StringWriter();
        var dispatcher = CreateDispatcher([advertised, root], output);

        Assert.Equal(0, dispatcher.RenderRoot());
        Assert.Contains(
            "lifecycle-root [Preview,Experimental,Deprecated,GA]",
            output.ToString().Split(Environment.NewLine));
    }

    [Fact]
    public void RenderRoot_ShouldKeepHelpAvailableAndSuppressTags_WhenLeavesConflict()
    {
        var first = MakeInfo("A.Conflict", ["conflict-root"], typeof(TaggedRootProcessor));
        var second = MakeInfo("Z.Conflict", ["conflict-root"], typeof(TaggedRootProcessor));
        var other = MakeInfo("Test.Other", ["other-root"], typeof(TaggedRootProcessor));
        var debugMessages = new List<string>();
        using var output = new StringWriter();
        var dispatcher = CreateDispatcher([first, second, other], output, debugMessages);

        Assert.Equal(0, dispatcher.RenderRoot());
        var help = output.ToString();
        var lines = help.Split(Environment.NewLine);
        Assert.Contains("# GROUPS", lines);
        Assert.Single(lines, line => line == "conflict-root");
        Assert.Contains("other-root", lines);
        Assert.Contains("version", help);
        Assert.DoesNotContain(" [", help);
        Assert.Contains(debugMessages, message =>
            message.Contains("Duplicate leaf", StringComparison.Ordinal) &&
            message.Contains("suppress", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("Test.Shared")]
    [InlineData("test.shared")]
    public void RenderRoot_ShouldKeepHelpAvailableAndSuppressTags_WhenDiscoveryPackageIdsRepeat(string secondPackageId)
    {
        var first = MakeInfo("Test.Shared", ["first-root"], typeof(TaggedRootProcessor));
        var second = MakeInfo(secondPackageId, ["second-root"], typeof(TaggedRootProcessor));
        var debugMessages = new List<string>();
        using var output = new StringWriter();
        var dispatcher = CreateDispatcher([first, second], output, debugMessages);

        Assert.Equal(0, dispatcher.RenderRoot());
        var help = output.ToString();
        var lines = help.Split(Environment.NewLine);
        Assert.Contains("first-root", lines);
        Assert.Contains("second-root", lines);
        Assert.Contains("version", help);
        Assert.DoesNotContain(" [", help);
        Assert.Contains(debugMessages, message =>
            message.Contains("routing conflict", StringComparison.OrdinalIgnoreCase) &&
            message.Contains("suppress", StringComparison.OrdinalIgnoreCase));
    }

    private static RuntimeHelpDispatcher CreateDispatcher(
        IReadOnlyList<DiscoveredExtensionInfo> infos,
        TextWriter output,
        List<string>? debugMessages = null,
        IHelpRenderer? renderer = null,
        CommandTimingRecorder? performance = null,
        ExtensionHintTable? hintTable = null,
        Action<Uri>? openBrowser = null)
    {
        var engine = new Mock<IEngine>(MockBehavior.Strict);
        engine.Setup(engine => engine.OpenDiscoverySession(
                It.IsAny<IList<string>>(), null, It.IsAny<OutputStreams>(), true, It.IsAny<CancellationToken>()))
            .Returns((IList<string> names, string? _, OutputStreams streams, bool _, CancellationToken _) =>
            {
                var session = new Mock<ISession>();
                session.Setup(session => session.RunAsync())
                    .Returns(() => streams.WriteOutput(
                        infos.Where(info => names.Contains(info.PackageId, StringComparer.OrdinalIgnoreCase)).ToList(),
                        CancellationToken.None));
                return session.Object;
            });

        var streams = new OutputStreams(
            WriteOutput: (_, _) => Task.CompletedTask,
            WriteVerbose: (_, _) => Task.CompletedTask,
            WriteDebug: (message, _) =>
            {
                debugMessages?.Add($"{message}");
                return Task.CompletedTask;
            },
            WriteWarning: (_, _) => Task.CompletedTask,
            WriteError: (error, _) => throw new InvalidOperationException($"Unexpected error: {error}"),
            WriteInformation: (_, _) => Task.CompletedTask);
        return new RuntimeHelpDispatcher(engine.Object, hintTable ?? ExtensionHintTable.Default, renderer ?? new RuntimeHelpRenderer(), output, streams)
        {
            SelectedPackageIds = _ => infos.Select(info => info.PackageId).ToArray(),
            Performance = performance,
            OpenBrowser = openBrowser ?? (_ => throw new InvalidOperationException("Unexpected browser launch.")),
        };
    }

    private static DiscoveredExtensionInfo MakeInfo(
        string packageId,
        IEnumerable<string> commandKeys,
        Type? processorType = null,
        IReadOnlyList<string>? verbs = null)
    {
        var commands = commandKeys.ToDictionary(
            static k => k,
            k => new CommandMetadata(
                Name: k,
                InvocationName: k,
                Aliases: [],
                FullName: k,
                AssemblyName: string.Empty,
                ProcessorType: processorType ?? typeof(object),
                Parameters: new Dictionary<string, ParameterMetadata>(),
                ParameterAliases: new Dictionary<string, string>()),
            StringComparer.OrdinalIgnoreCase);

        return new DiscoveredExtensionInfo(
            PackageId: packageId,
            ResolvedVersion: "1.0.0",
            Verbs: verbs ?? [],
            Commands: commands,
            Location: null);
    }

    [ProcessorInfo(Tags = [HelpTag.Preview, HelpTag.Experimental, HelpTag.Deprecated, HelpTag.GA])]
    private sealed class TaggedRootProcessor { }

    [ProcessorInfo]
    private sealed class UntaggedRootProcessor { }
}

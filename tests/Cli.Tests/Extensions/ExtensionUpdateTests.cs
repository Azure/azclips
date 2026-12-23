// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Configuration.Options;
using Core.DependencyInjection;
using Core.Extensions;
using Core.Runtime;
using Microsoft.Azure.Azclips.Extensions.Extension;
using Microsoft.Azure.Azclips.Extensions.Extension.Processors;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NuGet.Packaging;
using NuGet.Versioning;
using Tests.Common.Stubs;
using Tests.Common.Utilities;
using Xunit;

namespace Cli.Tests;

[Collection("Azclips Service Provider Tests")]
public sealed class ExtensionUpdateTests : IDisposable
{
    private const string PackageId = "Azclips.Tests.Fixtures.SharedAlpha";
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"extension-update-{Guid.NewGuid():N}");
    private readonly Mock<ILoggingService> _logger = new();
    private readonly Mock<IConfigurationService> _configuration = new();
    private readonly Mock<IEngine> _engine = new();
    private readonly List<DiscoveredExtensionInfo> _discovered = [];
    private readonly FileExtensionRegistryStore _store;
    private readonly string _unrelated;

    public ExtensionUpdateTests()
    {
        Directory.CreateDirectory(Feed);
        _store = new FileExtensionRegistryStore(Path.Combine(InstalledRoot, "registry.json"));
        var registry = new ExtensionRegistry();
        registry.Extensions["Tools." + PackageId] = new ExtensionRegistryEntry { Version = "9.0.0", Pinned = true };
        _store.Save(registry);
        _unrelated = JsonSerializer.Serialize(_store.Load().Extensions["Tools." + PackageId]);
        _configuration.Setup(c => c.GetConfiguration<AssemblyLoadingOptions>())
            .Returns(new AssemblyLoadingOptions { InstalledExtensionsRoot = InstalledRoot });
        _engine.Setup(e => e.OpenDiscoverySession(
                It.IsAny<IList<string>>(), It.IsAny<string?>(), It.IsAny<OutputStreams>(),
                It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns((IList<string> names, string? command, OutputStreams output, bool transient, CancellationToken cancellation) =>
            {
                var session = new Mock<ISession>();
                session.Setup(s => s.RunAsync()).Returns(() => output.WriteOutput(_discovered, CancellationToken.None));
                return session.Object;
            });
        Initialize(_store);
    }

    private string InstalledRoot => Path.Combine(_root, "installed");
    private string Feed => Path.Combine(_root, "feed");
    private string VersionDirectory(string version) => Path.Combine(InstalledRoot, PackageId, version);
    private static string FixtureDll => Path.Combine(RepoLocator.GetRepoRoot(), "tests", "Fixtures",
        "SharedAlpha", "bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0", $"{PackageId}.dll");

    private void Initialize(IExtensionRegistryStore store)
    {
        AzclipsServiceProvider.Dispose();
        AzclipsServiceProvider.OverrideRegistration(services =>
        {
            services.AddSingleton(_configuration.Object);
            services.AddSingleton(_logger.Object);
            services.AddSingleton<ITelemetryService, StubTelemetryService>();
            services.AddSingleton(_engine.Object);
            services.AddSingleton(store);
        });
        AzclipsServiceProvider.Initialize(new ClientMetadata(ClientType.CLI, "00000000-0000-0000-0000-000000000000"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void UpdateUsesDiscoveryWithoutInstallBookkeeping_AndRetainsVersions(bool bundled, bool stalePreference)
    {
        var oldDll = Discover("1.0.0", bundled);
        if (stalePreference)
        {
            SetPreference("0.1.0", pinned: false);
        }
        var before = File.ReadAllText(_store.Path);
        var oldBytes = File.ReadAllBytes(oldDll);
        CreatePackage("2.0.0");
        CreatePackage("3.0.0");

        var result = Result(new UpdateExtensionProcessor { Name = "SharedAlpha", FeedUrl = Feed });

        Assert.True(result.GetProperty("Updated").GetBoolean());
        Assert.Equal("1.0.0", result.GetProperty("PreviousVersion").GetString());
        Assert.Equal("3.0.0", result.GetProperty("Version").GetString());
        Assert.False(result.GetProperty("Pinned").GetBoolean());
        Assert.True(File.Exists(Path.Combine(VersionDirectory("3.0.0"), $"{PackageId}.dll")));
        Assert.Equal(oldBytes, File.ReadAllBytes(oldDll));
        Assert.Equal(before, File.ReadAllText(_store.Path));
        AssertStagingEmpty();
    }

    [Fact]
    public void ForcedUpdateMovesPin_AndPreservesOldAndUnrelatedVersions()
    {
        var oldDll = Discover("1.0.0");
        var sibling = Discover("1.5.0");
        var oldBytes = File.ReadAllBytes(oldDll);
        SetPreference("1.0.0", pinned: true);
        CreatePackage("2.0.0");

        var result = Result(new UpdateExtensionProcessor
        {
            Name = PackageId.ToLowerInvariant(), Version = "2.0.0", FeedUrl = Feed, Force = true,
        });

        Assert.Equal("1.0.0", result.GetProperty("PreviousVersion").GetString());
        Assert.True(result.GetProperty("Pinned").GetBoolean());
        var preference = _store.Load().Extensions[PackageId];
        Assert.True(preference.Pinned);
        Assert.Equal("2.0.0", preference.Version);
        Assert.Equal(oldBytes, File.ReadAllBytes(oldDll));
        Assert.True(File.Exists(sibling));
        AssertUnrelatedUnchanged();
        AssertStagingEmpty();
    }

    [Fact]
    public void PinnedUpdateRejectsBeforeFeedAccess()
    {
        Discover("1.0.0");
        SetPreference("1.0.0", pinned: true);
        var before = File.ReadAllText(_store.Path);

        var error = Assert.ThrowsAny<AzclipsErrorException>(() =>
            new UpdateExtensionProcessor { Name = PackageId, FeedUrl = Path.Combine(_root, "missing-feed") }.Process());

        Assert.Equal("PinViolation", error.Code);
        Assert.Equal(before, File.ReadAllText(_store.Path));
        Assert.False(Directory.Exists(VersionDirectory("2.0.0")));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ExistingTargetIsNoOp_WithoutFeedAccessOrPreferenceChanges(bool bundled, bool pinned)
    {
        var dll = Discover("1.0.0", bundled);
        Discover("2.0.0", bundled);
        if (pinned)
        {
            SetPreference("2.0.0", pinned: true);
        }
        var before = File.ReadAllText(_store.Path);
        var bytes = File.ReadAllBytes(dll);

        var result = Result(new UpdateExtensionProcessor
        {
            Name = PackageId, Version = "1.0.0.0+build", FeedUrl = Path.Combine(_root, "missing-feed"), Force = true,
        });

        Assert.False(result.GetProperty("Updated").GetBoolean());
        Assert.Equal(before, File.ReadAllText(_store.Path));
        Assert.Equal(bytes, File.ReadAllBytes(dll));
        Assert.False(result.GetProperty("Pinned").GetBoolean());
        if (bundled)
        {
            Assert.False(Directory.Exists(VersionDirectory("1.0.0")));
        }
        AssertStagingEmpty();
    }

    [Fact]
    public void LatestAlreadyBundledDoesNotCreateInstalledCopy()
    {
        Discover("2.0.0", bundled: true);
        CreatePackage("2.0.0");
        var before = File.ReadAllText(_store.Path);

        var result = Result(new UpdateExtensionProcessor { Name = PackageId, FeedUrl = Feed });

        Assert.False(result.GetProperty("Updated").GetBoolean());
        Assert.False(Directory.Exists(VersionDirectory("2.0.0")));
        Assert.Equal(before, File.ReadAllText(_store.Path));
        AssertStagingEmpty();
    }

    [Theory]
    [InlineData(false, "UsageError")]
    [InlineData(true, "ExtensionNotFound")]
    public void UpdateDoesNotFallBackToLegacySource(bool useEmptyExplicitFeed, string expectedCode)
    {
        Discover("1.0.0");
        CreatePackage("2.0.0");
        var legacyRegistry = JsonSerializer.Serialize(new
        {
            extensions = new Dictionary<string, object>
            {
                [PackageId] = new { version = "1.0.0", pinned = true, source = Feed },
            },
        });
        File.WriteAllText(_store.Path, legacyRegistry);
        var emptyFeed = Directory.CreateDirectory(Path.Combine(_root, "empty-feed")).FullName;

        var error = Assert.ThrowsAny<AzclipsErrorException>(() => new UpdateExtensionProcessor
        {
            Name = PackageId, FeedUrl = useEmptyExplicitFeed ? emptyFeed : null, Force = true,
        }.Process());

        Assert.Equal(expectedCode, error.Code);
        Assert.Equal(legacyRegistry, File.ReadAllText(_store.Path));
        Assert.False(Directory.Exists(VersionDirectory("2.0.0")));
    }

    [Theory]
    [InlineData("namespace", "VerbConflict")]
    [InlineData("leaves", "LeafConflict")]
    [InlineData("empty", "VerbConflict")]
    [InlineData("missing", "ExtensionNotFound")]
    public void FailedUpdatePreservesOldPayloadAndPin(string failure, string code)
    {
        var oldDll = Discover("1.0.0");
        var bytes = File.ReadAllBytes(oldDll);
        SetPreference("1.0.0", pinned: true);
        var before = File.ReadAllText(_store.Path);
        if (failure != "missing")
        {
            CreatePackage("2.0.0", valid: failure != "empty");
        }
        if (failure == "namespace")
        {
            _discovered.Clear();
            _discovered.Add(Candidate("1.0.0", oldDll, ["oldverb"]));
        }
        if (failure == "leaves")
        {
            _discovered.Add(new DiscoveredExtensionInfo("Other.Extension", "1.0.0", ["sharedverb"],
                new Dictionary<string, CommandMetadata>
                {
                    ["sharedverb alpha"] = new ExtensionIndex().GetCommandMetadata("extension add", ClientType.CLI),
                }, null));
        }

        var error = Assert.ThrowsAny<AzclipsErrorException>(() => new UpdateExtensionProcessor
        {
            Name = PackageId, Version = "2.0.0", FeedUrl = Feed, Force = true,
        }.Process());

        Assert.Equal(code, error.Code);
        Assert.Equal(bytes, File.ReadAllBytes(oldDll));
        Assert.False(Directory.Exists(VersionDirectory("2.0.0")));
        Assert.Equal(before, File.ReadAllText(_store.Path));
        AssertStagingEmpty();
    }

    [Fact]
    public void SaveFailureRollsBackOnlyNewPayload()
    {
        var dll = Discover("1.0.0");
        SetPreference("1.0.0", pinned: true);
        var before = File.ReadAllText(_store.Path);
        CreatePackage("2.0.0");
        var store = new Mock<IExtensionRegistryStore>();
        store.Setup(s => s.Load()).Returns(() => _store.Load());
        store.Setup(s => s.Save(It.IsAny<ExtensionRegistry>()))
            .Callback(() => Assert.True(Directory.Exists(VersionDirectory("2.0.0"))))
            .Throws(new InvalidOperationException("registry conflict"));
        Initialize(store.Object);

        var error = Assert.Throws<InvalidOperationException>(() => new UpdateExtensionProcessor
        {
            Name = PackageId, Version = "2.0.0", FeedUrl = Feed, Force = true,
        }.Process());

        Assert.Equal("registry conflict", error.Message);
        Assert.True(File.Exists(dll));
        Assert.False(Directory.Exists(VersionDirectory("2.0.0")));
        Assert.Equal(before, File.ReadAllText(_store.Path));
        AssertStagingEmpty();
    }

    [Fact]
    public void InvalidExistingDirectoryIsNotOverwrittenOrDeleted()
    {
        Discover("1.0.0");
        Directory.CreateDirectory(VersionDirectory("2.0.0"));
        var marker = Path.Combine(VersionDirectory("2.0.0"), "marker.txt");
        File.WriteAllText(marker, "keep");
        var before = File.ReadAllText(_store.Path);

        var error = Assert.ThrowsAny<AzclipsErrorException>(() => new UpdateExtensionProcessor
        {
            Name = PackageId, Version = "2.0.0", FeedUrl = Feed,
        }.Process());

        Assert.Equal("ExtensionNotFound", error.Code);
        Assert.Equal("keep", File.ReadAllText(marker));
        Assert.Equal(before, File.ReadAllText(_store.Path));
    }

    [Fact]
    public void ExistingTargetWithMalformedIndexIsRejected()
    {
        Discover("1.0.0");
        Directory.CreateDirectory(VersionDirectory("2.0.0"));
        var target = Path.Combine(VersionDirectory("2.0.0"), "Azclips.Tests.Fixtures.Malformed.dll");
        File.Copy(FixturePath("Malformed"), target);
        Assert.Throws<InvalidOperationException>(() => LeafReader.ReadContract(VersionDirectory("2.0.0")));

        var error = Assert.ThrowsAny<AzclipsErrorException>(() => new UpdateExtensionProcessor
        {
            Name = PackageId, Version = "2.0.0", FeedUrl = Feed,
        }.Process());

        Assert.Equal("ExtensionNotFound", error.Code);
    }

    [Fact]
    public void UpdateIgnoresVerbDeclarationsOutsideCanonicalIndex()
    {
        var dll = Discover("1.0.0");
        File.Delete(dll);
        var canonicalDll = Path.Combine(VersionDirectory("1.0.0"), "Azclips.Tests.Fixtures.ExtraVerb.dll");
        File.Copy(FixturePath("ExtraVerb"), canonicalDll);
        _discovered.Clear();
        _discovered.Add(Candidate("1.0.0", canonicalDll, ["primary"]));
        Assert.Equal(new[] { "primary" }, LeafReader.ReadContract(VersionDirectory("1.0.0")).Verbs);
        CreatePackage("2.0.0", fixture: "ExtraVerb");

        var result = Result(new UpdateExtensionProcessor
        {
            Name = PackageId, Version = "2.0.0", FeedUrl = Feed,
        });

        Assert.True(result.GetProperty("Updated").GetBoolean());
        Assert.Equal(new[] { "primary" },
            result.GetProperty("Verbs").EnumerateArray().Select(v => v.GetString()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExistingTargetResultUsesTargetContract(bool discovered)
    {
        Discover("2.0.0");
        Directory.CreateDirectory(VersionDirectory("1.0.0"));
        var target = Path.Combine(VersionDirectory("1.0.0"), "Azclips.Tests.Fixtures.ExtraVerb.dll");
        File.Copy(FixturePath("ExtraVerb"), target);
        if (discovered)
        {
            _discovered.Add(Candidate("1.0.0", target, ["primary"]));
        }
        Assert.Equal(new[] { "primary" }, LeafReader.ReadContract(VersionDirectory("1.0.0")).Verbs);

        var result = Result(new UpdateExtensionProcessor
        {
            Name = PackageId, Version = "1.0.0", FeedUrl = Feed,
        });

        Assert.False(result.GetProperty("Updated").GetBoolean());
        Assert.Equal("2.0.0", result.GetProperty("PreviousVersion").GetString());
        Assert.Equal("1.0.0", result.GetProperty("Version").GetString());
        Assert.Equal(new[] { "primary" },
            result.GetProperty("Verbs").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal("primary", result.GetProperty("Verb").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-version")]
    public void InvalidVersionFailsBeforeDiscovery(string version)
    {
        var error = Assert.ThrowsAny<AzclipsErrorException>(() =>
            new UpdateExtensionProcessor { Name = PackageId, Version = version }.Process());

        Assert.Equal("UsageError", error.Code);
        _engine.Verify(e => e.OpenDiscoverySession(It.IsAny<IList<string>>(), It.IsAny<string?>(),
            It.IsAny<OutputStreams>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("Missing.Extension")]
    [InlineData("sharedverb")]
    public void MissingPackageAndVerbSelectorsDoNotMutatePreferences(string name)
    {
        Discover("1.0.0");
        var before = File.ReadAllText(_store.Path);

        var error = Assert.ThrowsAny<AzclipsErrorException>(() =>
            new UpdateExtensionProcessor { Name = name, FeedUrl = Feed }.Process());

        Assert.Equal("ExtensionNotFound", error.Code);
        if (name == "sharedverb")
        {
            Assert.Contains("--name", error.Message);
        }
        Assert.Equal(before, File.ReadAllText(_store.Path));
        AssertStagingEmpty();
    }

    [Fact]
    public void UpdateValidatesAgainstSelectedContract_NotInactiveOrStaleContract()
    {
        var inactiveDll = Discover("1.0.0");
        _discovered.Clear();
        _discovered.Add(Candidate("1.0.0", inactiveDll, ["oldverb"]));
        Discover("2.0.0");
        SetPreference("1.0.0", pinned: false);
        CreatePackage("3.0.0");
        var before = File.ReadAllText(_store.Path);

        var result = Result(new UpdateExtensionProcessor { Name = PackageId, FeedUrl = Feed });

        Assert.True(result.GetProperty("Updated").GetBoolean());
        Assert.Equal("2.0.0", result.GetProperty("PreviousVersion").GetString());
        Assert.Equal(before, File.ReadAllText(_store.Path));
        Assert.True(File.Exists(inactiveDll));
        AssertStagingEmpty();
    }

    private static JsonElement Result(UpdateExtensionProcessor processor) => JsonSerializer.SerializeToElement(processor.Process());

    private string Discover(string version, bool bundled = false)
    {
        var directory = bundled ? Path.Combine(_root, "bundled", PackageId, version) : VersionDirectory(version);
        Directory.CreateDirectory(directory);
        var dll = Path.Combine(directory, $"{PackageId}.dll");
        File.Copy(FixtureDll, dll);
        _discovered.Add(Candidate(version, dll, ["sharedverb"]));
        return dll;
    }

    private static DiscoveredExtensionInfo Candidate(string version, string dll, string[] verbs) =>
        new(PackageId, version, verbs, new Dictionary<string, CommandMetadata>(), dll);

    private void SetPreference(string version, bool pinned)
    {
        var registry = _store.Load();
        registry.Extensions[PackageId] = new ExtensionRegistryEntry { Version = version, Pinned = pinned };
        _store.Save(registry);
    }

    private static string FixturePath(string fixture) => Path.Combine(RepoLocator.GetRepoRoot(), "tests", "Fixtures",
        fixture, "bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0",
        $"Azclips.Tests.Fixtures.{fixture}.dll");

    private void CreatePackage(string version, bool valid = true, string fixture = "SharedAlpha")
    {
        var builder = new PackageBuilder { Id = PackageId, Version = NuGetVersion.Parse(version), Description = "Update fixture" };
        builder.Authors.Add("Tests");
        builder.Files.Add(new PhysicalPackageFile
        {
            SourcePath = FixturePath(fixture),
            TargetPath = valid ? $"lib/net10.0/Azclips.Tests.Fixtures.{fixture}.dll" : "content/unused.dll",
        });
        using var stream = File.Create(Path.Combine(Feed, $"{PackageId}.{version}.nupkg"));
        builder.Save(stream);
    }

    private void AssertUnrelatedUnchanged() =>
        Assert.Equal(_unrelated, JsonSerializer.Serialize(_store.Load().Extensions["Tools." + PackageId]));

    private void AssertStagingEmpty()
    {
        var staging = Path.Combine(InstalledRoot, ".staging");
        Assert.True(!Directory.Exists(staging) || !Directory.EnumerateFileSystemEntries(staging).Any());
    }

    public void Dispose()
    {
        AzclipsServiceProvider.Dispose();
        Directory.Delete(_root, recursive: true);
    }
}

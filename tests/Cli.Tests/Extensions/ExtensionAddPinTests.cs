// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Cli;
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

namespace Cli.Tests;

[Collection("Azclips Service Provider Tests")]
public sealed class ExtensionAddPinTests : IDisposable
{
    private const string PackageId = "Azclips.Tests.Fixtures.SharedAlpha";
    private readonly string _root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"extension-add-{Guid.NewGuid():N}");
    private readonly Mock<ILoggingService> _logger = new();
    private readonly Mock<IConfigurationService> _configuration = new();
    private readonly Mock<IEngine> _engine = new();
    private readonly List<DiscoveredExtensionInfo> _discovered = [];
    private readonly FileExtensionRegistryStore _store;

    public ExtensionAddPinTests()
    {
        Directory.CreateDirectory(_root);
        _store = new FileExtensionRegistryStore(System.IO.Path.Combine(InstalledRoot, "registry.json"));
        _configuration.Setup(c => c.GetConfiguration<AssemblyLoadingOptions>())
            .Returns(new AssemblyLoadingOptions { InstalledExtensionsRoot = InstalledRoot });
        _engine.Setup(e => e.OpenDiscoverySession(
                It.IsAny<IList<string>>(), It.IsAny<string?>(), It.IsAny<OutputStreams>(),
                It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns((IList<string> names, string? command, OutputStreams output, bool transient, CancellationToken cancellation) =>
            {
                Assert.False(Directory.Exists(VersionDirectory("2.0.0")));
                Assert.All(new InstalledExtensionLoader(_logger.Object, _configuration.Object).GetInstalledExtensions(),
                    copy => Assert.Equal("1.0.0", copy.Version));
                var session = new Mock<ISession>();
                session.Setup(s => s.RunAsync()).Returns(() => output.WriteOutput(_discovered, CancellationToken.None));
                return session.Object;
            });
        Initialize(_store);
    }

    private string InstalledRoot => System.IO.Path.Combine(_root, "installed");
    private string VersionDirectory(string version) => System.IO.Path.Combine(InstalledRoot, PackageId, version);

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
    [InlineData(null)]
    [InlineData(" ")]
    public void AddByNameRequiresAnExplicitFeed(string? feedUrl)
    {
        var error = Assert.Throws<UsageErrorException>(() =>
            new AddExtensionProcessor { Name = PackageId, FeedUrl = feedUrl }.Process());

        Assert.Contains("--feed-url", error.Message);
        Assert.Contains("--path", error.Message);
        Assert.False(Directory.Exists(InstalledRoot));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Add_RetainsExistingVersion_AndOnlyMovesPinWhenRequested(bool fromFeed, bool wasPinned, bool pin)
    {
        InstallExisting(wasPinned);
        var oldPreferences = File.ReadAllText(_store.Path);
        var package = CreatePackage("2.0.0");
        var processor = fromFeed
            ? new AddExtensionProcessor { Name = PackageId, Version = "2.0.0", FeedUrl = System.IO.Path.GetDirectoryName(package), Pin = pin }
            : new AddExtensionProcessor { Path = package, Pin = pin };

        var result = JsonSerializer.SerializeToElement(processor.Process());

        Assert.True(File.Exists(System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll")));
        Assert.True(File.Exists(System.IO.Path.Combine(VersionDirectory("2.0.0"), $"{PackageId}.dll")));
        Assert.Equal("2.0.0", result.GetProperty("Version").GetString());
        Assert.Equal(pin, result.GetProperty("Pinned").GetBoolean());
        var preference = _store.Load().Extensions[PackageId];
        Assert.Equal(pin ? "2.0.0" : "1.0.0", preference.Version);
        Assert.Equal(wasPinned || pin, preference.Pinned);
        if (!pin)
        {
            Assert.Equal(oldPreferences, File.ReadAllText(_store.Path));
        }

        var copies = new InstalledExtensionLoader(_logger.Object, _configuration.Object).GetInstalledExtensions().ToArray();
        Assert.Equal(2, copies.Length);
        var selection = ExtensionCandidateSelector.Select(copies.Select(copy =>
            new DiscoveredExtensionInfo(PackageId, copy.Version, ["sharedverb"],
                new Dictionary<string, CommandMetadata>(), copy.Location)).ToArray(), preference);
        Assert.Equal(wasPinned && !pin ? "1.0.0" : "2.0.0", selection.Selected.ResolvedVersion);
        AssertStagingEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_WithoutPinDoesNotCreateRegistry(bool fromFeed)
    {
        var package = CreatePackage("1.0.0");
        var processor = fromFeed
            ? new AddExtensionProcessor { Name = PackageId, Version = "1.0.0", FeedUrl = System.IO.Path.GetDirectoryName(package) }
            : new AddExtensionProcessor { Path = package };

        var result = JsonSerializer.SerializeToElement(processor.Process());

        Assert.True(File.Exists(System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll")));
        Assert.False(File.Exists(_store.Path));
        Assert.False(result.GetProperty("Pinned").GetBoolean());
        var copy = Assert.Single(new InstalledExtensionLoader(_logger.Object, _configuration.Object).GetInstalledExtensions());
        Assert.Equal("1.0.0", copy.Version);
        AssertStagingEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_InstalledVersionIsNoOp_EvenWithPin(bool fromFeed)
    {
        InstallExisting(pinned: false);
        var original = File.ReadAllBytes(System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll"));
        var preferences = File.ReadAllText(_store.Path);
        // A feed install must not attempt a download when this version is already present.
        var processor = fromFeed
            ? new AddExtensionProcessor { Name = PackageId, Version = "1.0.0.0", FeedUrl = _root, Pin = true }
            : new AddExtensionProcessor { Path = CreatePackage("1.0.0", valid: false), Pin = true };

        processor.Process();

        Assert.Equal(original, File.ReadAllBytes(System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll")));
        Assert.Equal(preferences, File.ReadAllText(_store.Path));
        _engine.Verify(e => e.OpenDiscoverySession(It.IsAny<IList<string>>(), It.IsAny<string?>(),
            It.IsAny<OutputStreams>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        AssertStagingEmpty();
    }

    [Fact]
    public void Add_ValidationFailurePreservesExistingPayloadAndPreferences()
    {
        InstallExisting(pinned: true);
        var preferences = File.ReadAllText(_store.Path);

        Assert.Throws<AzclipsErrorException>(() =>
            new AddExtensionProcessor { Path = CreatePackage("2.0.0", valid: false) }.Process());

        Assert.True(File.Exists(System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll")));
        Assert.False(Directory.Exists(VersionDirectory("2.0.0")));
        Assert.Equal(preferences, File.ReadAllText(_store.Path));
        AssertStagingEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_DifferentPackageIdCasingIsNoOp_EvenWithPin(bool fromFeed)
    {
        InstallExisting(pinned: false);
        var preferences = File.ReadAllText(_store.Path);
        var original = File.ReadAllBytes(System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll"));
        var packageId = PackageId.ToLowerInvariant();
        var processor = fromFeed
            ? new AddExtensionProcessor { Name = packageId, Version = "1.0.0.0", FeedUrl = _root, Pin = true }
            : new AddExtensionProcessor { Path = CreatePackage("1.0.0", valid: false, packageId: packageId), Pin = true };

        var result = JsonSerializer.SerializeToElement(processor.Process());

        Assert.Equal(VersionDirectory("1.0.0"), result.GetProperty("InstalledExtensionPath").GetString());
        Assert.False(result.GetProperty("Pinned").GetBoolean());
        Assert.Equal(original, File.ReadAllBytes(System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll")));
        Assert.Equal(preferences, File.ReadAllText(_store.Path));
        Assert.Equal(PackageId, System.IO.Path.GetFileName(Assert.Single(
            Directory.EnumerateDirectories(InstalledRoot).Where(path => System.IO.Path.GetFileName(path) != ".staging"))));
        _engine.Verify(e => e.OpenDiscoverySession(It.IsAny<IList<string>>(), It.IsAny<string?>(),
            It.IsAny<OutputStreams>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        AssertStagingEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_DifferentPackageIdCasingReusesExistingDirectoryForNewVersion(bool fromFeed)
    {
        InstallExisting(pinned: true);
        var preferences = File.ReadAllText(_store.Path);
        var packageId = PackageId.ToLowerInvariant();
        var package = CreatePackage("2.0.0", packageId: packageId);
        var processor = fromFeed
            ? new AddExtensionProcessor { Name = packageId, Version = "2.0.0", FeedUrl = System.IO.Path.GetDirectoryName(package) }
            : new AddExtensionProcessor { Path = package };

        var result = JsonSerializer.SerializeToElement(processor.Process());

        Assert.Equal(VersionDirectory("2.0.0"), result.GetProperty("InstalledExtensionPath").GetString());
        Assert.True(File.Exists(System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll")));
        Assert.True(File.Exists(System.IO.Path.Combine(VersionDirectory("2.0.0"), $"{PackageId}.dll")));
        Assert.Equal(preferences, File.ReadAllText(_store.Path));
        Assert.Equal(PackageId, System.IO.Path.GetFileName(Assert.Single(
            Directory.EnumerateDirectories(InstalledRoot).Where(path => System.IO.Path.GetFileName(path) != ".staging"))));
        AssertStagingEmpty();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Add_IncompleteInstalledVersionFailsWithoutChangingFilesOrPreferences(bool fromFeed, bool hasUnrelatedDll)
    {
        InstallExisting(pinned: true);
        var preferences = File.ReadAllText(_store.Path);
        var incompleteDirectory = VersionDirectory("2.0.0");
        Directory.CreateDirectory(incompleteDirectory);
        if (hasUnrelatedDll)
        {
            File.Copy(typeof(ILoggingService).Assembly.Location,
                System.IO.Path.Combine(incompleteDirectory, "Core.Abstractions.dll"));
        }
        var files = Directory.GetFiles(incompleteDirectory);
        var payloads = files.Select(File.ReadAllBytes).ToArray();
        var processor = fromFeed
            ? new AddExtensionProcessor { Name = PackageId, Version = "2.0.0", FeedUrl = _root, Pin = true }
            : new AddExtensionProcessor { Path = CreatePackage("2.0.0"), Pin = true };

        var error = Assert.Throws<AzclipsErrorException>(() => processor.Process());

        Assert.Equal("ExtensionNotFound", error.Code);
        Assert.Contains("incomplete or invalid installation", error.Message);
        Assert.Contains(incompleteDirectory, error.Message);
        Assert.Contains("Move this version directory aside", error.Message);
        Assert.True(Directory.Exists(incompleteDirectory));
        Assert.Equal(files, Directory.GetFiles(incompleteDirectory));
        for (var i = 0; i < files.Length; i++)
        {
            Assert.Equal(payloads[i], File.ReadAllBytes(files[i]));
        }
        Assert.True(File.Exists(System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll")));
        Assert.Equal(preferences, File.ReadAllText(_store.Path));
        _engine.Verify(e => e.OpenDiscoverySession(It.IsAny<IList<string>>(), It.IsAny<string?>(),
            It.IsAny<OutputStreams>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        AssertStagingEmpty();
    }

    [Fact]
    public void Add_LeafConflictPreservesExistingVersionsAndPreferences()
    {
        InstallExisting(pinned: true);
        var preferences = File.ReadAllText(_store.Path);
        _discovered.Add(new DiscoveredExtensionInfo("Other.Extension", "1.0.0", ["sharedverb"],
            new Dictionary<string, CommandMetadata>
            {
                ["sharedverb alpha"] = new ExtensionIndex().GetCommandMetadata("extension add", ClientType.CLI),
            }, null));

        var error = Assert.Throws<AzclipsErrorException>(() =>
            new AddExtensionProcessor { Path = CreatePackage("2.0.0"), Pin = true }.Process());

        Assert.Equal("LeafConflict", error.Code);
        Assert.True(File.Exists(System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll")));
        Assert.False(Directory.Exists(VersionDirectory("2.0.0")));
        Assert.Equal(preferences, File.ReadAllText(_store.Path));
        AssertStagingEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_UsesOnlyCanonicalIndexContract(bool alreadyInstalled)
    {
        var package = CreatePackage("1.0.0", fixture: "ExtraVerb");
        if (alreadyInstalled)
        {
            Directory.CreateDirectory(VersionDirectory("1.0.0"));
            File.Copy(FixtureDll("ExtraVerb"),
                System.IO.Path.Combine(VersionDirectory("1.0.0"), "Azclips.Tests.Fixtures.ExtraVerb.dll"));
        }

        var result = JsonSerializer.SerializeToElement(new AddExtensionProcessor { Path = package }.Process());

        Assert.Equal("primary", result.GetProperty("Verb").GetString());
        Assert.Equal(new[] { "primary" },
            result.GetProperty("Verbs").EnumerateArray().Select(v => v.GetString()));
        var contribution = Assert.Single(result.GetProperty("Contributions").EnumerateArray());
        Assert.Equal("primary", contribution.GetProperty("Verb").GetString());
        Assert.Equal("run", contribution.GetProperty("Path").GetString());
        Assert.False(File.Exists(_store.Path));
        AssertStagingEmpty();
    }

    [Fact]
    public void Add_MalformedInstalledIndexFailsWithoutChangingFilesOrPreferences()
    {
        InstallExisting(pinned: true);
        var preferences = File.ReadAllText(_store.Path);
        Directory.CreateDirectory(VersionDirectory("2.0.0"));
        var dll = System.IO.Path.Combine(VersionDirectory("2.0.0"), "Azclips.Tests.Fixtures.Malformed.dll");
        File.Copy(FixtureDll("Malformed"), dll);
        var bytes = File.ReadAllBytes(dll);

        var error = Assert.ThrowsAny<AzclipsErrorException>(() =>
            new AddExtensionProcessor { Name = PackageId, Version = "2.0.0", FeedUrl = _root, Pin = true }.Process());

        Assert.Equal("ExtensionNotFound", error.Code);
        Assert.Contains("implement IExtensionIndex", error.Message);
        Assert.Equal(bytes, File.ReadAllBytes(dll));
        Assert.Equal(preferences, File.ReadAllText(_store.Path));
        AssertStagingEmpty();
    }

    [Fact]
    public void ForceIsRejectedForAdd_ButStillAcceptedForUpdate()
    {
        var provider = new CLIArgumentParsingProvider(new PropertyParser(_logger.Object), _logger.Object);
        var arguments = new Dictionary<string, object> { ["force"] = new List<List<string>> { new() } };
        var index = new ExtensionIndex();
        var add = index.GetCommandMetadata("extension add", ClientType.CLI);

        var error = Assert.Throws<UsageErrorException>(() =>
            provider.ParseArguments(arguments, add.Parameters, add.ParameterAliases));

        Assert.Contains("force", error.Message);
        var update = index.GetCommandMetadata("extension update", ClientType.CLI);
        Assert.Equal(true, provider.ParseArguments(arguments, update.Parameters, update.ParameterAliases)["Force"].Item2);
    }

    [Fact]
    public void Add_SaveFailureRemovesOnlyNewVersion()
    {
        InstallExisting(pinned: true);
        var preferences = File.ReadAllText(_store.Path);
        var failingStore = new Mock<IExtensionRegistryStore>();
        failingStore.Setup(s => s.Load()).Returns(() => _store.Load());
        failingStore.Setup(s => s.Save(It.IsAny<ExtensionRegistry>()))
            .Throws(new InvalidOperationException("simulated registry failure"));
        Initialize(failingStore.Object);

        var error = Assert.Throws<InvalidOperationException>(() =>
            new AddExtensionProcessor { Path = CreatePackage("2.0.0"), Pin = true }.Process());

        Assert.Equal("simulated registry failure", error.Message);
        Assert.True(File.Exists(System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll")));
        Assert.False(Directory.Exists(VersionDirectory("2.0.0")));
        Assert.Equal(preferences, File.ReadAllText(_store.Path));
        AssertStagingEmpty();
    }

    [Fact]
    public async Task Prepare_ExtractionFailureCleansStagingAndPreservesExistingVersion()
    {
        InstallExisting(pinned: true);
        var preferences = File.ReadAllText(_store.Path);
        var installer = new ExtensionInstaller(_logger.Object);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            installer.PrepareFromPackageAsync(CreatePackage("2.0.0"), cancellation.Token));

        Assert.True(File.Exists(System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll")));
        Assert.False(Directory.Exists(VersionDirectory("2.0.0")));
        Assert.Equal(preferences, File.ReadAllText(_store.Path));
        AssertStagingEmpty();
    }

    private void InstallExisting(bool pinned)
    {
        Directory.CreateDirectory(VersionDirectory("1.0.0"));
        File.Copy(FixtureDll(), System.IO.Path.Combine(VersionDirectory("1.0.0"), $"{PackageId}.dll"));
        var registry = new ExtensionRegistry();
        registry.Extensions[PackageId] = new ExtensionRegistryEntry
        {
            Version = "1.0.0",
            Pinned = pinned,
            InstalledAt = DateTimeOffset.UtcNow.AddDays(-1),
        };
        _store.Save(registry);
    }

    private string CreatePackage(string version, bool valid = true, string? packageId = null, string fixture = "SharedAlpha")
    {
        packageId ??= PackageId;
        var builder = new PackageBuilder { Id = packageId, Version = NuGetVersion.Parse(version), Description = "Add test fixture" };
        builder.Authors.Add("Tests");
        builder.Files.Add(new PhysicalPackageFile
        {
            SourcePath = FixtureDll(fixture),
            TargetPath = valid ? $"lib/net10.0/Azclips.Tests.Fixtures.{fixture}.dll" : "content/unused.dll",
        });
        var feed = System.IO.Path.Combine(_root, "feed");
        Directory.CreateDirectory(feed);
        var path = System.IO.Path.Combine(feed, $"{packageId}.{version}.nupkg");
        using var stream = File.Create(path);
        builder.Save(stream);
        return path;
    }

    private static string FixtureDll(string fixture = "SharedAlpha") => System.IO.Path.Combine(RepoLocator.GetRepoRoot(), "tests", "Fixtures",
        fixture, "bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0", $"Azclips.Tests.Fixtures.{fixture}.dll");

    private void AssertStagingEmpty()
    {
        var staging = System.IO.Path.Combine(InstalledRoot, ".staging");
        Assert.True(!Directory.Exists(staging) || !Directory.EnumerateFileSystemEntries(staging).Any());
    }

    public void Dispose()
    {
        AzclipsServiceProvider.Dispose();
        Directory.Delete(_root, recursive: true);
    }
}

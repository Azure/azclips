// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using System.Text.Json;
using Core.Abstractions.Runtime;
using Core.DependencyInjection;
using Core.Extensions;
using Core.Runtime;
using Microsoft.Azure.Azclips.Extensions.Extension.Processors;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Cli.Tests;

/// <summary>
/// Regression: pin/unpin must not lose the entry's <see cref="ExtensionRegistryEntry.Contributions"/>
/// or <see cref="ExtensionRegistryEntry.Namespaces"/>. Before the fix, <c>PinHelper.SetPinned</c>
/// rewrote the entry without copying those lists; on the next <c>Save()</c>, NormalizeEntry would
/// synthesize a single <c>(verb, "")</c> contribution from the legacy <c>Verb</c> field, erasing
/// every non-root leaf.
/// </summary>
[Collection("Azclips Service Provider Tests")]
public class ExtensionPinTests
{
    private const string PackageId = "Microsoft.Azure.Azclips.Extensions.Resources";

    private static ExtensionRegistry RegistryWithMultiLeafExtension(bool pinned)
    {
        var registry = new ExtensionRegistry();
        registry.Extensions[PackageId] = new ExtensionRegistryEntry
        {
            Verb = "deployment",
            Version = "1.0.0",
            Pinned = pinned,
            Source = "https://example/feed",
            InstalledAt = DateTimeOffset.UtcNow,
            Contributions =
            {
                new Contribution { Verb = "deployment", Path = "group create" },
                new Contribution { Verb = "deployment", Path = "group list" },
                new Contribution { Verb = "group", Path = "create" },
            },
            Namespaces = { "deployment", "group" },
        };
        return registry;
    }

    [Fact]
    public void ApplyPinChange_ShouldPreserveContributions_WhenPinning()
    {
        var registry = RegistryWithMultiLeafExtension(pinned: false);

        var (packageId, updated, mutated) = PinHelper.ApplyPinChange(registry, name: "Resources", pinned: true);

        Assert.True(mutated);
        Assert.Equal(PackageId, packageId);
        Assert.True(updated.Pinned);
        Assert.Equal(3, updated.Contributions.Count);
        Assert.Contains(updated.Contributions, c => c.Verb == "deployment" && c.Path == "group create");
        Assert.Contains(updated.Contributions, c => c.Verb == "deployment" && c.Path == "group list");
        Assert.Contains(updated.Contributions, c => c.Verb == "group" && c.Path == "create");
        Assert.Equal(new[] { "deployment", "group" }, updated.Namespaces);
    }

    [Fact]
    public void ApplyPinChange_ShouldPreserveContributions_WhenUnpinning()
    {
        var registry = RegistryWithMultiLeafExtension(pinned: true);

        var (_, updated, mutated) = PinHelper.ApplyPinChange(registry, name: "Resources", pinned: false);

        Assert.True(mutated);
        Assert.False(updated.Pinned);
        Assert.Equal(3, updated.Contributions.Count);
        Assert.Equal(new[] { "deployment", "group" }, updated.Namespaces);
        Assert.False(registry.Extensions.ContainsKey(PackageId));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ApplyPinChange_DiscoveredPackageUsesExactId_AndPreservesSuffixMatch(bool pinned, bool hasPreference)
    {
        const string packageId = "Contoso.Widget";
        const string unrelatedId = "Tools.Contoso.Widget";
        var registry = new ExtensionRegistry();
        var unrelated = new ExtensionRegistryEntry { Version = "9.0.0", Pinned = true };
        registry.Extensions[unrelatedId] = unrelated;
        if (hasPreference)
        {
            registry.Extensions[packageId] = new ExtensionRegistryEntry { Version = "1.0.0", Pinned = true };
        }
        var selected = new ExtensionRegistryEntry { Version = "2.0.0" };

        var (actualPackageId, entry, mutated) = PinHelper.ApplyPinChange(
            registry, packageId.ToLowerInvariant(), pinned, selected);

        Assert.Equal(packageId, actualPackageId, ignoreCase: true);
        Assert.Equal("2.0.0", entry.Version);
        Assert.Equal(pinned, entry.Pinned);
        Assert.Equal(pinned || hasPreference, mutated);
        Assert.Same(unrelated, registry.Extensions[unrelatedId]);
        Assert.Equal("9.0.0", unrelated.Version);
        Assert.True(unrelated.Pinned);
        if (pinned)
        {
            Assert.Same(entry, registry.Extensions[packageId]);
        }
        else
        {
            Assert.False(registry.Extensions.ContainsKey(packageId));
        }
    }

    [Fact]
    public void ApplyPinChange_ShouldReturnNotMutated_WhenAlreadyInDesiredState()
    {
        var registry = RegistryWithMultiLeafExtension(pinned: true);

        var (_, _, mutated) = PinHelper.ApplyPinChange(registry, name: PackageId, pinned: true);

        Assert.False(mutated);
        // And the existing entry's contributions are still intact (unchanged reference).
        Assert.Equal(3, registry.Extensions[PackageId].Contributions.Count);
    }

    [Fact]
    public void ApplyPinChange_ShouldThrowExtensionNotFound_WhenNoMatch()
    {
        var registry = RegistryWithMultiLeafExtension(pinned: false);

        var ex = Assert.Throws<AzclipsErrorException>(
            () => PinHelper.ApplyPinChange(registry, name: "no-such-extension", pinned: true));

        Assert.Equal("ExtensionNotFound", ex.Code);
    }

    [Fact]
    public void ApplyPinChange_ShouldRejectVerbTokens_AndIncludeSuggestion()
    {
        // Verbs/namespaces are sub-units of a package; accepting them as pin selectors would
        // let `extension pin --name deployment` silently pin the whole Resources package.
        // Instead, the lookup misses and the error message suggests the package short name.
        var registry = RegistryWithMultiLeafExtension(pinned: false);

        var ex = Assert.Throws<AzclipsErrorException>(
            () => PinHelper.ApplyPinChange(registry, name: "deployment", pinned: true));

        Assert.Equal("ExtensionNotFound", ex.Code);
        Assert.Contains("--name Resources", ex.Message);
    }

    [Fact]
    public void ApplyPinChange_NewEntry_ShouldNotShareContributionsList_WithExistingEntry()
    {
        // Defense-in-depth: rewriting the entry copies the contributions list rather than
        // aliasing it, so a future caller mutating the new entry doesn't bleed into the old.
        var registry = RegistryWithMultiLeafExtension(pinned: false);
        var originalContributions = registry.Extensions[PackageId].Contributions;

        PinHelper.ApplyPinChange(registry, name: "Resources", pinned: true);

        Assert.NotSame(originalContributions, registry.Extensions[PackageId].Contributions);
    }

    [Fact]
    public void ApplyPinChange_RoundTripThroughStore_ShouldPersistPreferencesOnly()
    {
        // Registry writes are preferences-only in §5.2+, so contributions/namespaces are
        // intentionally dropped during Save(). This check verifies pin state survives while
        // installed-state metadata is not persisted.
        var tempPath = Path.Combine(Path.GetTempPath(), $"azclips-pin-test-{Guid.NewGuid():N}.json");
        try
        {
            var registry = RegistryWithMultiLeafExtension(pinned: false);
            PinHelper.ApplyPinChange(registry, name: "Resources", pinned: true);

            new FileExtensionRegistryStore(tempPath).Save(registry);
            var reloaded = new FileExtensionRegistryStore(tempPath).Load();

            var entry = reloaded.Extensions[PackageId];
            Assert.True(entry.Pinned);
            Assert.Empty(entry.Contributions);
            Assert.Empty(entry.Namespaces);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Theory]
    [InlineData(null, false, "2.0.0")]
    [InlineData("1.0.0", false, "2.0.0")]
    [InlineData("1.0.0", true, "1.0.0")]
    [InlineData("9.0.0", true, "2.0.0")]
    public void PinWithoutVersionCapturesSelectedVersion_NotStaleBookkeeping(string? recordedVersion, bool pinned, string expectedVersion)
    {
        using var fixture = new PinFixture(recordedVersion, pinned);

        var result = JsonSerializer.SerializeToElement(new PinExtensionProcessor { Name = "Resources" }.Process());

        Assert.Equal(expectedVersion, result.GetProperty("Version").GetString());
        Assert.True(result.GetProperty("Pinned").GetBoolean());
        Assert.Equal(expectedVersion, fixture.Store.Load().Extensions[PackageId].Version);
        fixture.AssertUnrelatedPreferenceUnchanged();
    }

    [Fact]
    public void PinVersionCanRepinBackAndForth_AndUnpinRemovesOnlyItsPreference()
    {
        using var fixture = new PinFixture();
        foreach (var version in new[] { "1.0.0", "2.0.0", "1.0.0" })
        {
            var result = JsonSerializer.SerializeToElement(
                new PinExtensionProcessor { Name = PackageId.ToLowerInvariant(), Version = version }.Process());

            Assert.Equal(version, result.GetProperty("Version").GetString());
            Assert.True(result.GetProperty("Pinned").GetBoolean());
            Assert.Equal(version, fixture.Store.Load().Extensions[PackageId].Version);
            var listed = JsonSerializer.SerializeToElement(new ListExtensionsProcessor().Process());
            Assert.Equal(version, Assert.Single(listed.EnumerateArray()).GetProperty("SelectedVersion").GetString());
        }

        var unpinned = JsonSerializer.SerializeToElement(new UnpinExtensionProcessor { Name = "Resources" }.Process());
        Assert.False(unpinned.GetProperty("Pinned").GetBoolean());
        Assert.Equal("2.0.0", unpinned.GetProperty("Version").GetString());
        Assert.False(fixture.Store.Load().Extensions.ContainsKey(PackageId));
        fixture.AssertUnrelatedPreferenceUnchanged();
    }

    [Fact]
    public void PinUsesNuGetReleaseEquality()
    {
        using var fixture = new PinFixture();

        new PinExtensionProcessor { Name = "Resources", Version = "1.0.0.0+build" }.Process();

        Assert.Equal("1.0.0", fixture.Store.Load().Extensions[PackageId].Version);
    }

    [Theory]
    [InlineData("9.0.0", "ExtensionNotFound")]
    [InlineData("not-a-version", "UsageError")]
    [InlineData("", "UsageError")]
    public void PinUnavailableOrInvalidVersionPreservesPreferences(string version, string code)
    {
        using var fixture = new PinFixture("1.0.0", pinned: true);
        var before = File.ReadAllText(fixture.Store.Path);

        var error = Assert.ThrowsAny<AzclipsErrorException>(() =>
            new PinExtensionProcessor { Name = "Resources", Version = version }.Process());

        Assert.Equal(code, error.Code);
        if (code == "ExtensionNotFound")
        {
            Assert.Contains("Available versions:", error.Message);
            Assert.Contains("1.0.0", error.Message);
            Assert.Contains("2.0.0", error.Message);
        }
        Assert.Equal(before, File.ReadAllText(fixture.Store.Path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1.0.0")]
    public void UnpinRemovesLegacyEntry_AndDoesNotSaveWhenAbsent(string? version)
    {
        using var fixture = new PinFixture(version, pinned: false);
        new UnpinExtensionProcessor { Name = "Resources" }.Process();
        Assert.False(fixture.Store.Load().Extensions.ContainsKey(PackageId));
        var before = File.ReadAllText(fixture.Store.Path);
        new UnpinExtensionProcessor { Name = "Resources" }.Process();
        Assert.Equal(before, File.ReadAllText(fixture.Store.Path));
        fixture.AssertUnrelatedPreferenceUnchanged();
    }

    private sealed class PinFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), $"pin-{Guid.NewGuid():N}");
        public FileExtensionRegistryStore Store { get; }
        private readonly string _unrelatedPreference;

        public PinFixture(string? version = null, bool pinned = false)
        {
            Store = new FileExtensionRegistryStore(Path.Combine(_root, "registry.json"));
            var registry = new ExtensionRegistry();
            registry.Extensions["Other.Package"] = new ExtensionRegistryEntry
            {
                Version = "3.0.0",
                Pinned = true,
                Source = "other-feed",
                InstalledAt = DateTimeOffset.UtcNow.AddDays(-1),
            };
            if (version is not null)
            {
                registry.Extensions[PackageId] = new ExtensionRegistryEntry { Version = version, Pinned = pinned };
            }
            Store.Save(registry);
            _unrelatedPreference = JsonSerializer.Serialize(Store.Load().Extensions["Other.Package"]);
            var engine = new Mock<IEngine>();
            engine.Setup(e => e.OpenDiscoverySession(It.IsAny<IList<string>>(), It.IsAny<string?>(),
                    It.IsAny<OutputStreams>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Returns((IList<string> names, string? command, OutputStreams output, bool transient, CancellationToken cancellation) =>
                {
                    var session = new Mock<ISession>();
                    session.Setup(s => s.RunAsync()).Returns(() => output.WriteOutput(
                        new List<DiscoveredExtensionInfo>
                        {
                                new(PackageId, "1.0.0", ["deployment", "group"], new Dictionary<string, CommandMetadata>(), null),
                                new(PackageId, "2.0.0", ["deployment", "group"], new Dictionary<string, CommandMetadata>(), null),
                        }, CancellationToken.None));
                    return session.Object;
                });
            AzclipsServiceProvider.Dispose();
            AzclipsServiceProvider.OverrideRegistration(services =>
            {
                services.AddSingleton<IExtensionRegistryStore>(Store);
                services.AddSingleton(engine.Object);
                services.AddSingleton(new Mock<ILoggingService>().Object);
            });
            AzclipsServiceProvider.Initialize(new ClientMetadata(ClientType.CLI, "00000000-0000-0000-0000-000000000000"));
        }

        public void AssertUnrelatedPreferenceUnchanged() =>
            Assert.Equal(_unrelatedPreference, JsonSerializer.Serialize(Store.Load().Extensions["Other.Package"]));

        public void Dispose()
        {
            AzclipsServiceProvider.Dispose();
            Directory.Delete(_root, recursive: true);
        }
    }
}


// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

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
using System.Text.Json;
using Tests.Common.Stubs;
using Xunit;

namespace Cli.Tests;

[Collection("Azclips Service Provider Tests")]
public class ExtensionRemoveTests
{
    private const string PackageId = "Contoso.Widget";

    [Theory]
    [InlineData(null, false)]
    [InlineData("1.0.0", true)]
    [InlineData("", false)]
    [InlineData("not-a-version", false)]
    [InlineData("..\\1.0.0", false)]
    public void RemoveRequiresExactlyOneValidScope(string? version, bool all)
    {
        var error = Assert.ThrowsAny<AzclipsErrorException>(() =>
            new RemoveExtensionProcessor { Name = PackageId, Version = version, All = all }.Process());

        Assert.Equal("UsageError", error.Code);
        Assert.Equal(2, error.ExitCode);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void RemoveVersionPreservesOtherPayloadsAndPreferences(bool pinned, bool force)
    {
        using var fixture = new RemoveFixture("2.0.0", pinned);
        var before = File.ReadAllText(fixture.Store.Path);

        var result = JsonSerializer.SerializeToElement(new RemoveExtensionProcessor
        {
            Name = PackageId.ToLowerInvariant(), Version = "1.0.0.0+build", Force = force,
        }.Process());

        Assert.True(result.GetProperty("Removed").GetBoolean());
        Assert.Equal("1.0.0", result.GetProperty("Version").GetString());
        Assert.False(Directory.Exists(fixture.VersionDirectory("1.0.0")));
        Assert.Equal("payload-2.0.0", File.ReadAllText(fixture.Payload("2.0.0")));
        Assert.Equal(before, File.ReadAllText(fixture.Store.Path));
        fixture.AssertOutsidePayloadUnchanged();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RemovePinnedTargetRequiresForce_AndLeavesEverythingUnchanged(bool all)
    {
        using var fixture = new RemoveFixture("1.0.0.0+pin", pinned: true);
        var before = File.ReadAllText(fixture.Store.Path);

        var error = Assert.ThrowsAny<AzclipsErrorException>(() => new RemoveExtensionProcessor
        {
            Name = PackageId, Version = all ? null : "1.0.0", All = all,
        }.Process());

        Assert.Equal("PinViolation", error.Code);
        Assert.True(File.Exists(fixture.Payload("1.0.0")));
        Assert.True(File.Exists(fixture.Payload("2.0.0")));
        Assert.Equal(before, File.ReadAllText(fixture.Store.Path));
        fixture.AssertOutsidePayloadUnchanged();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void RemoveTargetClearsOnlyItsPreferenceAfterDeletion(bool all, bool pinned)
    {
        using var fixture = new RemoveFixture("1.0.0", pinned);
        var unrelated = JsonSerializer.Serialize(fixture.Store.Load().Extensions["Tools.Contoso.Widget"]);

        var result = JsonSerializer.SerializeToElement(new RemoveExtensionProcessor
        {
            Name = "Widget", Version = all ? null : "1.0.0", All = all, Force = pinned,
        }.Process());

        Assert.True(result.GetProperty("Removed").GetBoolean());
        Assert.Equal(all ? 2 : 1, result.GetProperty("Versions").GetArrayLength());
        Assert.False(Directory.Exists(fixture.VersionDirectory("1.0.0")));
        Assert.Equal(!all, Directory.Exists(fixture.VersionDirectory("2.0.0")));
        Assert.False(fixture.Store.Load().Extensions.ContainsKey(PackageId));
        Assert.Equal(unrelated, JsonSerializer.Serialize(fixture.Store.Load().Extensions["Tools.Contoso.Widget"]));
        fixture.AssertOutsidePayloadUnchanged();
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, "3.0.0")]
    [InlineData(true, "3.0.0")]
    public void RemoveLastInstalledVersionsPreservesAbsentOrUnaffectedBundledPin(bool all, string? preferenceVersion)
    {
        using var fixture = new RemoveFixture(preferenceVersion, pinned: true);
        Directory.Delete(fixture.VersionDirectory("2.0.0"), recursive: true);
        var before = File.ReadAllText(fixture.Store.Path);

        new RemoveExtensionProcessor { Name = PackageId, Version = all ? null : "1.0.0", All = all }.Process();

        Assert.False(Directory.Exists(fixture.VersionDirectory("1.0.0")));
        Assert.Equal(before, File.ReadAllText(fixture.Store.Path));
        fixture.AssertOutsidePayloadUnchanged();
    }

    [Theory]
    [InlineData("3.0.0")]
    [InlineData("9.0.0")]
    public void RemoveUnavailableInstalledVersionPreservesPayloadsAndPreferences(string version)
    {
        using var fixture = new RemoveFixture("1.0.0", pinned: true);
        var before = File.ReadAllText(fixture.Store.Path);

        var error = Assert.ThrowsAny<AzclipsErrorException>(() => new RemoveExtensionProcessor
        {
            Name = PackageId, Version = version, Force = true,
        }.Process());

        Assert.Equal("ExtensionNotFound", error.Code);
        Assert.Contains("Available Installed versions:", error.Message);
        Assert.True(File.Exists(fixture.Payload("1.0.0")));
        Assert.True(File.Exists(fixture.Payload("2.0.0")));
        Assert.Equal(before, File.ReadAllText(fixture.Store.Path));
        fixture.AssertOutsidePayloadUnchanged();
    }

    [Fact]
    public void RemoveVersionUsesActualDirectoryName_ForEquivalentNuGetVersions()
    {
        using var fixture = new RemoveFixture("1.0.0", pinned: false);
        Directory.Move(fixture.VersionDirectory("1.0.0"), fixture.VersionDirectory("1.0.0.0+build"));

        new RemoveExtensionProcessor { Name = PackageId, Version = "1.0.0" }.Process();

        Assert.False(Directory.Exists(fixture.VersionDirectory("1.0.0.0+build")));
        Assert.True(File.Exists(fixture.Payload("2.0.0")));
        Assert.False(fixture.Store.Load().Extensions.ContainsKey(PackageId));
    }

    [Fact]
    public void RemoveBundledOnlyPackageNeverDeletesBundledPayload()
    {
        using var fixture = new RemoveFixture("3.0.0", pinned: true);
        Directory.Delete(Path.Combine(fixture.InstalledRoot, PackageId), recursive: true);
        var before = File.ReadAllText(fixture.Store.Path);

        var error = Assert.ThrowsAny<AzclipsErrorException>(() =>
            new RemoveExtensionProcessor { Name = PackageId, All = true, Force = true }.Process());

        Assert.Equal("ExtensionNotFound", error.Code);
        Assert.Equal(before, File.ReadAllText(fixture.Store.Path));
        fixture.AssertOutsidePayloadUnchanged();
    }

    [Fact]
    public void RemoveLockedPayloadReportsFailureAndPreservesPreferenceOnWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        using var fixture = new RemoveFixture("1.0.0", pinned: true);
        var before = File.ReadAllText(fixture.Store.Path);
        using var locked = File.Open(fixture.Payload("1.0.0"), FileMode.Open, FileAccess.Read, FileShare.Read);

        var error = Assert.ThrowsAny<AzclipsErrorException>(() => new RemoveExtensionProcessor
        {
            Name = PackageId, Version = "1.0.0", Force = true,
        }.Process());

        Assert.Equal("ExtensionRemoveFailed", error.Code);
        Assert.True(File.Exists(fixture.Payload("1.0.0")));
        Assert.True(File.Exists(fixture.Payload("2.0.0")));
        Assert.Equal(before, File.ReadAllText(fixture.Store.Path));
    }

    private sealed class RemoveFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), $"azclips-remove-{Guid.NewGuid():N}");
        public string InstalledRoot => Path.Combine(_root, "installed");
        public FileExtensionRegistryStore Store { get; }
        public string VersionDirectory(string version) => Path.Combine(InstalledRoot, PackageId, version);
        public string Payload(string version) => Path.Combine(VersionDirectory(version), "payload.dll");

        public RemoveFixture(string? preferenceVersion, bool pinned)
        {
            foreach (var version in new[] { "1.0.0", "2.0.0" })
            {
                Directory.CreateDirectory(VersionDirectory(version));
                File.WriteAllText(Payload(version), $"payload-{version}");
            }
            Directory.CreateDirectory(Path.Combine(_root, "bundled", PackageId, "3.0.0"));
            File.WriteAllText(Path.Combine(_root, "bundled", PackageId, "3.0.0", "payload.dll"), "bundled");
            Store = new FileExtensionRegistryStore(Path.Combine(InstalledRoot, "registry.json"));
            var registry = new ExtensionRegistry();
            registry.Extensions["Tools.Contoso.Widget"] = new ExtensionRegistryEntry { Version = "9.0.0", Pinned = true };
            if (preferenceVersion is not null)
            {
                registry.Extensions[PackageId] = new ExtensionRegistryEntry { Version = preferenceVersion, Pinned = pinned };
            }
            Store.Save(registry);
            var configuration = new Mock<IConfigurationService>();
            configuration.Setup(c => c.GetConfiguration<AssemblyLoadingOptions>())
                .Returns(new AssemblyLoadingOptions { InstalledExtensionsRoot = InstalledRoot });
            AzclipsServiceProvider.Dispose();
            AzclipsServiceProvider.OverrideRegistration(services =>
            {
                services.AddSingleton<IExtensionRegistryStore>(Store);
                services.AddSingleton(configuration.Object);
                services.AddSingleton(new Mock<ILoggingService>().Object);
                services.AddSingleton<ITelemetryService, StubTelemetryService>();
            });
            AzclipsServiceProvider.Initialize(new ClientMetadata(ClientType.CLI, "00000000-0000-0000-0000-000000000000"));
        }

        public void AssertOutsidePayloadUnchanged() =>
            Assert.Equal("bundled", File.ReadAllText(Path.Combine(_root, "bundled", PackageId, "3.0.0", "payload.dll")));

        public void Dispose()
        {
            AzclipsServiceProvider.Dispose();
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
    }

    [Fact]
    public void BuildInstalledRegistryFromFilesystem_ShouldDiscoverPackageIdsAndOverlayPreferences()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"azclips-remove-test-{Guid.NewGuid():N}");
        var packageId = "Microsoft.Azure.Azclips.Extensions.Compute";
        var packageDir = Path.Combine(tempRoot, packageId);

        try
        {
            Directory.CreateDirectory(Path.Combine(packageDir, "0.1.0"));
            Directory.CreateDirectory(Path.Combine(packageDir, "0.2.0"));

            var fileRegistry = new ExtensionRegistry();
            fileRegistry.Extensions[packageId] = new ExtensionRegistryEntry
            {
                Version = "0.2.0",
                Pinned = true,
                Source = "https://example/feed",
                InstalledAt = new DateTimeOffset(2026, 6, 24, 0, 0, 0, TimeSpan.Zero),
            };

            var discovered = RemoveExtensionProcessor.BuildInstalledRegistryFromFilesystem(tempRoot, fileRegistry);

            Assert.True(discovered.Extensions.ContainsKey(packageId));
            var entry = discovered.Extensions[packageId];
            Assert.Equal("0.2.0", entry.Version);
            Assert.True(entry.Pinned);
            Assert.Equal("https://example/feed", entry.Source);
            Assert.Equal(new DateTimeOffset(2026, 6, 24, 0, 0, 0, TimeSpan.Zero), entry.InstalledAt);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void BuildInstalledRegistryFromFilesystem_ShouldSkipPackageDirectoryWithoutValidVersionFolder()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"azclips-remove-test-{Guid.NewGuid():N}");
        var packageId = "Microsoft.Azure.Azclips.Extensions.Invalid";
        var packageDir = Path.Combine(tempRoot, packageId);

        try
        {
            Directory.CreateDirectory(Path.Combine(packageDir, "not-a-version"));

            var discovered = RemoveExtensionProcessor.BuildInstalledRegistryFromFilesystem(tempRoot, new ExtensionRegistry());

            Assert.False(discovered.Extensions.ContainsKey(packageId));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void EnsurePackageDirectoryDeleted_ShouldDeleteExistingDirectory()
    {
        var packageId = "Microsoft.Azure.Azclips.Extensions.Compute";
        var tempRoot = Path.Combine(Path.GetTempPath(), $"azclips-remove-test-{Guid.NewGuid():N}");
        var packageDir = Path.Combine(tempRoot, packageId);

        try
        {
            Directory.CreateDirectory(packageDir);
            File.WriteAllText(Path.Combine(packageDir, "payload.dll"), "x");

            RemoveExtensionProcessor.EnsurePackageDirectoryDeleted(packageDir, packageId);

            Assert.False(Directory.Exists(packageDir));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void EnsurePackageDirectoryDeleted_ShouldThrow_WhenDeleteCallbackThrows()
    {
        var packageId = "Microsoft.Azure.Azclips.Extensions.Compute";
        var tempRoot = Path.Combine(Path.GetTempPath(), $"azclips-remove-test-{Guid.NewGuid():N}");
        var packageDir = Path.Combine(tempRoot, packageId);

        try
        {
            Directory.CreateDirectory(packageDir);

            var ex = Assert.Throws<AzclipsErrorException>(() =>
                RemoveExtensionProcessor.EnsurePackageDirectoryDeleted(
                    packageDir,
                    packageId,
                    _ => throw new IOException("locked")));

            Assert.Equal("ExtensionRemoveFailed", ex.Code);
            Assert.Equal(1, ex.ExitCode);
            Assert.True(Directory.Exists(packageDir));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void EnsurePackageDirectoryDeleted_ShouldSucceed_WhenDirectoryVanishesDuringDelete()
    {
        var packageId = "Microsoft.Azure.Azclips.Extensions.Compute";
        var tempRoot = Path.Combine(Path.GetTempPath(), $"azclips-remove-test-{Guid.NewGuid():N}");
        var packageDir = Path.Combine(tempRoot, packageId);

        try
        {
            Directory.CreateDirectory(packageDir);

            RemoveExtensionProcessor.EnsurePackageDirectoryDeleted(
                packageDir,
                packageId,
                path =>
                {
                    Directory.Delete(path);
                    throw new DirectoryNotFoundException("gone");
                });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void EnsurePackageDirectoryDeleted_ShouldThrow_WhenDirectoryStillExistsAfterDeleteAttempt()
    {
        var packageId = "Microsoft.Azure.Azclips.Extensions.Compute";
        var tempRoot = Path.Combine(Path.GetTempPath(), $"azclips-remove-test-{Guid.NewGuid():N}");
        var packageDir = Path.Combine(tempRoot, packageId);

        try
        {
            Directory.CreateDirectory(packageDir);

            var ex = Assert.Throws<AzclipsErrorException>(() =>
                RemoveExtensionProcessor.EnsurePackageDirectoryDeleted(
                    packageDir,
                    packageId,
                    _ => { }));

            Assert.Equal("ExtensionRemoveFailed", ex.Code);
            Assert.Contains("still exists", ex.Message);
            Assert.True(Directory.Exists(packageDir));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }

        }
    }

    [Fact]
    public void EnsurePackageDirectoryDeleted_ShouldVerifyAbsence_WhenAChildVanishesDuringDelete()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"azclips-remove-test-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempRoot);

            var error = Assert.Throws<AzclipsErrorException>(() =>
                RemoveExtensionProcessor.EnsurePackageDirectoryDeleted(
                    tempRoot, PackageId, _ => throw new DirectoryNotFoundException("child vanished")));

            Assert.Equal("ExtensionRemoveFailed", error.Code);
            Assert.True(Directory.Exists(tempRoot));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}


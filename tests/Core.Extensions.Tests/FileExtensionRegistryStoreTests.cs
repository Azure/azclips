// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;
using Core.Abstractions;
using Core.Extensions;

namespace Core.Extensions.Tests
{
    public class FileExtensionRegistryStoreTests : IDisposable
    {
        private readonly string _tempDir;
        private readonly string _registryPath;

        public FileExtensionRegistryStoreTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "azclips-registry-tests-" + Guid.NewGuid().ToString("N"));
            _registryPath = Path.Combine(_tempDir, "registry.json");
        }

        public void Dispose()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        [Fact]
        public void Load_ShouldReturnEmptyRegistry_WhenFileDoesNotExist()
        {
            var store = new FileExtensionRegistryStore(_registryPath);

            var registry = store.Load();

            Assert.Empty(registry.Extensions);
        }

        [Fact]
        public void Save_ShouldCreateParentDirectory_WhenMissing()
        {
            var store = new FileExtensionRegistryStore(_registryPath);

            store.Save(new ExtensionRegistry());

            Assert.True(File.Exists(_registryPath));
        }

        [Fact]
        public void SaveThenLoad_ShouldRoundtripPreferencesOnly()
        {
            var store = new FileExtensionRegistryStore(_registryPath);
            var installedAt = new DateTimeOffset(2026, 4, 12, 10, 23, 0, TimeSpan.Zero);
            var original = new ExtensionRegistry
            {
                Extensions =
                {
                    ["Microsoft.Azure.Azclips.Extensions.Compute"] = new ExtensionRegistryEntry
                    {
                        Version = "1.1.0",
                        Pinned = true,
                        InstalledAt = installedAt,
                        Verb = "vm",
                        Namespaces = { "vm", "disk" },
                        Contributions = { new Contribution { Verb = "vm", Path = "create" } },
                    },
                },
            };

            store.Save(original);

            using (var document = JsonDocument.Parse(File.ReadAllText(_registryPath)))
            {
                var root = document.RootElement;
                Assert.Equal(
                    new[] { "extensions" },
                    root.EnumerateObject().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal));

                var entry = root.GetProperty("extensions").GetProperty("Microsoft.Azure.Azclips.Extensions.Compute");
                Assert.Equal(
                    new[] { "installedAt", "pinned", "version" },
                    entry.EnumerateObject().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal));
            }

            var loaded = store.Load();
            var loadedEntry = loaded.Extensions["Microsoft.Azure.Azclips.Extensions.Compute"];
            Assert.Equal("1.1.0", loadedEntry.Version);
            Assert.True(loadedEntry.Pinned);
            Assert.Equal(installedAt, loadedEntry.InstalledAt);
            Assert.Null(loadedEntry.Verb);
            Assert.Empty(loadedEntry.Contributions);
            Assert.Empty(loadedEntry.Namespaces);

            // Runtime discovery metadata remains intact on the in-memory source registry.
            Assert.Equal("vm", original.Extensions["Microsoft.Azure.Azclips.Extensions.Compute"].Verb);
            Assert.Single(original.Extensions["Microsoft.Azure.Azclips.Extensions.Compute"].Contributions);
            Assert.Equal(new[] { "vm", "disk" }, original.Extensions["Microsoft.Azure.Azclips.Extensions.Compute"].Namespaces);
        }

        [Fact]
        public void LoadAndSave_ShouldIgnoreFormerSchemaRoutingAndSourceFields()
        {
            Directory.CreateDirectory(_tempDir);
            File.WriteAllText(_registryPath,
                """
                {
                  "schemaVersion": 999,
                  "extensions": {
                    "Microsoft.Azure.Azclips.Extensions.Compute": {
                      "verb": "vm",
                      "namespaces": ["vm", "disk"],
                      "contributions": [{ "verb": "vm", "path": "create" }],
                      "version": "1.0.0",
                      "pinned": true,
                      "source": "https://api.nuget.org/v3/index.json",
                      "installedAt": "2026-04-12T10:23:00+00:00"
                    }
                  }
                }
                """);

            var store = new FileExtensionRegistryStore(_registryPath);
            var loaded = store.Load();

            var entry = loaded.Extensions["Microsoft.Azure.Azclips.Extensions.Compute"];
            Assert.Equal("1.0.0", entry.Version);
            Assert.True(entry.Pinned);
            Assert.Equal(DateTimeOffset.Parse("2026-04-12T10:23:00+00:00"), entry.InstalledAt);
            Assert.Null(entry.Verb);
            Assert.Empty(entry.Contributions);
            Assert.Empty(entry.Namespaces);

            store.Save(loaded);
            using var document = JsonDocument.Parse(File.ReadAllText(_registryPath));
            Assert.False(document.RootElement.GetProperty("extensions")
                .GetProperty("Microsoft.Azure.Azclips.Extensions.Compute").TryGetProperty("source", out _));
        }

        [Fact]
        public void Load_ShouldLookupPackageIds_CaseInsensitively()
        {
            var store = new FileExtensionRegistryStore(_registryPath);
            store.Save(new ExtensionRegistry
            {
                Extensions =
                {
                    ["Microsoft.Azure.Azclips.Extensions.Compute"] = new ExtensionRegistryEntry
                    {
                        Version = "1.0.0",
                        InstalledAt = DateTimeOffset.UtcNow,
                    },
                },
            });

            var loaded = store.Load();

            Assert.True(loaded.Extensions.ContainsKey("Microsoft.Azure.Azclips.Extensions.compute"));
            Assert.True(loaded.Extensions.ContainsKey("Microsoft.Azure.Azclips.Extensions.COMPUTE"));
        }

        [Fact]
        public void Save_ShouldNotLeaveTempFileBehind_OnSuccess()
        {
            var store = new FileExtensionRegistryStore(_registryPath);

            store.Save(new ExtensionRegistry());

            Assert.False(File.Exists(_registryPath + ".tmp"));
        }

        [Fact]
        public void Save_ShouldOverwriteExistingFile()
        {
            var store = new FileExtensionRegistryStore(_registryPath);
            store.Save(new ExtensionRegistry
            {
                Extensions =
                {
                    ["A"] = new ExtensionRegistryEntry { Version = "1.0.0", InstalledAt = DateTimeOffset.UtcNow },
                },
            });

            store.Save(new ExtensionRegistry
            {
                Extensions =
                {
                    ["B"] = new ExtensionRegistryEntry { Version = "2.0.0", InstalledAt = DateTimeOffset.UtcNow },
                },
            });

            var loaded = store.Load();
            Assert.Single(loaded.Extensions);
            Assert.True(loaded.Extensions.ContainsKey("B"));
        }

        [Fact]
        public void Load_ShouldThrow_OnMalformedJson()
        {
            var store = new FileExtensionRegistryStore(_registryPath);
            Directory.CreateDirectory(_tempDir);
            File.WriteAllText(_registryPath, "{ not json");

            Assert.ThrowsAny<JsonException>(() => store.Load());
        }

        [Fact]
        public void Save_ShouldThrowConcurrency_WhenFileChangedBetweenLoadAndSave()
        {
            Directory.CreateDirectory(_tempDir);
            File.WriteAllText(_registryPath, """{"extensions":{}}""");

            var store = new FileExtensionRegistryStore(_registryPath);
            var registry = store.Load();

            var newWriteTime = File.GetLastWriteTimeUtc(_registryPath).AddSeconds(5);
            File.WriteAllText(_registryPath, """{"extensions":{}}""");
            File.SetLastWriteTimeUtc(_registryPath, newWriteTime);

            var ex = Assert.Throws<AzclipsErrorException>(() => store.Save(registry));
            Assert.Equal("RegistryConcurrency", ex.Code);
        }

        [Fact]
        public void Save_ShouldSucceed_WhenFileDidNotExistAtLoadTime()
        {
            var store = new FileExtensionRegistryStore(_registryPath);
            var registry = store.Load();
            registry.Extensions["Some.Package"] = new ExtensionRegistryEntry
            {
                Version = "1.0.0",
            };

            store.Save(registry);

            var reloaded = new FileExtensionRegistryStore(_registryPath).Load();
            Assert.True(reloaded.Extensions.ContainsKey("Some.Package"));
        }

        [Fact]
        public void Save_ShouldSucceed_OnRepeatedSaves_FromSameInstance()
        {
            var store = new FileExtensionRegistryStore(_registryPath);
            var registry = store.Load();

            registry.Extensions["Pkg.One"] = new ExtensionRegistryEntry { Version = "1.0.0" };
            store.Save(registry);

            registry.Extensions["Pkg.Two"] = new ExtensionRegistryEntry { Version = "2.0.0" };
            store.Save(registry);
        }
    }
}

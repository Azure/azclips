// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json;
using Core.Abstractions;

namespace Core.Extensions
{
    /// <summary>
    /// File-backed registry store. Default path is <c>~/.azclips/extensions/registry.json</c>.
    /// Writes are atomic: serialize to a sibling <c>.tmp</c> file then rename over the target.
    /// </summary>
    public sealed class FileExtensionRegistryStore : IExtensionRegistryStore
    {
        private static readonly JsonSerializerOptions s_jsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
        };

        private readonly string _path;

        // Optimistic-concurrency state: timestamp captured at the most recent Load(),
        // checked at Save() to detect another writer interleaving between the two calls. A null
        // value means "we never observed the file" — in that case Save() proceeds unconditionally
        // (first-write semantics). The state is per-instance; concurrency across process
        // boundaries is the actual race we're guarding against, not in-process threading.
        private DateTime? _lastObservedWriteUtc;

        /// <summary>
        /// Creates a store at <paramref name="path"/>. Callers resolve the path — the default DI
        /// registration in <c>CliExtensionServiceRegistration</c> derives it from
        /// <c>AssemblyLoadingOptions.InstalledExtensionsRoot</c> so the config knob controls it.
        /// </summary>
        public FileExtensionRegistryStore(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            _path = path;
        }

        /// <summary>
        /// Absolute path to the registry file this store reads and writes.
        /// </summary>
        public string Path => _path;

        /// <inheritdoc />
        public ExtensionRegistry Load()
        {
            if (!File.Exists(_path))
            {
                // Sentinel: file didn't exist. Save() can still succeed without a concurrency
                // check because there's nothing to conflict with.
                _lastObservedWriteUtc = null;
                return new ExtensionRegistry();
            }

            _lastObservedWriteUtc = File.GetLastWriteTimeUtc(_path);

            using var stream = File.OpenRead(_path);
            var registry = JsonSerializer.Deserialize<ExtensionRegistry>(stream, s_jsonOptions)
                ?? throw new InvalidDataException($"Registry file '{_path}' deserialized to null.");

            // Rebuild the dictionary with a case-insensitive comparer; the deserializer ignores
            // the constructor-supplied comparer on the property's default value.
            registry.Extensions = new Dictionary<string, ExtensionRegistryEntry>(
                registry.Extensions,
                StringComparer.OrdinalIgnoreCase);

            return registry;
        }

        /// <inheritdoc />
        public void Save(ExtensionRegistry registry)
        {
            ArgumentNullException.ThrowIfNull(registry);

            var directory = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // Optimistic-concurrency check: if we previously observed a write time and
            // the file's current write time disagrees, another process touched it between our
            // Load and Save. Surface as a known error so the caller can retry or inform the
            // user — silently overwriting would be the worst outcome.
            if (_lastObservedWriteUtc is { } expected && File.Exists(_path))
            {
                var current = File.GetLastWriteTimeUtc(_path);
                if (current != expected)
                {
                    throw AzclipsErrorException.RegistryConcurrency(
                        $"Registry file '{_path}' was modified by another process between this command's read " +
                        $"and write. Retry the command. (expected write time {expected:o}, current {current:o})",
                        new Dictionary<string, object?>
                        {
                            ["path"] = _path,
                            ["expectedWriteUtc"] = expected,
                            ["currentWriteUtc"] = current,
                        });
                }
            }

            var tempPath = _path + ".tmp";

            using (var stream = File.Create(tempPath))
            {
                JsonSerializer.Serialize(stream, registry, s_jsonOptions);
            }

            // Atomic rename on the same volume; overwrites any existing file.
            File.Move(tempPath, _path, overwrite: true);

            // Refresh our observation so a subsequent Save in the same instance doesn't
            // mistakenly flag itself as a concurrent edit.
            _lastObservedWriteUtc = File.GetLastWriteTimeUtc(_path);
        }
    }
}

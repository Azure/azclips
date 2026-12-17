// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.Json.Serialization;

namespace Core.Extensions
{
    /// <summary>
    /// Registry of extension preferences persisted at <c>~/.azclips/extensions/registry.json</c>.
    /// Built-in extensions live in the host's static seed.
    /// </summary>
    public sealed class ExtensionRegistry
    {
        /// <summary>
        /// Map from NuGet package id (e.g. <c>Microsoft.Azure.Azclips.Extensions.Compute</c>) to entry.
        /// </summary>
        [JsonPropertyName("extensions")]
        public Dictionary<string, ExtensionRegistryEntry> Extensions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A single leaf an extension contributes: the <see cref="Verb"/> top-level namespace plus the
    /// remaining command <see cref="Path"/> within it. Empty <c>Path</c> means "the namespace root".
    /// </summary>
    /// <remarks>
    /// The full CLI key for the leaf is <c>{Verb} {Path}</c> (e.g. <c>vm create</c>, where
    /// <c>Verb="vm"</c> and <c>Path="create"</c>).
    /// </remarks>
    public sealed class Contribution
    {
        /// <summary>Top-level namespace verb (e.g. <c>"vm"</c>).</summary>
        [JsonPropertyName("verb")]
        public required string Verb { get; set; }

        /// <summary>Path within the namespace (e.g. <c>"create"</c>, <c>"disk attach"</c>, or <c>""</c> for the namespace root).</summary>
        [JsonPropertyName("path")]
        public required string Path { get; set; }
    }

    /// <summary>
    /// A single extension's persisted preferences and runtime discovery metadata.
    /// </summary>
    public sealed class ExtensionRegistryEntry
    {
        /// <summary>
        /// First top-level namespace contributed by the discovered extension.
        /// Runtime-only; legacy values in registry files are ignored.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.Always)]
        public string? Verb { get; set; }

        /// <summary>
        /// Installed version. Strict single-version; <c>update</c> overwrites in place.
        /// </summary>
        [JsonPropertyName("version")]
        public required string Version { get; set; }

        /// <summary>
        /// If <c>true</c>, <c>extension update</c> refuses to advance <see cref="Version"/> without <c>--force</c>.
        /// </summary>
        [JsonPropertyName("pinned")]
        public bool Pinned { get; set; }

        /// <summary>
        /// NuGet feed the extension was installed from. <c>null</c> for local-path installs (future).
        /// </summary>
        [JsonPropertyName("source")]
        public string? Source { get; set; }

        /// <summary>
        /// UTC timestamp of the install (or last successful <c>update</c>).
        /// </summary>
        [JsonPropertyName("installedAt")]
        public DateTimeOffset InstalledAt { get; set; }

        /// <summary>
        /// The set of <c>(verb, path)</c> leaves this discovered extension contributes.
        /// Runtime-only; legacy values in registry files are ignored.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.Always)]
        public List<Contribution> Contributions { get; set; } = new();

        /// <summary>
        /// Distinct top-level namespaces this discovered extension contributes to.
        /// Runtime-only; legacy values in registry files are ignored.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.Always)]
        public List<string> Namespaces { get; set; } = new();

        /// <summary>
        /// Absolute filesystem path to the extension's primary DLL as reported by the loader
        /// that discovered it. Populated at runtime by
        /// <c>DiscoveryBackedExtensionRegistry.BuildDiscoveredWithPreferences</c> so
        /// <c>az extension list</c> and <c>az extension show</c> can surface it.
        /// <b>Runtime-only</b> — never persisted to <c>registry.json</c> because paths shift
        /// between installs and the file is portable.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.Always)]
        public string? Location { get; set; }
    }
}

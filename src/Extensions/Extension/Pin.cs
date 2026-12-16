// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.DependencyInjection;
using Core.Extensions;
using NuGet.Versioning;

namespace Microsoft.Azure.Azclips.Extensions.Extension.Processors;

public class PinExtensionProcessor : IProcessor
{
    private OutputStreamDelegate _writeOutput = null!;

    [ArgumentInfo(
    Required = true,
    Description = @"Package id (full or short suffix) of the extension to pin. Verb and namespace tokens are not accepted.",
    SerializedName = @"Name")]
    public string Name { get; set; } = string.Empty;

    [ArgumentInfo(
    Required = false,
    Description = @"Already available version to pin. Defaults to the discovery-selected version; never installs a version.",
    SerializedName = @"Version")]
    public string? Version { get; set; }

    public IProcessor Init(ProcessorContext context)
    {
        _writeOutput = context.OutputHandler.WriteOutput;
        return this;
    }

    public async Task ProcessAsync()
    {
        var result = Process();
        await _writeOutput(result);
    }

    public object Process() => PinHelper.SetPinned(Name, pinned: true, version: Version);

    public string Process(bool Serialize)
    {
        var result = Process();
        if (Serialize)
        {
            return System.Text.Json.JsonSerializer.Serialize(result, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        }
        else
        {
            return result.ToString() ?? "";
        }
    }
}

public class UnpinExtensionProcessor : IProcessor
{
    private OutputStreamDelegate _writeOutput = null!;

    [ArgumentInfo(
    Required = true,
    Description = @"Package id (full or short suffix) of the extension to unpin. Verb and namespace tokens are not accepted.",
    SerializedName = @"Name")]
    public string Name { get; set; } = string.Empty;

    public IProcessor Init(ProcessorContext context)
    {
        _writeOutput = context.OutputHandler.WriteOutput;
        return this;
    }

    public async Task ProcessAsync()
    {
        var result = Process();
        await _writeOutput(result);
    }

    public object Process() => PinHelper.SetPinned(Name, pinned: false);

    public string Process(bool Serialize)
    {
        var result = Process();
        if (Serialize)
        {
            return System.Text.Json.JsonSerializer.Serialize(result, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        }
        else
        {
            return result.ToString() ?? "";
        }
    }
}

public static class PinHelper
{
    public static object SetPinned(string name, bool pinned, string? version = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw AzclipsErrorException.UsageError("Name is required.");
        }

        NuGetVersion? requestedVersion = null;
        if (version is not null && (!pinned || !NuGetVersion.TryParse(version, out requestedVersion)))
        {
            throw AzclipsErrorException.UsageError(
                "Version must be a valid NuGet version and is only supported when pinning.",
                new Dictionary<string, object?> { ["version"] = version });
        }

        var store = AzclipsServiceProvider.GetRequiredService<IExtensionRegistryStore>();
        var registry = store.Load();
        var (discoveredRegistry, selections) = DiscoveryBackedExtensionRegistry.BuildDiscoveredWithCandidates(registry);

        // Resolve against discovered state first. This allows pin/unpin to work even when the
        // package exists on disk but has no preference entry in registry.json.
        if (!RegistryLookup.TryFind(discoveredRegistry, name, out var discoveredMatch))
        {
            var message = $"No installed extension matches '{name}' (by package id or short name).";
            if (RegistryLookup.SuggestPackageForToken(discoveredRegistry, name, out var suggested))
            {
                var verb = pinned ? "pin" : "unpin";
                message += $" '{name}' is a verb contributed by package '{suggested}'; " +
                           $"to {verb} that package use '--name {RegistryLookup.ToShortName(suggested)}'.";
            }
            throw AzclipsErrorException.ExtensionNotFound(
                message,
                new Dictionary<string, object?> { ["name"] = name });
        }

        var selection = selections[discoveredMatch.Key];
        var candidates = new[] { selection.Selected }.Concat(selection.Ignored).ToArray();
        var target = pinned ? selection.Selected : ExtensionCandidateSelector.Select(candidates).Selected;
        if (requestedVersion is not null)
        {
            var matches = candidates.Where(candidate =>
                NuGetVersion.TryParse(candidate.ResolvedVersion, out var candidateVersion) &&
                VersionComparer.VersionRelease.Equals(candidateVersion, requestedVersion)).ToArray();
            if (matches.Length == 0)
            {
                var availableVersions = candidates.Select(candidate => candidate.ResolvedVersion)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                throw AzclipsErrorException.ExtensionNotFound(
                    $"Version '{version}' of '{discoveredMatch.Key}' is not available. " +
                    $"Available versions: {string.Join(", ", availableVersions)}. No preferences were changed.",
                    new Dictionary<string, object?>
                    {
                        ["packageId"] = discoveredMatch.Key,
                        ["version"] = version,
                        ["availableVersions"] = availableVersions,
                    });
            }
            target = ExtensionCandidateSelector.Select(matches).Selected;
        }

        var selectedEntry = DiscoveryBackedExtensionRegistry.BuildRegistryEntry(target);
        if (pinned)
        {
            selectedEntry.Source = discoveredMatch.Value.Source;
            selectedEntry.InstalledAt = discoveredMatch.Value.InstalledAt;
        }
        var (packageId, entry, mutated) = ApplyPinChange(registry, discoveredMatch.Key, pinned, selectedEntry);
        if (mutated)
        {
            store.Save(registry);
        }
        return Project(packageId, entry, discoveredMatch.Value.Verb);
    }

    /// <summary>
    /// Applies a discovered pin target, or removes the package preference when unpinning.
    /// The returned entry describes the resulting selection without persisting discovered leaves.
    /// </summary>
    /// <remarks>
    /// Discovery supplies the target entry when available; callers without discovery
    /// retain the existing target. Returned entries copy the command contract lists.
    /// </remarks>
    public static (string PackageId, ExtensionRegistryEntry Entry, bool Mutated) ApplyPinChange(
        ExtensionRegistry registry,
        string name,
        bool pinned,
        ExtensionRegistryEntry? selectedEntry = null)
    {
        ArgumentNullException.ThrowIfNull(registry);

        KeyValuePair<string, ExtensionRegistryEntry> match;
        bool found;
        if (selectedEntry is not null)
        {
            match = default;
            found = false;
            foreach (var pair in registry.Extensions)
            {
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    match = pair;
                    found = true;
                    break;
                }
            }
        }
        else
        {
            found = RegistryLookup.TryFind(registry, name, out match);
        }
        if (!found && selectedEntry is null)
        {
            var message = $"No installed extension matches '{name}' (by package id or short name).";
            if (RegistryLookup.SuggestPackageForToken(registry, name, out var suggested))
            {
                var verb = pinned ? "pin" : "unpin";
                message += $" '{name}' is a verb contributed by package '{suggested}'; " +
                           $"to {verb} that package use '--name {RegistryLookup.ToShortName(suggested)}'.";
            }
            throw AzclipsErrorException.ExtensionNotFound(
                message,
                new Dictionary<string, object?> { ["name"] = name });
        }

        var packageId = found ? match.Key : name;
        var existing = found ? match.Value : null;
        var selected = selectedEntry ?? match.Value;
        var entry = new ExtensionRegistryEntry
        {
            Verb = selected.Verb,
            Version = selected.Version,
            Pinned = pinned,
            Source = selected.Source,
            InstalledAt = selected.InstalledAt,
            Contributions = new List<Contribution>(selected.Contributions),
            Namespaces = new List<string>(selected.Namespaces),
        };
        if (!pinned)
        {
            return (packageId, entry, registry.Extensions.Remove(packageId));
        }
        if (existing is { Pinned: true } && existing.Version == entry.Version)
        {
            return (packageId, entry, false);
        }
        registry.Extensions[packageId] = entry;
        return (packageId, entry, true);
    }

    private static object Project(string packageId, ExtensionRegistryEntry entry, string? discoveredVerb = null) => new
    {
        PackageId = packageId,
        Verb = entry.Verb ?? discoveredVerb,
        Version = entry.Version,
        Pinned = entry.Pinned,
        Source = entry.Source,
        InstalledAt = entry.InstalledAt,
    };
}

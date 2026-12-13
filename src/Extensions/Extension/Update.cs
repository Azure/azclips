// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.DependencyInjection;
using Core.Extensions;
using NuGet.Versioning;

namespace Microsoft.Azure.Azclips.Extensions.Extension.Processors;

public class UpdateExtensionProcessor : IProcessor
{
    private OutputStreamDelegate _writeOutput = null!;

    [ArgumentInfo(
    Required = true,
    Description = @"Package id (full or short suffix) of the extension to update. Verb and namespace tokens are not accepted.",
    SerializedName = @"Name")]
    public string Name { get; set; } = string.Empty;

    [ArgumentInfo(
    Required = false,
    Description = @"Target version. Defaults to the latest available from the configured feed.",
    SerializedName = @"Version")]
    public string? Version { get; set; }

    [ArgumentInfo(
    Required = false,
    Description = @"Feed URL to install the new version from.",
    SerializedName = @"FeedUrl")]
    public string? FeedUrl { get; set; }

    [ArgumentInfo(
    Required = false,
    Description = @"Update a pinned extension and move its pin to the newly installed version. No-ops preserve the pin.",
    SerializedName = @"Force")]
    public bool Force { get; set; }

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

    public object Process()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            throw AzclipsErrorException.UsageError("Name is required to update an extension.");
        }
        if (Version is not null && !NuGetVersion.TryParse(Version, out _))
        {
            throw AzclipsErrorException.UsageError("Version must be a valid NuGet version.");
        }

        var telemetryService = AzclipsServiceProvider.GetRequiredService<ITelemetryService>();
        var loggingService = AzclipsServiceProvider.GetRequiredService<ILoggingService>();
        using var activity = telemetryService.StartActivity($"{nameof(UpdateExtensionProcessor)}.{nameof(Process)}");

        var store = AzclipsServiceProvider.GetRequiredService<IExtensionRegistryStore>();
        var registry = store.Load();
        var (discovered, selections) = DiscoveryBackedExtensionRegistry.BuildDiscoveredWithCandidates(registry);

        if (!RegistryLookup.TryFind(discovered, Name, out var match))
        {
            var message = $"No installed extension matches '{Name}' (by package id or short name). Use 'extension add' first.";
            if (RegistryLookup.SuggestPackageForToken(discovered, Name, out var suggested))
            {
                message = $"No installed extension matches '{Name}' (by package id or short name). " +
                          $"'{Name}' is a verb contributed by package '{suggested}'; to update that package use '--name {RegistryLookup.ToShortName(suggested)}'.";
            }
            throw AzclipsErrorException.ExtensionNotFound(
                message,
                new Dictionary<string, object?> { ["name"] = Name });
        }

        var packageId = match.Key;
        var existing = match.Value;

        // Tag activity with pre-update snapshot; post-install reads below refresh to the new shape.
        activity?.SetTag("extension.package_id", packageId);
        activity?.SetTag("extension.version", existing.Version);
        activity?.SetTag("extension.source", (FeedUrl ?? existing.Source) ?? "path");

        // Pinning blocks update unless --force is passed.
        if (existing.Pinned && !Force)
        {
            throw AzclipsErrorException.PinViolation(
                $"Extension '{packageId}' is pinned at version '{existing.Version}'. Pass --force to override the pin.",
                new Dictionary<string, object?>
                {
                    ["packageId"] = packageId,
                    ["pinnedVersion"] = existing.Version,
                });
        }

        var installer = new ExtensionInstaller(loggingService, feedUrl: FeedUrl ?? existing.Source);
        var targetVersion = installer.ResolveVersionAsync(packageId, Version).GetAwaiter().GetResult();
        var selection = selections[packageId];
        var alreadyDiscovered = new[] { selection.Selected }.Concat(selection.Ignored).Any(candidate =>
            NuGetVersion.TryParse(candidate.ResolvedVersion, out var candidateVersion) &&
            VersionComparer.VersionRelease.Equals(candidateVersion, NuGetVersion.Parse(targetVersion)));
        if (alreadyDiscovered)
        {
            return AlreadyAvailable(targetVersion);
        }
        using var installation = installer.PrepareExtensionAsync(
            packageId,
            targetVersion,
            CancellationToken.None
        ).GetAwaiter().GetResult();

        var resolvedVersion = installation.Version;
        var installPath = installation.ContentPath;
        if (installation.AlreadyInstalled)
        {
            if (ExtensionVerbReader.ReadVerbs(installPath).Count == 0)
            {
                throw AzclipsErrorException.ExtensionNotFound(
                    $"Extension '{packageId}@{resolvedVersion}' has an incomplete or invalid installation at '{installPath}'. " +
                    "Move this version directory aside and retry update. No files or preferences were changed.",
                    new Dictionary<string, object?> { ["packageId"] = packageId, ["version"] = resolvedVersion });
            }
            return AlreadyAvailable(resolvedVersion);
        }

        var compatResult = CompatibilityGuard.CheckAssembly(installPath, currentCoreVersion: "1.0.0");
        if (!compatResult.IsCompatible)
        {
            throw AzclipsErrorException.CompatibilityViolation(
                $"Extension '{packageId}' is not compatible with this host: {compatResult.Reason}.",
                new Dictionary<string, object?> { ["packageId"] = packageId, ["version"] = resolvedVersion });
        }

        var verbs = ExtensionVerbReader.ReadVerbs(installPath);
        if (verbs.Count == 0)
        {
            throw AzclipsErrorException.VerbConflict(
                $"Updated package '{packageId}' does not declare an [ExtensionVerb] attribute.",
                new Dictionary<string, object?> { ["packageId"] = packageId });
        }
        activity?.SetTag("extension.namespace_count", verbs.Count);

        var existingVerbs = new HashSet<string>(existing.Namespaces, StringComparer.OrdinalIgnoreCase);
        if (!existingVerbs.SetEquals(verbs))
        {
            throw AzclipsErrorException.VerbConflict(
                $"Updated package '{packageId}' declares verbs [{string.Join(", ", verbs)}], " +
                $"but the discovery-selected version owned [{string.Join(", ", existingVerbs)}]. " +
                "Refusing to silently rebind. Use 'extension add' for a deliberate namespace change.",
                new Dictionary<string, object?>
                {
                    ["packageId"] = packageId,
                    ["newVerbs"] = verbs,
                    ["existingVerbs"] = existingVerbs.ToArray(),
                });
        }

        activity?.SetTag("extension.version", resolvedVersion);
        var leafKeys = LeafReader.ReadCliLeafKeys(installPath);
        activity?.SetTag("extension.contribution_count", leafKeys.Count);
        ExtensionAddPlanner.PlanContributions(packageId, verbs, leafKeys, discovered);

        installation.Commit(() =>
        {
            if (existing.Pinned)
            {
                registry.Extensions[packageId] = new ExtensionRegistryEntry
                {
                    Version = resolvedVersion,
                    Pinned = true,
                    Source = FeedUrl ?? existing.Source,
                    InstalledAt = DateTimeOffset.UtcNow,
                };
                store.Save(registry);
            }
        });
        return BuildResult(packageId, existing, resolvedVersion, verbs, existing.Pinned, updated: true);

        object AlreadyAvailable(string version)
        {
            loggingService.Info($"Extension '{packageId}@{version}' is already available. No changes made. " +
                $"Use 'extension pin --name {packageId} --version {version}' to select an available version.");
            var pinned = registry.Extensions.TryGetValue(packageId, out var preference) &&
                preference.Pinned && NuGetVersion.TryParse(preference.Version, out var pinnedVersion) &&
                VersionComparer.VersionRelease.Equals(pinnedVersion, NuGetVersion.Parse(version));
            return BuildResult(packageId, existing, version, existing.Namespaces, pinned, updated: false);
        }
    }

    private static object BuildResult(string packageId, ExtensionRegistryEntry existing,
        string version, IReadOnlyList<string> verbs, bool pinned, bool updated) => new
        {
            PackageId = packageId,
            Verb = existing.Verb ?? verbs.FirstOrDefault(),
            Verbs = verbs,
            PreviousVersion = existing.Version,
            Version = version,
            Pinned = pinned,
            Updated = updated,
        };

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

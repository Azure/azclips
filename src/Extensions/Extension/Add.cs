// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.DependencyInjection;
using Core.Extensions;
using NuGet.Versioning;

namespace Microsoft.Azure.Azclips.Extensions.Extension.Processors;

public class AddExtensionProcessor : IProcessor
{
    private OutputStreamDelegate _writeOutput = null!;

    [ArgumentInfo(
    Required = false,
    Description = @"Package id (full or short suffix) of the extension to add from a feed. Verb and namespace tokens are not accepted. Omit when using --path.",
    SerializedName = @"Name")]
    public string? Name { get; set; }

    [ArgumentInfo(
    Required = false,
    Description = @"Optional version to install when using --name. Omit to use the latest available package version.",
    SerializedName = @"Version")]
    public string? Version { get; set; }

    [ArgumentInfo(
    Required = false,
    Description = @"NuGet feed URL to install from when using --name.",
    SerializedName = @"FeedUrl")]
    public string? FeedUrl { get; set; }

    [ArgumentInfo(
    Required = false,
    Description = @"Path to a local extension .nupkg file to install.",
    SerializedName = @"Path")]
    public string? Path { get; set; }

    [ArgumentInfo(
    Required = false,
    Description = @"Pin the new version, replacing any existing pin. Already-installed versions are unchanged.",
    SerializedName = @"Pin")]
    public bool Pin { get; set; }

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
        if (string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Path))
        {
            throw AzclipsErrorException.UsageError("Either Name or Path must be provided to add an extension.");
        }

        var telemetryService = AzclipsServiceProvider.GetRequiredService<ITelemetryService>();
        var loggingService = AzclipsServiceProvider.GetRequiredService<ILoggingService>();
        using var activity = telemetryService.StartActivity($"{nameof(AddExtensionProcessor)}.{nameof(Process)}");

        // Tag the activity with extension dimensions early so failed installs (mid-iteration
        // throws) still carry whatever was determined before the throw. `extension.source`
        // distinguishes feed installs from local-path sideloads ("path" sentinel).
        activity?.SetTag("extension.source", FeedUrl ?? "path");

        var installer = new ExtensionInstaller(loggingService, feedUrl: FeedUrl);
        ExtensionInstaller.PreparedExtension prepared;
        if (!string.IsNullOrWhiteSpace(Name))
        {
            // Resolve --name through the hint table so a verb (e.g. "vm") works symmetrically
            // with the dispatcher's unknown-verb suggestion; full package ids passthrough.
            var resolvedPackageId = ResolvePackageId(Name!, ExtensionHintTable.Default);
            try
            {
                prepared = installer.PrepareExtensionAsync(
                    resolvedPackageId,
                    Version,
                    CancellationToken.None
                ).GetAwaiter().GetResult();
            }
            catch (AzclipsErrorException ex) when (ex.Code == "ExtensionNotFound" && ex.Message.StartsWith("Could not find package", StringComparison.Ordinal))
            {
                // Feed miss: append a local-artifact suggestion if a fresh nupkg exists in artifacts/Debug/.
                var localHint = LocalArtifactProbe.Find(resolvedPackageId);
                var details = new Dictionary<string, object?>
                {
                    ["packageId"] = resolvedPackageId,
                    ["requestedName"] = Name,
                };
                if (localHint is not null)
                {
                    details["localArtifact"] = localHint;
                    throw AzclipsErrorException.ExtensionNotFound(
                        $"{ex.Message}\n\nA local build artifact was found. Try:\n  az extension add --path \"{localHint}\"",
                        details);
                }
                throw AzclipsErrorException.ExtensionNotFound(ex.Message, details);
            }
        }
        else
        {
            prepared = installer.PrepareFromPackageAsync(Path!, CancellationToken.None).GetAwaiter().GetResult();
        }

        using var installation = prepared;
        var packageId = installation.PackageId;
        var version = installation.Version;
        var installPath = installation.ContentPath;
        activity?.SetTag("extension.package_id", packageId);
        activity?.SetTag("extension.version", version);

        var store = AzclipsServiceProvider.GetRequiredService<IExtensionRegistryStore>();
        var registry = store.Load();
        if (installation.AlreadyInstalled)
        {
            var existingVerbs = ExtensionVerbReader.ReadVerbs(installPath);
            if (existingVerbs.Count == 0)
            {
                throw AzclipsErrorException.ExtensionNotFound(
                    $"Extension '{packageId}@{version}' has an incomplete or invalid installation at '{installPath}': " +
                    "no extension DLL declaring [ExtensionVerb] was found. " +
                    "Move this version directory aside and retry add. No files or preferences were changed.",
                    new Dictionary<string, object?>
                    {
                        ["packageId"] = packageId,
                        ["version"] = version,
                        ["installPath"] = installPath,
                    });
            }
            var existingContributions = LeafReader.ReadCliLeafKeys(installPath).Select(key =>
            {
                var (verb, path) = LeafReader.SplitLeafKey(key);
                return new Contribution { Verb = verb, Path = path };
            }).ToArray();
            var pinned = registry.Extensions.TryGetValue(packageId, out var preference) &&
                preference.Pinned && NuGetVersion.TryParse(preference.Version, out var pinnedVersion) &&
                VersionComparer.VersionRelease.Equals(pinnedVersion, NuGetVersion.Parse(version));
            loggingService.Info($"Extension '{packageId}@{version}' is already installed. No changes made.");
            return BuildResult(packageId, version, installation.InstallPath, existingVerbs, existingContributions, pinned);
        }

        // Compatibility check before any expensive validation. Reads
        // [AzclipsCompatibility] via MetadataLoadContext (no exec); failure rolls back below.
        // TODO: replace literal "1.0.0" with a single host-version source-of-truth.
        var compatResult = CompatibilityGuard.CheckAssembly(installPath, currentCoreVersion: "1.0.0");
        if (!compatResult.IsCompatible)
        {
            throw AzclipsErrorException.CompatibilityViolation(
                $"Extension '{packageId}' is not compatible with this host: {compatResult.Reason}.",
                new Dictionary<string, object?>
                {
                    ["packageId"] = packageId,
                    ["version"] = version,
                    ["reason"] = compatResult.Reason,
                });
        }

        // Read declared verb(s) from installed DLLs without executing extension code.
        // [ExtensionVerb] is repeatable; an extension may claim multiple namespaces.
        var verbs = ExtensionVerbReader.ReadVerbs(installPath);
        if (verbs.Count == 0)
        {
            throw AzclipsErrorException.VerbConflict(
                $"Extension '{packageId}' does not declare an [ExtensionVerb] attribute. " +
                $"AzClips extensions must declare at least one top-level verb.",
                new Dictionary<string, object?> { ["packageId"] = packageId });
        }
        activity?.SetTag("extension.namespace_count", verbs.Count);

        // Verbs are shared across extensions; collisions resolve per-leaf at the (verb, path)
        // tuple level below via ExtensionAddPlanner's LeafConflict guard.

        // Read leaves (s_cliTable keys) from the installed DLLs and conflict-check every
        // (verb, path) tuple against the registry.
        var leafKeys = LeafReader.ReadCliLeafKeys(installPath);
        activity?.SetTag("extension.contribution_count", leafKeys.Count);
        // File registry only carries preferences (contributions are stripped on Save); overlay
        // live discovery so PlanContributions can see already-installed leaves and detect collisions.
        var planningRegistry = DiscoveryBackedExtensionRegistry.BuildDiscoveredWithPreferences(registry);
        var contributions = new List<Contribution>(
            ExtensionAddPlanner.PlanContributions(packageId, verbs, leafKeys, planningRegistry));

        if (Pin)
        {
            registry.Extensions[packageId] = new ExtensionRegistryEntry
            {
                Version = version,
                Pinned = Pin,
                Source = FeedUrl,
                InstalledAt = DateTimeOffset.UtcNow,
            };
            installation.Commit(() => store.Save(registry));
        }
        else
        {
            installation.Commit(() => { });
        }

        loggingService.Info($"Installed {packageId}@{version} to {installation.InstallPath}");
        return BuildResult(packageId, version, installation.InstallPath, verbs, contributions, Pin);
    }

    private static object BuildResult(string packageId, string version, string installPath,
        IReadOnlyList<string> verbs, IReadOnlyList<Contribution> contributions, bool pinned) => new
        {
            PackageId = packageId,
            Version = version,
            Verb = verbs.FirstOrDefault(),
            Verbs = verbs,
            Pinned = pinned,
            InstalledExtensionPath = installPath,
            Contributions = contributions.Select(c => new { c.Verb, c.Path }).ToArray(),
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

    /// <summary>
    /// Resolve the user-supplied <c>--name</c> token to a NuGet package id. Verbs are not valid
    /// install identifiers — a single package can contribute many verbs (Compute owns both
    /// <c>vm</c> and <c>disk</c>), so accepting a verb would silently install the whole package.
    /// Symmetric with the remove/show/update/pin/unpin commands.
    /// <list type="number">
    ///   <item>Dotted token → passthrough (e.g. <c>Contoso.Foo</c>, <c>Microsoft.Azure.Azclips.Extensions.Compute</c>).</item>
    ///   <item>Bare token matching a verb in <see cref="ExtensionHintTable"/> → throw
    ///         <see cref="AzclipsErrorException.UsageError(string, IReadOnlyDictionary{string, object?}?)"/>
    ///         pointing at the owning package id.</item>
    ///   <item>Otherwise → legacy <c>Microsoft.Azure.Azclips.Extensions.{name}</c> prefix-strip
    ///         (first-party short names like <c>Resources</c>, <c>Compute</c>).</item>
    /// </list>
    /// </summary>
    public static string ResolvePackageId(string name, ExtensionHintTable hints)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(hints);

        // (1) Dotted token => already a package id. Don't second-guess the user; this also lets
        // third-party extensions (Contoso.Foo) install via --name without a hint entry.
        if (name.Contains('.'))
        {
            return name;
        }

        // (2) Bare token matches a verb in the hint catalog: reject with a precise suggestion.
        // Verbs are sub-units of a package, not packages — installing by verb would silently
        // pull in unrelated sibling verbs (e.g. `add --name disk` would install Compute, which
        // also ships `vm`). The user should name the package directly.
        if (hints.TryGetPackageId(name, out var owningPackage))
        {
            var suggestion = RegistryLookup.ToShortName(owningPackage);
            throw AzclipsErrorException.UsageError(
                $"'{name}' is a verb contributed by package '{owningPackage}', not a package identifier. " +
                $"To install that package use:\n  az extension add --name {suggestion}",
                new Dictionary<string, object?>
                {
                    ["requestedName"] = name,
                    ["owningPackageId"] = owningPackage,
                });
        }

        // (3) First-party prefix-strip fallback.
        return $"Microsoft.Azure.Azclips.Extensions.{name}";
    }

}

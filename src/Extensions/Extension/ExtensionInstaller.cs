// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Configuration.Options;
using Core.DependencyInjection;
using Core.Extensions;
using NuGet.Common;
using NuGet.Configuration;
using NuGet.Frameworks;
using NuGet.Packaging;
using NuGet.Packaging.Core;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;

namespace Microsoft.Azure.Azclips.Extensions.Extension;

/// <summary>
/// Installs Azclips extensions from NuGet feeds or local packages using official NuGet APIs.
/// </summary>
public class ExtensionInstaller
{
    public string InstallPath { get; }
    public NuGetFramework TargetFramework { get; }
    public string? FeedUrl { get; }

    private readonly ILoggingService _logger;

    public ExtensionInstaller(ILoggingService logger, string? feedUrl = null)
    {
        _logger = logger;
        // Install root is a plumbing detail resolved from the same config key the loaders honor
        // (assemblyLoading.installedExtensionsRoot); callers never pass a path.
        var config = AzclipsServiceProvider.GetRequiredService<IConfigurationService>();
        InstallPath = config.GetConfiguration<AssemblyLoadingOptions>().InstalledExtensionsRoot;

        TargetFramework = new NuGetFramework(".NETCoreApp", Environment.Version);
        FeedUrl = feedUrl;

        Directory.CreateDirectory(InstallPath);
    }

    /// <summary>
    /// Installs an extension from NuGet feed.
    /// </summary>
    /// <param name="packageId">The NuGet package ID.</param>
    /// <param name="version">The package version.</param>
    /// <param name="includePrerelease">Whether to include prerelease versions when resolving the latest version.</param>
    /// <param name="includeUnlisted">Whether to include unlisted versions when resolving the latest version.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Path to the installed extension directory.</returns>
    public async Task<string> InstallExtensionAsync(
        string packageId,
        string? version,
        bool includePrerelease = true,
        bool includeUnlisted = false,
        CancellationToken cancellationToken = default)
    {
        var repository = GetSourceRepository();
        version = await ResolveVersionAsync(packageId, version, repository, cancellationToken, includePrerelease, includeUnlisted);
        var outputDir = InitializeExtensionFolder(packageId, version);

        var rootPackage = new PackageIdentity(packageId, NuGetVersion.Parse(version));
        _logger.Info($"Installing {packageId}@{version}...");
        await ExtractPackageAssembliesAsync(rootPackage, repository, outputDir, cancellationToken);

        _logger.Info($"Installed {packageId}@{version} to {outputDir}");
        return outputDir;
    }

    /// <summary>
    /// Installs an extension from a local .nupkg file.
    /// </summary>
    /// <param name="packagePath">Path to the .nupkg file.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Path to the installed extension directory.</returns>
    public async Task<string> InstallFromPackageAsync(
        string packagePath,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(packagePath))
        {
            throw new FileNotFoundException($"Package not found: {packagePath}");
        }

        using var stream = File.OpenRead(packagePath);
        using var packageReader = new PackageArchiveReader(stream);

        var nuspec = packageReader.NuspecReader;
        var packageId = nuspec.GetId();
        var version = nuspec.GetVersion();
        var outputDir = InitializeExtensionFolder(packageId, version.ToString());

        // Extract the main package first
        _logger.Info($"Extracting {packageId}@{version}...");
        await ExtractLibItemsAsync(packageReader, outputDir, cancellationToken);

        _logger.Info($"Installed {packageId}@{version} from {packagePath}");
        return outputDir;
    }

    public async Task<PreparedExtension> PrepareExtensionAsync(
        string packageId,
        string? version,
        CancellationToken cancellationToken = default)
    {
        var repository = GetSourceRepository();
        version = await ResolveVersionAsync(packageId, version, repository, cancellationToken);
        var identity = new PackageIdentity(packageId, NuGetVersion.Parse(version));
        return await PrepareAsync(identity,
            path => ExtractPackageAssembliesAsync(identity, repository, path, cancellationToken));
    }

    public async Task<string> ResolveVersionAsync(string packageId, string? version,
        CancellationToken cancellationToken = default)
    {
        return await ResolveVersionAsync(packageId, version, GetSourceRepository(), cancellationToken);
    }

    public async Task<PreparedExtension> PrepareFromPackageAsync(
        string packagePath,
        CancellationToken cancellationToken = default)
    {
        using var stream = File.OpenRead(packagePath);
        using var reader = new PackageArchiveReader(stream);
        var identity = new PackageIdentity(reader.NuspecReader.GetId(), reader.NuspecReader.GetVersion());
        return await PrepareAsync(identity, path => ExtractLibItemsAsync(reader, path, cancellationToken));
    }

    private async Task<PreparedExtension> PrepareAsync(PackageIdentity identity, Func<string, Task> extract)
    {
        var packageDirectory = Directory.EnumerateDirectories(InstallPath).FirstOrDefault(path =>
            string.Equals(Path.GetFileName(path), identity.Id, StringComparison.OrdinalIgnoreCase))
            ?? Path.Combine(InstallPath, identity.Id);
        var installedDirectory = Directory.Exists(packageDirectory)
            ? Directory.EnumerateDirectories(packageDirectory).FirstOrDefault(path =>
                NuGetVersion.TryParse(Path.GetFileName(path), out var version) &&
                VersionComparer.VersionRelease.Equals(version, identity.Version))
            : null;
        if (installedDirectory is not null)
        {
            return new PreparedExtension(identity.Id, Path.GetFileName(installedDirectory),
                installedDirectory, stagingPath: null, _logger);
        }

        var versionText = identity.Version.ToNormalizedString();
        // GUID children are not semantic versions, so discovery ignores in-progress installs.
        var stagingPath = Path.Combine(InstallPath, ".staging", Guid.NewGuid().ToString("N"));
        var prepared = new PreparedExtension(identity.Id, versionText,
            Path.Combine(packageDirectory, versionText), stagingPath, _logger);
        try
        {
            Directory.CreateDirectory(stagingPath);
            await extract(stagingPath);
            return prepared;
        }
        catch
        {
            prepared.Dispose();
            throw;
        }
    }

    public sealed class PreparedExtension : IDisposable
    {
        private readonly string? _stagingPath;
        private readonly ILoggingService _logger;
        private bool _published;
        private bool _committed;

        internal PreparedExtension(string packageId, string version, string installPath,
            string? stagingPath, ILoggingService logger)
        {
            PackageId = packageId;
            Version = version;
            InstallPath = installPath;
            _stagingPath = stagingPath;
            _logger = logger;
        }

        public string PackageId { get; }
        public string Version { get; }
        public string InstallPath { get; }
        public string ContentPath => _stagingPath ?? InstallPath;
        public bool AlreadyInstalled => _stagingPath is null;

        public (IReadOnlyList<string> Verbs, IReadOnlyList<string> LeafKeys) ReadContract()
        {
            (IReadOnlyList<string> Verbs, IReadOnlyList<string> LeafKeys) contract;
            try
            {
                contract = LeafReader.ReadContract(ContentPath);
            }
            catch (InvalidOperationException ex) when (AlreadyInstalled)
            {
                throw InvalidInstallation(ex.Message);
            }

            if (AlreadyInstalled && contract.Verbs.Count == 0)
            {
                throw InvalidInstallation("No extension index declaring [ExtensionVerb] was found.");
            }
            return contract;

            AzclipsErrorException InvalidInstallation(string reason) =>
                AzclipsErrorException.ExtensionNotFound(
                    $"Extension '{PackageId}@{Version}' has an incomplete or invalid installation at '{ContentPath}': " +
                    $"{reason} Move this version directory aside and retry the command. No files or preferences were changed.",
                    new Dictionary<string, object?>
                    {
                        ["packageId"] = PackageId,
                        ["version"] = Version,
                        ["installPath"] = ContentPath,
                    });
        }

        public void Commit(Action savePreferences)
        {
            if (AlreadyInstalled || _committed)
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(InstallPath)!);
            Directory.Move(ContentPath, InstallPath);
            _published = true;
            savePreferences();
            _committed = true;
        }

        public void Dispose()
        {
            var cleanupPath = _published ? (_committed ? null : InstallPath) : _stagingPath;
            if (cleanupPath is null)
            {
                return;
            }

            try
            {
                if (Directory.Exists(cleanupPath))
                {
                    Directory.Delete(cleanupPath, recursive: true);
                }
            }
            catch (IOException ex)
            {
                _logger.Error($"Failed to clean up extension installation '{cleanupPath}': {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.Error($"Failed to clean up extension installation '{cleanupPath}': {ex.Message}");
            }
        }
    }

    private string InitializeExtensionFolder(string packageId, string version)
    {
        var extensionDir = Path.Combine(InstallPath, packageId, version);
        try
        {
            if (Directory.Exists(extensionDir))
            {
                Directory.Delete(extensionDir, recursive: true);
            }

            Directory.CreateDirectory(extensionDir);
            return extensionDir;
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException(
                $"Failed to prepare installation directory '{extensionDir}' for extension '{packageId}@{version}'. Files may be in use or locked.",
                ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new InvalidOperationException(
                $"Access denied while preparing installation directory '{extensionDir}' for extension '{packageId}@{version}'.",
                ex);
        }
    }

    internal static string RequireFeedUrl(string? feedUrl)
    {
        if (string.IsNullOrWhiteSpace(feedUrl))
        {
            throw AzclipsErrorException.UsageError(
                "Feed-based extension installs and updates require --feed-url. Bundled extensions need no installation. " +
                "To install a local package, use 'az extension add --path <package.nupkg>'.");
        }

        return feedUrl;
    }

    private SourceRepository GetSourceRepository() =>
        Repository.Factory.GetCoreV3(new PackageSource(RequireFeedUrl(FeedUrl), "CustomFeed"));

    private static async Task<string> ResolveVersionAsync(
        string packageId,
        string? version,
        SourceRepository repository,
        CancellationToken cancellationToken,
        bool includePrerelease = true,
        bool includeUnlisted = false)
    {
        if (!string.IsNullOrWhiteSpace(version))
        {
            return version;
        }

        using var cacheContext = new SourceCacheContext();
        var metadataResource = await repository.GetResourceAsync<PackageMetadataResource>(cancellationToken);
        var packages = await metadataResource.GetMetadataAsync(
            packageId,
            includePrerelease,
            includeUnlisted,
            cacheContext,
            NullLogger.Instance,
            cancellationToken);

        return packages
            .Select(p => p.Identity.Version)
            .OrderByDescending(v => v)
            .FirstOrDefault()?.ToString()
            ?? throw AzclipsErrorException.ExtensionNotFound($"Could not find package {packageId} in the specified NuGet feed.");
    }

    /// <summary>
    /// Downloads the package to a temporary archive and extracts its assemblies.
    /// The shared NuGet global packages folder is neither read nor written.
    /// </summary>
    private async Task ExtractPackageAssembliesAsync(
        PackageIdentity package,
        SourceRepository repository,
        string outputDir,
        CancellationToken cancellationToken)
    {
        var downloadDirectory = Directory.CreateTempSubdirectory("azclips-download-").FullName;
        try
        {
            var archivePath = Path.Combine(downloadDirectory, "package.nupkg");
            await DownloadPackageAsync(package, repository, archivePath, cancellationToken);

            using var reader = new PackageArchiveReader(archivePath);
            await ExtractLibItemsAsync(reader, outputDir, cancellationToken);
        }
        finally
        {
            try
            {
                Directory.Delete(downloadDirectory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Error($"Failed to clean up package download '{downloadDirectory}': {ex.Message}");
            }
        }
    }

    private static async Task DownloadPackageAsync(
        PackageIdentity package,
        SourceRepository repository,
        string archivePath,
        CancellationToken cancellationToken)
    {
        var downloadDirectory = Path.GetDirectoryName(archivePath)!;
        using var cacheContext = new SourceCacheContext { NoCache = true, DirectDownload = true };
        var downloadResource = await repository.GetResourceAsync<DownloadResource>(cancellationToken);

        // With directDownload the global packages folder argument is unused; pass the temporary
        // directory so that nothing can reach the shared folder.
        using var downloadResult = await downloadResource.GetDownloadResourceResultAsync(
            package,
            new PackageDownloadContext(cacheContext, downloadDirectory, directDownload: true),
            downloadDirectory,
            NullLogger.Instance,
            cancellationToken);

        // NuGet reports cancellation as a result status instead of throwing.
        cancellationToken.ThrowIfCancellationRequested();

        if (downloadResult.Status == DownloadResourceResultStatus.Available)
        {
            await using var archive = File.Create(archivePath);
            await downloadResult.PackageStream.CopyToAsync(archive, cancellationToken);
            return;
        }

        if (downloadResult.Status == DownloadResourceResultStatus.NotFound)
        {
            throw AzclipsErrorException.ExtensionNotFound($"Could not find package {package.Id}@{package.Version} in the specified NuGet feed.");
        }

        throw new InvalidOperationException($"Could not download package {package.Id}@{package.Version} from the specified NuGet feed.");
    }

    /// <summary>
    /// Extracts lib items using official NuGetFrameworkUtility for framework selection.
    /// </summary>
    private async Task ExtractLibItemsAsync(
        PackageReaderBase packageReader,
        string outputDir,
        CancellationToken cancellationToken)
    {
        var libItems = (await packageReader.GetLibItemsAsync(cancellationToken)).ToList();

        if (libItems.Count == 0)
        {
            return;
        }

        // Use official NuGetFrameworkUtility for framework selection
        var nearestGroup = NuGetFrameworkUtility.GetNearest(
            libItems,
            TargetFramework,
            item => item.TargetFramework);

        if (nearestGroup == null)
        {
            return;
        }

        foreach (var item in nearestGroup.Items)
        {
            // Only extract DLLs and the build-time sidecar that ships alongside them.
            var isDll = item.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            var isSidecar = item.EndsWith(".commands.json", StringComparison.OrdinalIgnoreCase);
            if (!isDll && !isSidecar)
            {
                continue;
            }

            var targetPath = Path.Combine(outputDir, Path.GetFileName(item));

            if (File.Exists(targetPath))
            {
                continue;
            }

            using var itemStream = await packageReader.GetStreamAsync(item, cancellationToken);
            using var fileStream = File.Create(targetPath);
            await itemStream.CopyToAsync(fileStream, cancellationToken);
        }
    }
}
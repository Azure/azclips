using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Azclips.PackageSize;

public sealed record BuildIdentity(string Project, string Pipeline, string BuildId, string Commit, string Branch, string Repository = "");
public sealed record PayloadFile(string Path, long Bytes, string Component);
public sealed record PackageMeasurement(
    string Identity, string Kind, string Version, string Rid, string Profile,
    string FileName, string Sha256, long DownloadBytes, long ExpandedBytes, List<PayloadFile> Files)
{
    public int FileCount => Files.Count;
}

public sealed record Inventory(
    int SchemaVersion, string MeasurementDefinition, string SigningState, string SdkVersion,
    BuildIdentity Source, BuildIdentity? SigningRun, List<PackageMeasurement> Packages)
{
    public const int CurrentSchema = 1;
    public const string Definition = "archive-v1:regular-file-lengths;links-excluded;single-layer-expansion";
    public DateTimeOffset GeneratedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public static Inventory Read(string path)
    {
        var report = JsonSerializer.Deserialize<Inventory>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Empty package-size report.");
        report.Validate();
        return report;
    }

    public void Validate()
    {
        if (SchemaVersion != CurrentSchema || MeasurementDefinition != Definition)
            throw new InvalidDataException("Incompatible package-size measurement schema.");
        if (SigningState is not ("unsigned" or "signed"))
            throw new InvalidDataException("Invalid signing state.");
        if (Source is null || Packages is null || Packages.Count == 0
            || Packages.Any(p => p is null || string.IsNullOrWhiteSpace(p.Identity) || p.Files is null)
            || Packages.Select(p => p.Identity).Distinct(StringComparer.Ordinal).Count() != Packages.Count)
            throw new InvalidDataException("Package-size inventory is empty or contains duplicate identities.");
        if (Packages.Any(p => p.DownloadBytes < 0 || p.ExpandedBytes < 0
            || p.Files.Any(f => f.Bytes < 0) || p.Files.Sum(f => f.Bytes) != p.ExpandedBytes))
            throw new InvalidDataException("Invalid package byte measurements.");
    }

    public void Write(string directory, string markdown)
    {
        Validate();
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "sizes.json"), JsonSerializer.Serialize(this, JsonOptions));
        File.WriteAllText(Path.Combine(directory, "summary.md"), markdown);
    }

    public static List<PackageMeasurement> Collect(string root)
    {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException(root);
        var packages = new List<PackageMeasurement>();
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Package input cannot be a symbolic link: {path}");
            var name = Path.GetFileName(path);
            if (name.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase))
                packages.Add(Measure(path, null));
            else if (name.StartsWith("azcli-", StringComparison.Ordinal) || name.StartsWith("azps-cmdlets-", StringComparison.Ordinal))
            {
                if (name.EndsWith(".tar.gz", StringComparison.Ordinal) || name.EndsWith(".zip", StringComparison.Ordinal))
                    packages.Add(Measure(path, ArchiveIdentity(name)));
            }
        }
        return packages.OrderBy(p => p.Identity, StringComparer.Ordinal).ToList();
    }

    private static (string Id, string Kind, string Version, string Rid, string Profile) ArchiveIdentity(string name)
    {
        foreach (var bundle in new[] { "azcli-extensions", "azps-cmdlets" })
            if (name.StartsWith(bundle + "-", StringComparison.Ordinal))
                return (bundle, "bundle", name[(bundle.Length + 1)..^7], "any", "all");

        var match = Regex.Match(name,
            @"^azcli(?<lean>-lean)?-(?<version>.+)-(?<rid>linux-musl-arm64|linux-musl-x64|linux-arm64|linux-x64|win-arm64|win-x64|macos-arm64|macos-x86_64)\.(tar\.gz|zip)$");
        if (!match.Success)
            throw new InvalidDataException($"Unrecognized CLI archive name: {name}");
        var rid = match.Groups["rid"].Value.Replace("macos-x86_64", "osx-x64", StringComparison.Ordinal)
            .Replace("macos-arm64", "osx-arm64", StringComparison.Ordinal);
        var profile = match.Groups["lean"].Success ? "lean" : "full";
        return ($"cli:{rid}:{profile}", "cli", match.Groups["version"].Value, rid, profile);
    }

    private static PackageMeasurement Measure(string path, (string Id, string Kind, string Version, string Rid, string Profile)? identity)
    {
        var files = new List<PayloadFile>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        void Add(string name, long size)
        {
            name = name.Replace('\\', '/');
            while (name.StartsWith("./", StringComparison.Ordinal))
                name = name[2..];
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith('/') || name.Contains(':')
                || name.Split('/').Any(s => s is ".." or ".") || !names.Add(name))
                throw new InvalidDataException($"Unsafe or duplicate archive entry: {name}");
            var segments = name.Split('/');
            var component = segments.Length > 2 && segments[0] == "Extensions"
                ? $"Extensions/{segments[1]}" : "root";
            files.Add(new(name, size, component));
        }

        using (var stream = File.OpenRead(path))
        {
            if (path.EndsWith(".tar.gz", StringComparison.Ordinal))
            {
                using var gzip = new GZipStream(stream, CompressionMode.Decompress);
                using var tar = new TarReader(gzip);
                while (tar.GetNextEntry() is { } entry)
                    if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile)
                        Add(entry.Name, entry.Length);
            }
            else
            {
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
                if (identity is null)
                {
                    var nuspec = zip.Entries.Single(e => !e.FullName.Contains('/') && e.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
                    using var xmlStream = nuspec.Open();
                    using var reader = XmlReader.Create(xmlStream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var metadata = XDocument.Load(reader).Descendants().Single(e => e.Name.LocalName == "metadata");
                    var id = metadata.Elements().Single(e => e.Name.LocalName == "id").Value;
                    var version = metadata.Elements().Single(e => e.Name.LocalName == "version").Value;
                    var kind = id.StartsWith("AzCli.Extensions.", StringComparison.OrdinalIgnoreCase)
                        || id.StartsWith("Microsoft.Azure.Azclips.Extensions.", StringComparison.OrdinalIgnoreCase)
                        ? "cli-extension" : "powershell-module";
                    identity = ($"nuget:{id.ToLowerInvariant()}", kind, version, "any", "all");
                }
                foreach (var entry in zip.Entries)
                {
                    var unixType = (entry.ExternalAttributes >> 16) & 0xF000;
                    if (!entry.FullName.EndsWith('/') && unixType != 0xA000)
                        Add(entry.FullName, entry.Length);
                }
            }
        }
        var info = identity ?? throw new InvalidDataException("Missing package identity.");
        using var hashStream = File.OpenRead(path);
        return new(info.Id, info.Kind, info.Version, info.Rid, info.Profile,
            Path.GetFileName(path), Convert.ToHexStringLower(SHA256.HashData(hashStream)),
            new FileInfo(path).Length, files.Sum(f => f.Bytes), files.OrderBy(f => f.Path, StringComparer.Ordinal).ToList());
    }
}

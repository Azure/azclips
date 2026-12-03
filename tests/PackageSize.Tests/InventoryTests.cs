using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Azclips.PackageSize;

namespace PackageSize.Tests;

public sealed class InventoryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"package-sizes-{Guid.NewGuid():N}");

    public InventoryTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void ZipMeasuresFinalPayloadAndExcludesLinks()
    {
        var path = Path.Combine(root, "azcli-lean-1.0.0-win-x64.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Add(zip, "az.exe", "abc");
            Add(zip, "Extensions/Compute/deps/a.dll", "12345");
            var link = Add(zip, "shortcut", "az.exe");
            link.ExternalAttributes = 0xA000 << 16;
        }
        var package = Assert.Single(Inventory.Collect(root));
        Assert.Equal("cli:win-x64:lean", package.Identity);
        Assert.Equal(8, package.ExpandedBytes);
        Assert.Equal(2, package.Files.Count);
        Assert.Equal(new FileInfo(path).Length, package.DownloadBytes);
        Assert.Equal("Extensions/Compute", package.Files.Single(f => f.Path.EndsWith("a.dll")).Component);
    }

    [Fact]
    public void TarMeasuresRegularFilesWithoutFollowingLinks()
    {
        using (var file = File.Create(Path.Combine(root, "azcli-1.0-linux-musl-arm64.tar.gz")))
        using (var gzip = new GZipStream(file, CompressionMode.Compress))
        using (var tar = new TarWriter(gzip))
        {
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "./az") { DataStream = new MemoryStream([1, 2, 3]) });
            tar.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "./link") { LinkName = "az" });
            tar.WriteEntry(new PaxTarEntry(TarEntryType.HardLink, "./hardlink") { LinkName = "az" });
        }
        var package = Assert.Single(Inventory.Collect(root));
        Assert.Equal("cli:linux-musl-arm64:full", package.Identity);
        Assert.Equal(3, package.ExpandedBytes);
        Assert.Single(package.Files);
    }

    [Theory]
    [InlineData("Az.Compute", "powershell-module")]
    [InlineData("Microsoft.Azure.Azclips.Extensions.Compute", "cli-extension")]
    public void NugetIdentityComesFromNuspecNotVersionedFileName(string packageId, string kind)
    {
        using (var zip = ZipFile.Open(Path.Combine(root, "anything.2.0.nupkg"), ZipArchiveMode.Create))
        {
            Add(zip, "package.nuspec", $"<package><metadata><id>{packageId}</id><version>2.0</version></metadata></package>");
            Add(zip, "lib/Compute.dll", "1234");
        }
        var package = Assert.Single(Inventory.Collect(root));
        Assert.Equal($"nuget:{packageId.ToLowerInvariant()}", package.Identity);
        Assert.Equal("2.0", package.Version);
        Assert.Equal(kind, package.Kind);
    }

    [Theory]
    [InlineData("../outside.dll")]
    [InlineData("/outside.dll")]
    [InlineData("C:/outside.dll")]
    public void UnsafeArchivePathsAreRejectedWithoutExtraction(string entry)
    {
        using (var zip = ZipFile.Open(Path.Combine(root, "azcli-1.0-win-x64.zip"), ZipArchiveMode.Create))
            Add(zip, entry, "payload");
        Assert.Throws<InvalidDataException>(() => Inventory.Collect(root));
    }

    [Fact]
    public void ComparisonHandlesVersionChangesAddedRemovedAndZeroBaselines()
    {
        var baseline = Report("target", Package("same", "1.0", 0), Package("removed", "1.0", 3));
        var current = Report("merge", Package("same", "2.0", 5), Package("added", "1.0", 4));
        var markdown = Reports.Compare(baseline, current, "target");
        Assert.Contains("+5 (N/A)", markdown);
        Assert.Contains("added (added)", markdown);
        Assert.Contains("removed (removed)", markdown);
        Assert.Contains("target", markdown);
        Assert.Contains("merge", markdown);
    }

    [Fact]
    public void ComparisonRejectsSignedWrongCommitDuplicateAndIncompatibleReports()
    {
        var report = Report("target", Package("a", "1", 2));
        Assert.Throws<InvalidDataException>(() => Reports.Compare(report with { SigningState = "signed" }, report, "target"));
        Assert.Throws<InvalidDataException>(() => Reports.Compare(report, report, "other"));
        Assert.Throws<InvalidDataException>(() => Reports.Compare(report with { SchemaVersion = 2 }, report, "target"));
        Assert.Throws<InvalidDataException>(() => Report("target", Package("a", "1", 2), Package("a", "2", 3)).Validate());
        Assert.DoesNotContain("<script>", Reports.Escape("<script>|`x`\n"));
    }

    [Fact]
    public void CliCollectCompareAndSignedProvenancePreserveSourceIdentity()
    {
        var packages = Path.Combine(root, "packages");
        Directory.CreateDirectory(packages);
        using (var zip = ZipFile.Open(Path.Combine(packages, "azcli-lean-1.0-win-x64.zip"), ZipArchiveMode.Create))
            Add(zip, "az.exe", "abc");
        var baseline = Path.Combine(root, "baseline");
        var current = Path.Combine(root, "current");
        var signed = Path.Combine(root, "signed");
        RunTool("collect", "--root", packages, "--output", baseline, "--state", "unsigned", "--source-commit", "target");
        RunTool("collect", "--root", packages, "--output", current, "--state", "unsigned", "--source-commit", "merge");
        RunTool("compare", "--baseline", Path.Combine(baseline, "sizes.json"), "--current", Path.Combine(current, "sizes.json"),
            "--baseline-commit", "target", "--output", Path.Combine(root, "comparison"));
        Assert.Contains("0.00%", File.ReadAllText(Path.Combine(root, "comparison/summary.md")));
        RunTool("collect", "--root", packages, "--output", signed, "--state", "signed",
            "--unsigned-report", Path.Combine(baseline, "sizes.json"));
        var signedReport = Inventory.Read(Path.Combine(signed, "sizes.json"));
        Assert.Equal("target", signedReport.Source.Commit);
        Assert.NotNull(signedReport.SigningRun);
        Assert.Equal("unsigned", Inventory.Read(Path.Combine(baseline, "sizes.json")).SigningState);
        using var comparison = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "comparison/comparison.json")));
        Assert.Equal("target", comparison.RootElement.GetProperty("baseline").GetProperty("source").GetProperty("commit").GetString());
    }

    [Fact]
    public void SigningLegacyBuildRetainsKnownBuildIdentityWithoutInventingCommit()
    {
        var packages = Path.Combine(root, "legacy-packages");
        Directory.CreateDirectory(packages);
        using (var zip = ZipFile.Open(Path.Combine(packages, "azcli-1.0-win-arm64.zip"), ZipArchiveMode.Create))
            Add(zip, "az.exe", "abc");
        var provenance = Path.Combine(root, "signing-provenance.json");
        File.WriteAllText(provenance, """{"source":{"project":"public","pipeline":"beta","buildId":"123"}}""");
        var output = Path.Combine(root, "legacy-report");
        RunTool("collect", "--root", packages, "--output", output, "--state", "signed", "--provenance", provenance);
        var report = Inventory.Read(Path.Combine(output, "sizes.json"));
        Assert.Equal("123", report.Source.BuildId);
        Assert.Empty(report.Source.Commit);
        Assert.Empty(report.SdkVersion);
        Assert.Contains("unknown", File.ReadAllText(Path.Combine(output, "summary.md")));
    }

    [Fact]
    public void MergeCombinesNativeReportsButRejectsDifferentTargetCommits()
    {
        var inputs = Path.Combine(root, "inputs");
        Report("target", Package("a", "1", 3)).Write(Path.Combine(inputs, "a"), "");
        Report("target", Package("b", "1", 4)).Write(Path.Combine(inputs, "b"), "");
        var output = Path.Combine(root, "merged");
        RunTool("merge", "--root", inputs, "--output", output);
        Assert.Equal(2, Inventory.Read(Path.Combine(output, "sizes.json")).Packages.Count);
        Report("other", Package("b", "1", 4)).Write(Path.Combine(inputs, "b"), "");
        RunToolExpect(1, "merge", "--root", inputs, "--output", Path.Combine(root, "invalid"));
        Assert.False(File.Exists(Path.Combine(root, "invalid", "sizes.json")));
    }

    private static void RunTool(params string[] args) => RunToolExpect(0, args);

    private static void RunToolExpect(int exitCode, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(typeof(Inventory).Assembly.Location);
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Package-size fixture command did not finish.");
        }
        Assert.True(process.ExitCode == exitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
    }

    private static Inventory Report(string commit, params PackageMeasurement[] packages) =>
        new(1, Inventory.Definition, "unsigned", "10.0.404", new("public", "build", "42", commit, "main"), null, packages.ToList());

    private static PackageMeasurement Package(string id, string version, long size) =>
        new(id, "cli", version, "win-x64", "full", id, "hash", size, size, [new("az", size, "root")]);

    private static ZipArchiveEntry Add(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
        return entry;
    }
}

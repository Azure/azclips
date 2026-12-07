using System.Globalization;
using System.Text;

namespace Azclips.PackageSize;

public static class Reports
{
    public static string Escape(string value) => value.Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("|", "&#124;", StringComparison.Ordinal).Replace("`", "&#96;", StringComparison.Ordinal)
        .Replace("\r", "", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);

    private static string Bytes(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
    private static string Delta(long before, long after) =>
        $"{(after >= before ? "+" : "")}{Bytes(after - before)} ({(before == 0 ? "N/A" : ((after - before) * 100.0 / before).ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) + "%")})";

    private const string Semantics =
        "Expanded bytes sum regular-file contents at one archive layer; links are excluded. " +
        "Bundle expansion counts the contained compressed NuGet packages, not their installed contents. " +
        "Package and bundle rows overlap and must not be summed. Values are bytes, not filesystem allocation.\n";

    public static string Summary(Inventory report)
    {
        var text = new StringBuilder($"# Package sizes ({report.SigningState})\n\n");
        text.AppendLine($"Source commit: `{Escape(report.Source.Commit)}`; build: `{Escape(report.Source.BuildId)}`.\n");
        if (report.SigningRun is { } signing)
        {
            text.AppendLine($"Signing build: `{Escape(signing.BuildId)}`; unsigned source project: `{Escape(report.Source.Project)}`.\n");
            if (string.IsNullOrEmpty(report.Source.Commit))
                text.AppendLine("Original unsigned inventory predates size reporting or is unavailable; source commit and SDK pin are unknown. Source build linkage is retained from signing provenance.\n");
        }
        text.AppendLine("| Package | Download bytes | Expanded bytes | Files |");
        text.AppendLine("| --- | ---: | ---: | ---: |");
        foreach (var p in report.Packages)
            text.AppendLine($"| {Escape(p.Identity)} | {Bytes(p.DownloadBytes)} | {Bytes(p.ExpandedBytes)} | {p.Files.Count} |");
        return text.AppendLine().AppendLine(Semantics).ToString();
    }

    public static string Compare(Inventory baseline, Inventory current, string expectedBase)
    {
        baseline.Validate();
        current.Validate();
        if (baseline.SigningState != "unsigned" || current.SigningState != "unsigned")
            throw new InvalidDataException("PR comparisons require unsigned inventories.");
        if (baseline.Source.Commit != expectedBase)
            throw new InvalidDataException("Baseline does not match the exact target commit.");
        var before = baseline.Packages.ToDictionary(p => p.Identity, StringComparer.Ordinal);
        var after = current.Packages.ToDictionary(p => p.Identity, StringComparer.Ordinal);
        var text = new StringBuilder("# PR package-size changes (unsigned)\n\n");
        text.AppendLine($"Target: `{Escape(expectedBase)}`; PR validation: `{Escape(current.Source.Commit)}`.\n");
        text.AppendLine($"SDK pins: target `{Escape(baseline.SdkVersion)}`, PR `{Escape(current.SdkVersion)}`.\n");
        text.AppendLine("| Package | Target download | PR download | Download delta | Target expanded | PR expanded | Expanded delta |");
        text.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var id in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
        {
            before.TryGetValue(id, out var b);
            after.TryGetValue(id, out var c);
            if (b is null || c is null)
                text.AppendLine($"| {Escape(id)} ({(b is null ? "added" : "removed")}) | {(b is null ? "N/A" : Bytes(b.DownloadBytes))} | {(c is null ? "N/A" : Bytes(c.DownloadBytes))} | N/A | {(b is null ? "N/A" : Bytes(b.ExpandedBytes))} | {(c is null ? "N/A" : Bytes(c.ExpandedBytes))} | N/A |");
            else
                text.AppendLine($"| {Escape(id)} | {Bytes(b.DownloadBytes)} | {Bytes(c.DownloadBytes)} | {Delta(b.DownloadBytes, c.DownloadBytes)} | {Bytes(b.ExpandedBytes)} | {Bytes(c.ExpandedBytes)} | {Delta(b.ExpandedBytes, c.ExpandedBytes)} |");
        }
        text.AppendLine().AppendLine("## Largest expanded component changes\n");
        var changes = before.Keys.Intersect(after.Keys).SelectMany(id =>
        {
            var b = before[id].Files.GroupBy(f => f.Component).ToDictionary(g => g.Key, g => g.Sum(f => f.Bytes));
            var c = after[id].Files.GroupBy(f => f.Component).ToDictionary(g => g.Key, g => g.Sum(f => f.Bytes));
            return b.Keys.Union(c.Keys).Select(component => (Package: id, Component: component,
                Delta: c.GetValueOrDefault(component) - b.GetValueOrDefault(component)));
        }).Where(x => x.Delta != 0).OrderByDescending(x => Math.Abs(x.Delta)).Take(20);
        foreach (var change in changes)
            text.AppendLine($"- {Escape(change.Package)} / {Escape(change.Component)}: {(change.Delta > 0 ? "+" : "")}{Bytes(change.Delta)} bytes");
        return text.AppendLine().AppendLine(Semantics).ToString();
    }
}

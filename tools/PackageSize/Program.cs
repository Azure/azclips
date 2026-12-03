using System.Text.Json;
using System.Xml;
using Azclips.PackageSize;

try
{
    if (args.Length < 1 || (args.Length - 1) % 2 != 0)
        throw new ArgumentException("Usage: PackageSize collect|merge|compare --option value ...");
    var options = new Dictionary<string, string>(StringComparer.Ordinal);
    for (var i = 1; i < args.Length; i += 2)
        options.Add(args[i], args[i + 1]);
    string Required(string name) => options.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
        ? value : throw new ArgumentException($"Missing {name}.");
    string Env(string name) => Environment.GetEnvironmentVariable(name) ?? "";
    var identity = new BuildIdentity(Env("SYSTEM_TEAMPROJECT"), Env("BUILD_DEFINITIONNAME"), Env("BUILD_BUILDID"),
        options.GetValueOrDefault("--source-commit", Env("BUILD_SOURCEVERSION")), Env("BUILD_SOURCEBRANCH"), Env("BUILD_REPOSITORY_URI"));
    var output = Required("--output");

    switch (args[0])
    {
        case "collect":
            {
                var state = Required("--state");
                var source = identity;
                var sdk = options.GetValueOrDefault("--sdk-version", "");
                if (state == "signed")
                {
                    if (options.TryGetValue("--unsigned-report", out var unsignedPath))
                    {
                        var unsigned = Inventory.Read(unsignedPath);
                        if (unsigned.SigningState != "unsigned")
                            throw new InvalidDataException("Signing provenance requires an unsigned report.");
                        source = unsigned.Source;
                        sdk = unsigned.SdkVersion;
                    }
                    else
                    {
                        using var provenance = JsonDocument.Parse(File.ReadAllText(Required("--provenance")));
                        var original = provenance.RootElement.GetProperty("source");
                        source = new(original.GetProperty("project").GetString() ?? "",
                            original.GetProperty("pipeline").GetString() ?? "",
                            original.GetProperty("buildId").GetString() ?? "", "", "", identity.Repository);
                        sdk = "";
                    }
                }
                var report = new Inventory(Inventory.CurrentSchema, Inventory.Definition, state, sdk,
                    source, state == "signed" ? identity : null, Inventory.Collect(Required("--root")));
                report.Write(output, Reports.Summary(report));
                break;
            }
        case "merge":
            {
                var reports = Directory.GetFiles(Required("--root"), "sizes.json", SearchOption.AllDirectories)
                    .Order(StringComparer.Ordinal).Select(Inventory.Read).ToList();
                if (reports.Count == 0)
                    throw new InvalidDataException("No baseline inventories found.");
                var first = reports[0];
                if (reports.Any(r => r.SigningState != "unsigned" || r.Source.Commit != first.Source.Commit || r.SdkVersion != first.SdkVersion))
                    throw new InvalidDataException("Cannot merge different baseline sources or signing states.");
                var merged = first with { Packages = reports.SelectMany(r => r.Packages).OrderBy(p => p.Identity, StringComparer.Ordinal).ToList() };
                merged.Write(output, Reports.Summary(merged));
                break;
            }
        case "compare":
            {
                var baseline = Inventory.Read(Required("--baseline"));
                var current = Inventory.Read(Required("--current"));
                var markdown = Reports.Compare(baseline, current, Required("--baseline-commit"));
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, "summary.md"), markdown);
                File.WriteAllText(Path.Combine(output, "comparison.json"), JsonSerializer.Serialize(new
                {
                    schemaVersion = Inventory.CurrentSchema,
                    baseline,
                    current
                }, Inventory.JsonOptions));
                break;
            }
        default:
            throw new ArgumentException($"Unknown command: {args[0]}");
    }
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or InvalidOperationException or JsonException or XmlException)
{
    Console.Error.WriteLine($"Package-size reporting failed: {error.Message}");
    return 1;
}

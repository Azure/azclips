// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using System.Web;

namespace Benchmark.Stubs;

internal sealed class BenchmarkFixture
{
    private const string ApiVersion = "api-version";
    private const string Providers = "/providers";
    private const string Subscriptions = "/subscriptions/";

    private readonly IReadOnlyDictionary<string, string> _bodies;

    private BenchmarkFixture(string filePath, IReadOnlyDictionary<string, string> bodies)
    {
        FilePath = filePath;
        _bodies = bodies;
    }

    public string FilePath { get; }

    public static BenchmarkFixture ForBenchmark(string extension, string benchmarkName) =>
        Load(extension, benchmarkName[(benchmarkName.LastIndexOf('.') + 1)..]);

    public static BenchmarkFixture Load(string extension, string method)
    {
        var filePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", ToCamelCase(extension), ToCamelCase(method) + ".json");
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"No benchmark fixture for '{extension}.{method}'.", filePath);
        }

        return Parse(filePath, File.ReadAllText(filePath));
    }

    internal static BenchmarkFixture Parse(string filePath, string json)
    {
        using var document = JsonDocument.Parse(json);
        var bodies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            var key = NormalizeKey(entry.Name, filePath);
            var body = entry.Value.ValueKind == JsonValueKind.Null ? string.Empty : entry.Value.GetRawText();
            if (!bodies.TryAdd(key, body))
            {
                throw new InvalidDataException($"Fixture '{filePath}' has duplicate key '{key}'.");
            }
        }

        return new BenchmarkFixture(filePath, bodies);
    }

    public bool TryGetBody(HttpRequestMessage request, out string body) =>
        _bodies.TryGetValue(KeyFor(request), out body!);

    public static string KeyFor(HttpRequestMessage request) =>
        Normalize(request.Method.Method, request.RequestUri!.AbsolutePath, request.RequestUri.Query);

    private static string NormalizeKey(string key, string filePath)
    {
        var separator = key.IndexOf(' ');
        if (separator <= 0)
        {
            throw new InvalidDataException($"Fixture key '{key}' in '{filePath}' must be 'METHOD /path[?query]'.");
        }

        var target = key[(separator + 1)..];
        var queryStart = target.IndexOf('?');
        return queryStart < 0
            ? Normalize(key[..separator], target, string.Empty)
            : Normalize(key[..separator], target[..queryStart], target[queryStart..]);
    }

    private static string Normalize(string method, string path, string query)
    {
        var parameters = HttpUtility.ParseQueryString(query);
        var normalizedQuery = string.Join('&', parameters.AllKeys
            .Where(name => name is null || !name.Equals(ApiVersion, StringComparison.OrdinalIgnoreCase))
            .SelectMany(name => (parameters.GetValues(name) ?? []).Select(value =>
                name is null ? EscapeQueryPart(value) : $"{EscapeQueryPart(name)}={EscapeQueryPart(value)}"))
            .Order(StringComparer.Ordinal));

        var key = $"{method.ToUpperInvariant()} {ShortenArmPath(path.TrimEnd('/'))}";
        return normalizedQuery.Length == 0 ? key : $"{key}?{normalizedQuery}";
    }

    private static string EscapeQueryPart(string part) =>
        part.Replace("%", "%25").Replace("&", "%26").Replace("=", "%3D");

    private static string ShortenArmPath(string path)
    {
        var providers = path.IndexOf(Providers + "/", StringComparison.OrdinalIgnoreCase);
        if (providers >= 0)
        {
            return path[(providers + Providers.Length)..];
        }

        if (!path.StartsWith(Subscriptions, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        var scopeEnd = path.IndexOf('/', Subscriptions.Length);
        return scopeEnd < 0 ? string.Empty : path[scopeEnd..];
    }

    private static string ToCamelCase(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Core.Abstractions;

namespace Microsoft.Azure.Azclips.Extensions.ManagedServiceIdentity.Customization;

internal static class IdentityCliArgumentParser
{
    internal static Dictionary<string, string>? ParseTags(string[]? tags) => ParseDictionary(tags);

    //TODO: consider handling model dictionary property types in the core argument parser once more scenarios are identified.
    //for now, this is a simple helper to handle the model dictionary property type for the Identity extension.
    internal static Dictionary<string, string>? ParseDictionary(string[]? dictionary)
    {
        if (dictionary is null || dictionary.Length == 0)
            return null;

        string raw = string.Join(' ', dictionary).Trim();
        if (raw.StartsWith('{'))
        {
            var parsedJson = JsonSerializer.Deserialize<Dictionary<string, string>>(raw);
            if (parsedJson is not null && parsedJson.Keys.Any(string.IsNullOrWhiteSpace))
            {
                throw AzclipsErrorException.InvalidInput("Invalid dictionary entry. Keys cannot be empty.");
            }

            return parsedJson;
        }

        var parsed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string entry in dictionary)
        {
            int separator = entry.IndexOf('=');
            if (separator < 0)
            {
                throw AzclipsErrorException.InvalidInput($"Invalid dictionary entry '{entry}'. Expected KEY=VALUE format.");
            }

            string key = entry[..separator].Trim();
            if (string.IsNullOrWhiteSpace(key))
            {
                throw AzclipsErrorException.InvalidInput($"Invalid dictionary entry '{entry}'. Keys cannot be empty.");
            }

            parsed[key] = entry[(separator + 1)..];
        }

        return parsed;
    }

    /// <summary>
    /// Parses resource restrictions
    /// example pattern is {"providers":["Microsoft.Compute"]}
    /// </summary>
    /// <param name="resourceRestriction"></param>
    /// <returns></returns>
    internal static List<string> ParseResourceRestrictionProviders(string[]? resourceRestriction)
    {
        if (resourceRestriction is null || resourceRestriction.Length == 0)
            return [];

        string raw = string.Join(' ', resourceRestriction).Trim();
        if (raw.StartsWith('{'))
        {
            List<string> fromJson = ParseResourceRestrictionJson(raw);
            ResourceRestrictionValidator.Validate(fromJson);
            return fromJson;
        }

        var parsed = new List<string>();
        foreach (var value in resourceRestriction)
        {
            parsed.AddRange(value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        ResourceRestrictionValidator.Validate(parsed);
        return parsed;
    }

    private static List<string> ParseResourceRestrictionJson(string raw)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(raw);
            if (!document.RootElement.TryGetProperty("providers", out JsonElement providers)
                || providers.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return [.. providers.EnumerateArray()
                .Select(provider => provider.GetString())
                .Where(provider => !string.IsNullOrWhiteSpace(provider))
                .Select(provider => provider!)];
        }
        catch (JsonException)
        {
            throw AzclipsErrorException.InvalidInput(
                $"Invalid resource restriction '{raw}'. Expected JSON such as '{{\"providers\":[\"Microsoft.Compute\"]}}' or a comma-separated list such as 'Microsoft.Compute,Microsoft.Web'.");
        }
    }
}

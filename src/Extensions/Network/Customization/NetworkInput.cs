// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>Reads the text input that the create commands share.</summary>
internal static class NetworkInput
{
    /// <summary>The <c>extendedLocation.type</c> to send with every edge zone name.</summary>
    internal const string EdgeZoneType = "EdgeZone";

    /// <summary>The name of an IPAM pool in error messages.</summary>
    internal const string IpamPool = "IPAM pool";

    /// <summary>
    /// Returns the values in the same order without blank ones, or null when nothing is left.
    /// Null means "not given": do not assign it to a nested property, because that sends an empty object.
    /// </summary>
    internal static List<string>? Values(IEnumerable<string>? values)
    {
        List<string> given = values?.Where(value => !string.IsNullOrWhiteSpace(value)).ToList() ?? [];
        return given.Count == 0 ? null : given;
    }

    /// <summary>
    /// Changes <c>KEY[=VALUE]</c> texts to a tag map, or null when there are none. Spaces around a key
    /// or a value are removed. A key without a value gets an empty value. Keys are case-sensitive, and
    /// the last value of a repeated key wins.
    /// </summary>
    /// <exception cref="InvalidInputException">A tag has no key.</exception>
    internal static Dictionary<string, string>? ParseTags(IEnumerable<string>? tags)
    {
        if (Values(tags) is not { } given)
        {
            return null;
        }

        Dictionary<string, string> parsed = new(StringComparer.Ordinal);
        foreach (string tag in given)
        {
            int separator = tag.IndexOf('=');
            string key = (separator < 0 ? tag : tag[..separator]).Trim();
            if (key.Length == 0)
            {
                throw AzclipsErrorException.InvalidInput(
                    $"Invalid tag '{tag}'. The key is empty. Expected KEY[=VALUE].");
            }

            parsed[key] = separator < 0 ? string.Empty : tag[(separator + 1)..].Trim();
        }

        return parsed;
    }

    /// <summary>
    /// Splits one text at the first <c>=</c> and removes the spaces around both parts. The value can be empty.
    /// </summary>
    /// <param name="text">The text to split.</param>
    /// <param name="option">
    /// The input to name in the error. Use an option name only when one client can reach the error.
    /// </param>
    /// <param name="format">The format to show in the error, for example <c>TYPE=VALUE</c>.</param>
    /// <exception cref="InvalidInputException">The <c>=</c> is missing or the key is empty.</exception>
    internal static (string Key, string Value) SplitKeyValue(string text, string option, string format = "KEY=VALUE")
    {
        int separator = text.IndexOf('=');
        if (separator < 0 || string.IsNullOrWhiteSpace(text[..separator]))
        {
            throw AzclipsErrorException.InvalidInput($"Invalid value '{text}' in {option}. Expected {format}.");
        }

        return (text[..separator].Trim(), text[(separator + 1)..].Trim());
    }

    /// <summary>
    /// Returns the form to compare option keys with: lower case, no hyphens or underscores.
    /// <c>address-prefix</c>, <c>address_prefix</c> and <c>AddressPrefix</c> all give <c>addressprefix</c>.
    /// </summary>
    internal static string NormalizeKey(string key)
        => key.Trim().Replace("-", string.Empty).Replace("_", string.Empty).ToLowerInvariant();

    /// <summary>Creates the error for a key that an option does not support. The caller throws it.</summary>
    internal static InvalidInputException UnknownKey(string key, string option, IEnumerable<string> supportedKeys)
        => AzclipsErrorException.InvalidInput(
            $"Unknown key '{key}' in {option}. Supported keys: {string.Join(", ", supportedKeys)}.");
}

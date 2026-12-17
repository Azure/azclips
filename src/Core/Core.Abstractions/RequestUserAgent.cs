// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Abstractions;

/// <summary>
/// Applies the host User-Agent to Azure requests.
/// </summary>
public static class RequestUserAgent
{
    private const string UserAgentHeaderName = "User-Agent";

    /// <summary>
    /// Adds <paramref name="userAgent"/> to <paramref name="request"/> unless it is already present.
    /// </summary>
    public static void EnsureUserAgent(HttpRequestMessage request, string? userAgent)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (userAgent is null || ContainsUserAgent(request, userAgent))
        {
            return;
        }

        if (!request.Headers.TryAddWithoutValidation(UserAgentHeaderName, userAgent))
        {
            System.Diagnostics.Debug.WriteLine("Could not add the User-Agent header.");
        }
    }

    private static bool ContainsUserAgent(HttpRequestMessage request, string userAgent)
    {
        if (!request.Headers.TryGetValues(UserAgentHeaderName, out var values))
        {
            return false;
        }

        // Keep comments as separators without matching product names inside them.
        var header = string.Join(" ", values.Select(value => value.StartsWith('(') ? "()" : value));
        return $" {header} ".Contains($" {userAgent} ", StringComparison.Ordinal);
    }
}

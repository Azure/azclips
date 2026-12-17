// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Abstractions;

/// <summary>
/// Formats and applies the host User-Agent sent with Azure requests.
/// </summary>
public static class RequestUserAgent
{
    public const string PreviewProduct = "azclips/public-preview";
    public const string CliProductName = "AZURECLI";
    public const string PowerShellProductName = "AzurePowershell";

    /// <summary>Formats the User-Agent the Azure CLI host sends.</summary>
    public static string ForCli(string version) => Format(CliProductName, version);

    /// <summary>Formats the User-Agent the Azure PowerShell host sends.</summary>
    public static string ForPowerShell(string version) => Format(PowerShellProductName, version);

    /// <summary>
    /// Adds <paramref name="userAgent"/> to <paramref name="request"/> unless it is already present.
    /// </summary>
    /// <remarks>
    /// Temporary workaround: <c>SubscriptionService</c> calls this because subscription discovery
    /// sends requests outside the HTTP pipeline, which normally applies the User-Agent through
    /// <c>UserAgentHandler</c>. Do not call it from new code; send requests through the HTTP pipeline
    /// instead. Remove this public entry point once subscription discovery uses the pipeline.
    /// </remarks>
    public static void EnsureUserAgent(HttpRequestMessage request, string? userAgent)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (userAgent is null || ContainsUserAgent(request, userAgent))
        {
            return;
        }

        if (!request.Headers.UserAgent.TryParseAdd(userAgent) &&
            !request.Headers.TryAddWithoutValidation("User-Agent", userAgent))
        {
            System.Diagnostics.Debug.WriteLine("Could not add the User-Agent header.");
        }
    }

    private static string Format(string productName, string version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return $"{productName}/{version} {PreviewProduct}";
    }

    private static bool ContainsUserAgent(HttpRequestMessage request, string userAgent)
    {
        if (!request.Headers.TryGetValues("User-Agent", out var values))
        {
            return false;
        }

        string? previousValue = null;
        foreach (var value in values)
        {
            // An unparsed User-Agent is stored as one complete entry.
            if (value == userAgent)
            {
                return true;
            }

            // Parsed products are separate entries: host product followed by preview marker.
            if (value == PreviewProduct && $"{previousValue} {value}" == userAgent)
            {
                return true;
            }

            previousValue = value;
        }

        return false;
    }
}

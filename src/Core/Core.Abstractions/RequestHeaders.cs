// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Abstractions;

public static class RequestHeaders
{
    public const string ClientRequestIdHeaderName = "x-ms-client-request-id";
    private const string PreviewProduct = "azclips/public-preview";

    public static void EnsureHeaders(HttpRequestMessage request, string? userAgent)
    {
        EnsureClientRequestId(request);
        EnsureUserAgent(request, userAgent);
    }

    public static void EnsureClientRequestId(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Headers.Contains(ClientRequestIdHeaderName))
        {
            request.Headers.TryAddWithoutValidation(ClientRequestIdHeaderName, Guid.NewGuid().ToString());
        }
    }

    public static string? CreateUserAgent(ClientMetadata clientMetadata, IProductVersionProvider versionProvider) =>
        clientMetadata.ClientType switch
        {
            ClientType.CLI => $"AZURECLI/{versionProvider.ProductVersion} {PreviewProduct}",
            ClientType.PowerShell => $"AzurePowershell/{versionProvider.ProductVersion} {PreviewProduct}",
            _ => null
        };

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

    private static bool ContainsUserAgent(HttpRequestMessage request, string userAgent)
    {
        if (!request.Headers.TryGetValues("User-Agent", out var values))
        {
            return false;
        }

        // Parsed products are separate entries; the unvalidated fallback is one raw entry.
        string? previous = null;
        foreach (var value in values)
        {
            if (value == userAgent || (value == PreviewProduct && $"{previous} {value}" == userAgent))
            {
                return true;
            }

            previous = value;
        }

        return false;
    }
}

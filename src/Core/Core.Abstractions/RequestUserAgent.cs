// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Abstractions;

/// <summary>Ensures the host's complete User-Agent is present on outgoing requests.</summary>
public sealed class RequestUserAgent
{
    private const string PreviewProduct = "azclips/public-preview";
    private readonly string? _userAgent;

    public RequestUserAgent(ClientMetadata clientMetadata, IProductVersionProvider versionProvider)
    {
        _userAgent = clientMetadata.ClientType switch
        {
            ClientType.CLI => $"AZURECLI/{versionProvider.ProductVersion} {PreviewProduct}",
            ClientType.PowerShell => $"AzurePowershell/{versionProvider.ProductVersion} {PreviewProduct}",
            _ => null
        };
    }

    public void EnsureUserAgent(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_userAgent is null || ContainsUserAgent(request, _userAgent))
        {
            return;
        }

        if (!request.Headers.UserAgent.TryParseAdd(_userAgent) &&
            !request.Headers.TryAddWithoutValidation("User-Agent", _userAgent))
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

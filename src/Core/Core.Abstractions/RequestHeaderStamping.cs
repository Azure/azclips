// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Abstractions;

public static class RequestHeaderStamping
{
    public const string ClientRequestIdHeaderName = "x-ms-client-request-id";
    public const string PreviewProduct = "azclips/public-preview";

    public static void EnsureClientRequestId(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Headers.Contains(ClientRequestIdHeaderName))
        {
            request.Headers.TryAddWithoutValidation(ClientRequestIdHeaderName, Guid.NewGuid().ToString());
        }
    }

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

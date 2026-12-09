using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;
using GetEventData = System.Func<object>;

namespace Core.Authentication;

/// <summary>Lists subscriptions with the supplied ARM token, outside the normal auth pipeline.</summary>
public class SubscriptionService(HttpClient httpClient, ILoggingService logger, IUserAgentHandler userAgentHandler) : ISubscriptionService
{
    private const string ArmBaseUrl = "https://management.azure.com";
    private const string ApiVersion = "2022-12-01";

    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public async Task<IReadOnlyList<SubscriptionInfo>> ListSubscriptionsAsync(string accessToken, CancellationToken cancellationToken = default)
    {
        var results = new List<SubscriptionInfo>();
        var seenLinks = new HashSet<string>(StringComparer.Ordinal);
        string? uri = $"{ArmBaseUrl}/subscriptions?api-version={ApiVersion}";

        while (!string.IsNullOrEmpty(uri))
        {
            using var request = ConstructRequest(HttpMethod.Get, accessToken, uri);

            using var response = await SendWithUserAgentAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            SubscriptionListResult? page = JsonSerializer.Deserialize<SubscriptionListResult>(body, s_jsonOptions);

            if (page?.Value != null)
            {
                foreach (var s in page.Value)
                {
                    if (!string.IsNullOrEmpty(s.SubscriptionId))
                    {
                        results.Add(new SubscriptionInfo(s.SubscriptionId, s.DisplayName ?? string.Empty, s.State ?? string.Empty));
                    }
                }
            }

            uri = page?.NextLink;
            // stop if nextLink loops
            if (!string.IsNullOrEmpty(uri) && !seenLinks.Add(uri))
            {
                logger.Debug($"[{nameof(SubscriptionService)}] Cyclic nextLink detected; stopping pagination.");
                break;
            }
        }

        return results;
    }

    public async Task<string?> ResolveSubscriptionTenantAsync(string accessToken, string? subscriptionId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(subscriptionId))
        {
            return null;
        }

        var uri = $"{ArmBaseUrl}/subscriptions/{subscriptionId}?api-version={ApiVersion}";
        using var request = ConstructRequest(HttpMethod.Get, accessToken, uri);

        using var response = await SendWithUserAgentAsync(request, cancellationToken);

        // A subscription homed in a different tenant than the token yields a 401/403 challenge whose
        // WWW-Authenticate header advertises the subscription's real tenant via authorization_uri.
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            var tenantFromChallenge = ExtractTenantFromChallenge(response);
            if (!string.IsNullOrEmpty(tenantFromChallenge))
            {
                logger.Debug($"[{nameof(SubscriptionService)}] Resolved tenant '{tenantFromChallenge}' for subscription '{subscriptionId}' from the authentication challenge.");
                return tenantFromChallenge;
            }

            logger.Debug($"[{nameof(SubscriptionService)}] Subscription '{subscriptionId}' returned {(int)response.StatusCode} without a usable tenant challenge.");
        }

        // Any non-success status that wasn't a usable cross-tenant challenge is a genuine lookup
        // failure. Throw (rather than returning null) so the caller can distinguish "could not
        // determine the owning tenant" from a definitive "the signed-in tenant owns it" and warn
        // accordingly instead of silently persisting an unverified tenant.
        response.EnsureSuccessStatusCode();

        // The token already has access, so the subscription payload carries the owning tenant.
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var subscription = JsonSerializer.Deserialize<SubscriptionEntry>(body, s_jsonOptions);
        return string.IsNullOrEmpty(subscription?.TenantId) ? null : subscription.TenantId;
    }

    /// <summary>Extracts the tenant id from an ARM authentication challenge's authorization_uri, if present.</summary>
    private static string? ExtractTenantFromChallenge(HttpResponseMessage response)
    {
        foreach (var header in response.Headers.WwwAuthenticate)
        {
            var parameter = header.Parameter;
            if (string.IsNullOrEmpty(parameter))
            {
                continue;
            }

            // e.g. Bearer authorization_uri="https://login.microsoftonline.com/<tenant>", error="invalid_token"
            var match = Regex.Match(parameter, "authorization_uri=\"?([^\",]+)\"?", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                continue;
            }

            if (Uri.TryCreate(match.Groups[1].Value.Trim(), UriKind.Absolute, out var authUri))
            {
                var tenant = authUri.Segments.LastOrDefault()?.Trim('/');
                if (Guid.TryParse(tenant, out _))
                {
                    return tenant;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Gets the subscription information for the specified subscription ID using the provided access token.
    /// </summary>
    /// <returns></returns>
    /// <exception cref="HttpRequestException">When the HTTP request to the Azure Management API fails, e.g. 404.</exception>
    /// <exception cref="ArgumentException"></exception>
    /// <exception cref="InvalidOperationException"></exception>
    public async Task<SubscriptionInfo> GetSubscriptionByIdAsync(string accessToken, string subscriptionId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(subscriptionId))
        {
            throw new ArgumentException("Subscription ID cannot be null or empty.", nameof(subscriptionId));
        }

        var uri = $"https://management.azure.com/subscriptions/{subscriptionId}?api-version={ApiVersion}";
        using var request = ConstructRequest(HttpMethod.Get, accessToken, uri);

        using var response = await SendWithUserAgentAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var subscription = JsonSerializer.Deserialize<SubscriptionEntry>(body, s_jsonOptions);
        if (subscription == null)
        {
            throw new InvalidOperationException("Failed to deserialize subscription.");
        }

        return new SubscriptionInfo(
            subscription.SubscriptionId ?? throw new InvalidOperationException("Subscription ID is missing."),
            subscription.DisplayName ?? "",
            subscription.State ?? "");
    }

    private static HttpRequestMessage ConstructRequest(HttpMethod method, string accessToken, string uri)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        RequestCorrelation.EnsureClientRequestId(request);
        return request;
    }

    /// <summary>
    /// Sends through the registered <see cref="IUserAgentHandler"/> step so subscription discovery
    /// carries the same CLI/PowerShell user-agent marker as the normal command pipeline. There is
    /// no session event bus in this path, and the user-agent step does not publish events, so the
    /// callback is a no-op publisher.
    /// </summary>
    private Task<HttpResponseMessage> SendWithUserAgentAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        userAgentHandler.SendAsync(request, NullEventPublisher.Instance, new HttpClientSend(httpClient, cancellationToken));

    /// <summary>Terminal step that forwards the request to the injected <see cref="HttpClient"/>.</summary>
    private sealed class HttpClientSend(HttpClient httpClient, CancellationToken cancellationToken) : ISendAsync
    {
        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, IEventPublisher callback) =>
            httpClient.SendAsync(request, cancellationToken);
    }

    /// <summary>No-op <see cref="IEventPublisher"/> for sends that happen outside a session.</summary>
    private sealed class NullEventPublisher : IEventPublisher
    {
        public static readonly NullEventPublisher Instance = new();

        public CancellationToken Token => CancellationToken.None;
        public Action Cancel => () => { };

        public Task Publish(string id, CancellationToken token, GetEventData createMessage) => Task.CompletedTask;
        public Task Publish(string id, CancellationToken token) => Task.CompletedTask;
        public Task Publish(string id, CancellationToken token, string messageText) => Task.CompletedTask;
        public Task Publish(string id, CancellationToken token, string messageText, HttpRequestMessage request) => Task.CompletedTask;
        public Task Publish(string id, CancellationToken token, string messageText, HttpResponseMessage response) => Task.CompletedTask;
        public Task Publish(string id, CancellationToken token, string messageText, double magnitude) => Task.CompletedTask;
        public Task Publish(string id, CancellationToken token, string messageText, double magnitude, HttpRequestMessage request) => Task.CompletedTask;
        public Task Publish(string id, CancellationToken token, string messageText, double magnitude, HttpResponseMessage response) => Task.CompletedTask;
        public Task Publish(string id, CancellationToken token, HttpRequestMessage request) => Task.CompletedTask;
        public Task Publish(string id, CancellationToken token, HttpRequestMessage request, HttpResponseMessage response) => Task.CompletedTask;
        public Task Publish(string id, CancellationToken token, HttpResponseMessage response) => Task.CompletedTask;
        public Task Publish(string id, CancellationToken token, EventData message) => Task.CompletedTask;
        public Task Publish(string id, GetEventData createMessage) => Task.CompletedTask;
        public Task Publish(string id) => Task.CompletedTask;
        public Task Publish(string id, string messageText) => Task.CompletedTask;
        public Task Publish(string id, string messageText, HttpRequestMessage request) => Task.CompletedTask;
        public Task Publish(string id, string messageText, HttpResponseMessage response) => Task.CompletedTask;
        public Task Publish(string id, string messageText, double magnitude) => Task.CompletedTask;
        public Task Publish(string id, string messageText, double magnitude, HttpRequestMessage request) => Task.CompletedTask;
        public Task Publish(string id, string messageText, double magnitude, HttpResponseMessage response) => Task.CompletedTask;
        public Task Publish(string id, HttpRequestMessage request) => Task.CompletedTask;
        public Task Publish(string id, HttpRequestMessage request, HttpResponseMessage response) => Task.CompletedTask;
        public Task Publish(string id, HttpResponseMessage response) => Task.CompletedTask;
        public Task Publish(string id, EventData message) => Task.CompletedTask;
        public Task Publish(string id, Uri uri) => Task.CompletedTask;
    }

    private sealed class SubscriptionListResult
    {
        [JsonPropertyName("value")]
        public SubscriptionEntry[]? Value { get; set; }

        [JsonPropertyName("nextLink")]
        public string? NextLink { get; set; }
    }

    private sealed class SubscriptionEntry
    {
        [JsonPropertyName("subscriptionId")]
        public string? SubscriptionId { get; set; }

        [JsonPropertyName("displayName")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("state")]
        public string? State { get; set; }

        [JsonPropertyName("tenantId")]
        public string? TenantId { get; set; }
    }
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Identity.Client;

namespace Tests.Common.Stubs;

/// <summary>
/// Answers MSAL's Entra ID requests in-process, so a login runs the real MSAL and our own auth code
/// with no network. Handed to MSAL through <c>MsalClientOptions.HttpClientFactory</c>, the seam MSAL
/// exposes for replacing its transport.
/// </summary>
/// <remarks>
/// Covers the client credentials (service principal secret), device code, authorization code
/// (browser) and refresh token grants. Anything else throws, so a benchmark can never silently time
/// a real Entra ID call.
/// </remarks>
public sealed class FakeEntraHttpClientFactory : IMsalHttpClientFactory, IDisposable
{
    public const string AuthorityHost = "login.microsoftonline.com";
    public const string AppAccessToken = "fake-entra-app-access-token";
    public const string UserAccessToken = "fake-entra-user-access-token";

    /// <summary>Poll interval MSAL is told to use for device code. A test asserts MSAL does not wait it out.</summary>
    public const int DeviceCodeIntervalSeconds = 5;

    private readonly HttpClient _client;
    private readonly ConcurrentQueue<FakeEntraRequest> _requests = new();

    public FakeEntraHttpClientFactory(FakeEntraIdentity? identity = null)
    {
        Identity = identity ?? FakeEntraIdentity.Default;
        _client = new HttpClient(new Handler(this));
    }

    public FakeEntraIdentity Identity { get; }

    /// <summary>Every request MSAL made, in order, so a benchmark can check what was exercised.</summary>
    public IReadOnlyList<FakeEntraRequest> Requests => [.. _requests];

    public HttpClient GetHttpClient() => _client;

    public void Dispose() => _client.Dispose();

    private sealed class Handler(FakeEntraHttpClientFactory owner) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri
                ?? throw new InvalidOperationException("MSAL sent a request without a URI.");
            var form = request.Content is null
                ? new Dictionary<string, string>()
                : ParseForm(await request.Content.ReadAsStringAsync(cancellationToken));
            form.TryGetValue("grant_type", out var grantType);
            owner._requests.Enqueue(new FakeEntraRequest(request.Method.Method, uri.AbsolutePath, grantType));

            if (!string.Equals(uri.Host, AuthorityHost, StringComparison.OrdinalIgnoreCase))
                throw Unexpected(request);

            var path = uri.AbsolutePath;
            var tenant = path.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "common";

            if (request.Method == HttpMethod.Get && path.EndsWith("/discovery/instance", StringComparison.Ordinal))
                return Json(InstanceDiscovery(tenant));

            if (request.Method == HttpMethod.Get && path.EndsWith("/.well-known/openid-configuration", StringComparison.Ordinal))
                return Json(OpenIdConfiguration(tenant));

            if (request.Method == HttpMethod.Post && path.EndsWith("/oauth2/v2.0/devicecode", StringComparison.Ordinal))
                return Json(DeviceCode());

            if (request.Method == HttpMethod.Post && path.EndsWith("/oauth2/v2.0/token", StringComparison.Ordinal))
            {
                return grantType switch
                {
                    "client_credentials" => Json(AppToken()),
                    "device_code" or "authorization_code" or "refresh_token" => Json(UserToken(form)),
                    _ => throw Unexpected(request),
                };
            }

            throw Unexpected(request);
        }

        private static Dictionary<string, object> InstanceDiscovery(string tenant) => new()
        {
            ["tenant_discovery_endpoint"] = $"https://{AuthorityHost}/{tenant}/v2.0/.well-known/openid-configuration",
            ["api-version"] = "1.1",
            ["metadata"] = new[]
            {
                new Dictionary<string, object>
                {
                    ["preferred_network"] = AuthorityHost,
                    ["preferred_cache"] = "login.windows.net",
                    ["aliases"] = new[] { AuthorityHost, "login.windows.net", "login.microsoft.com", "sts.windows.net" },
                },
            },
        };

        private static Dictionary<string, object> OpenIdConfiguration(string tenant) => new()
        {
            ["authorization_endpoint"] = $"https://{AuthorityHost}/{tenant}/oauth2/v2.0/authorize",
            ["token_endpoint"] = $"https://{AuthorityHost}/{tenant}/oauth2/v2.0/token",
            ["device_authorization_endpoint"] = $"https://{AuthorityHost}/{tenant}/oauth2/v2.0/devicecode",
            ["issuer"] = $"https://{AuthorityHost}/{tenant}/v2.0",
        };

        private static Dictionary<string, object> DeviceCode() => new()
        {
            ["user_code"] = "BENCH000",
            ["device_code"] = "fake-device-code",
            ["verification_uri"] = "https://microsoft.com/devicelogin",
            ["expires_in"] = 900,
            ["interval"] = DeviceCodeIntervalSeconds,
            ["message"] = "Benchmark device code: no action needed.",
        };

        private static Dictionary<string, object> AppToken() => new()
        {
            ["token_type"] = "Bearer",
            ["expires_in"] = 3599,
            ["ext_expires_in"] = 3599,
            ["access_token"] = AppAccessToken,
        };

        /// <summary>
        /// A user token MSAL can turn into a cached account: it needs an id_token for the username
        /// and tenant, and client_info for the home account id.
        /// </summary>
        private Dictionary<string, object> UserToken(IReadOnlyDictionary<string, string> form)
        {
            var identity = owner.Identity;
            var clientId = form.GetValueOrDefault("client_id", "00000000-0000-0000-0000-000000000000");
            string[] reserved = ["openid", "profile", "offline_access"];
            var scopes = form.GetValueOrDefault("scope", string.Empty)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(scope => !reserved.Contains(scope, StringComparer.OrdinalIgnoreCase));

            return new()
            {
                ["token_type"] = "Bearer",
                ["scope"] = string.Join(' ', scopes),
                ["expires_in"] = 3599,
                ["ext_expires_in"] = 3599,
                ["access_token"] = UserAccessToken,
                ["refresh_token"] = "fake-entra-refresh-token",
                ["id_token"] = IdToken(identity, clientId),
                ["client_info"] = Base64Url(JsonSerializer.Serialize(new { uid = identity.ObjectId, utid = identity.TenantId })),
            };
        }

        // MSAL reads id_token claims without validating the signature, so an unsigned token suffices.
        private static string IdToken(FakeEntraIdentity identity, string clientId)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var header = Base64Url(JsonSerializer.Serialize(new { alg = "none", typ = "JWT" }));
            var payload = Base64Url(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["aud"] = clientId,
                ["iss"] = $"https://{AuthorityHost}/{identity.TenantId}/v2.0",
                ["iat"] = now,
                ["nbf"] = now,
                ["exp"] = now + 3600,
                ["name"] = "Benchmark User",
                ["oid"] = identity.ObjectId,
                ["preferred_username"] = identity.UserPrincipalName,
                ["sub"] = identity.ObjectId,
                ["tid"] = identity.TenantId,
                ["ver"] = "2.0",
            }));
            return $"{header}.{payload}.";
        }

        private static Dictionary<string, string> ParseForm(string body) =>
            body.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(pair => pair.Split('=', 2))
                .ToDictionary(
                    pair => Uri.UnescapeDataString(pair[0].Replace('+', ' ')),
                    pair => pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : string.Empty);

        private static string Base64Url(string value) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };

        private static InvalidOperationException Unexpected(HttpRequestMessage request) =>
            new($"Unexpected Entra ID request: {request.Method} {request.RequestUri}. Only canned endpoints are " +
                "answered, because a real network call would contaminate a client-time measurement.");
    }
}

/// <summary>The signed-in identity the fake Entra ID issues tokens for.</summary>
public sealed record FakeEntraIdentity(string TenantId, string ObjectId, string UserPrincipalName)
{
    public static FakeEntraIdentity Default { get; } = new(
        "11111111-1111-1111-1111-111111111111",
        "22222222-2222-2222-2222-222222222222",
        "benchmark-user@contoso.com");
}

/// <summary>One request MSAL sent to the fake Entra ID.</summary>
public sealed record FakeEntraRequest(string Method, string Path, string? GrantType);

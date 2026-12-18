// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net;
using System.Text;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Authentication;
using Core.DependencyInjection;
using Core.Engine;
using Core.Runtime;
using Core.Runtime.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Client;
using Moq;
using static Cli.Tests.Commands.CommandTestHelpers;
using AccountsIndex = Microsoft.Azure.Azclips.Extensions.Accounts.ExtensionIndex;

namespace Cli.Tests.Commands.Accounts;

/// <summary>
/// Runs Accounts commands through the real engine with the real auth, subscription and profile services. Only the
/// HTTP replies from Entra and Azure Resource Manager are faked, so these tests check the requests actually sent.
/// MSAL's discovery requests are answered but not asserted, because MSAL decides those.
/// </summary>
[Collection("Azclips Service Provider Tests")]
public sealed class AccountsRealAuthTests : IDisposable
{
    private const string ClientId = "bbbbbbbb-0000-0000-0000-000000000002";
    private const string ClientSecret = "app-secret";
    private const string SubscriptionId = "aaaaaaaa-0000-0000-0000-000000000001";
    private const string Authority = "https://login.microsoftonline.com";
    private const string TokenEndpoint = $"{Authority}/{TenantId}/oauth2/v2.0/token";
    private const string SubscriptionUrl = $"https://management.azure.com/subscriptions/{SubscriptionId}?api-version=2022-12-01";
    private const string AccessToken = "access-token-1";
    private const string ArmScope = "https://management.core.windows.net//.default";

    private readonly string _home = Directory.CreateTempSubdirectory("azclips-real-auth-").FullName;
    private readonly FakeAzure _azure = new();
    private readonly Engine _engine;

    public AccountsRealAuthTests()
    {
        MsalTokenCacheFactory.ForcePlaintextForTests = true;
        ILoggingService logger = Mock.Of<ILoggingService>();
        ITelemetryService telemetry = Mock.Of<ITelemetryService>();
        FilePersistenceStore persistence = new(_home);
        ServicePrincipalSecretStore secrets = new(persistence, logger);
        MsalClientOptions options = new(persistence) { HttpClientFactory = _azure };
        ProfileService profiles = new(logger, persistence);
        MsalAuthService auth = new(
            logger, telemetry, profiles, new ClientMetadata(ClientType.CLI, ClientId),
            new ManagedIdentityAuthenticator(new AzureCredentialFactory(), logger, telemetry),
            new FederatedTokenAuthenticator(logger, telemetry, secrets, options),
            new ServicePrincipalSecretAuthenticator(logger, telemetry, secrets, options),
            secrets, options);

        AzclipsServiceProvider.Dispose();
        AzclipsServiceProvider.OverrideRegistration(services =>
        {
            services.AddSingleton<IProfileService>(profiles);
            services.AddSingleton<IAuthService>(auth);
            services.AddSingleton<ISubscriptionService>(new SubscriptionService(_azure.GetHttpClient(), logger, UserAgentProvider.None));
            services.AddSingleton<IServicePrincipalSecretStore>(secrets);
            services.AddSingleton(logger);
        });
        AzclipsServiceProvider.Initialize(new ClientMetadata(ClientType.CLI, "00000000-0000-0000-0000-000000000000"));
        _engine = CreateEngine(typeof(AccountsIndex).Assembly, new Mock<ISendAsync>(MockBehavior.Strict));
    }

    public void Dispose()
    {
        _engine.Dispose();
        AzclipsServiceProvider.Dispose();
        _azure.Dispose();
        MsalTokenCacheFactory.ForcePlaintextForTests = false;
        Directory.Delete(_home, recursive: true);
    }

    [Fact]
    public async Task RunAsync_LoginClientSecret_RequestsTokenFromTenantThenChecksSubscriptionWithIt()
    {
        using ISession session = _engine.OpenExecutionSession(
            CreateInvocation("Accounts", ["login", "--client-id", ClientId, "--client-secret", ClientSecret, "--tenant-id", TenantId, "--subscription-id", SubscriptionId]),
            CreateOutput([]));

        await session.RunAsync();

        Assert.Equal(
            [
                $"POST {TokenEndpoint} grant_type=client_credentials client_id={ClientId} client_secret={ClientSecret} scope={ArmScope}",
                $"GET {SubscriptionUrl} Bearer {AccessToken}",
            ],
            _azure.Requests);
    }

    // Answers Entra and Azure Resource Manager, and records each token and Resource Manager request as one line.
    private sealed class FakeAzure : IMsalHttpClientFactory, IDisposable
    {
        private readonly HttpClient _client;

        public FakeAzure() => _client = new HttpClient(new Handler(this));

        public List<string> Requests { get; } = [];

        public HttpClient GetHttpClient() => _client;

        public void Dispose() => _client.Dispose();

        private sealed class Handler(FakeAzure owner) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                string url = request.RequestUri!.AbsoluteUri;

                if (request.Method == HttpMethod.Get && request.RequestUri.GetLeftPart(UriPartial.Path) == $"{Authority}/common/discovery/instance")
                {
                    return Json($$"""
                        {
                          "tenant_discovery_endpoint": "{{Authority}}/{{TenantId}}/v2.0/.well-known/openid-configuration",
                          "metadata": [{ "preferred_network": "login.microsoftonline.com", "preferred_cache": "login.windows.net", "aliases": ["login.microsoftonline.com", "login.windows.net", "sts.windows.net"] }]
                        }
                        """);
                }

                if (request.Method == HttpMethod.Get && url == $"{Authority}/{TenantId}/v2.0/.well-known/openid-configuration")
                {
                    return Json($$"""
                        {
                          "authorization_endpoint": "{{Authority}}/{{TenantId}}/oauth2/v2.0/authorize",
                          "token_endpoint": "{{TokenEndpoint}}",
                          "issuer": "{{Authority}}/{{TenantId}}/v2.0",
                          "jwks_uri": "{{Authority}}/{{TenantId}}/discovery/v2.0/keys"
                        }
                        """);
                }

                if (request.Method == HttpMethod.Post && url == TokenEndpoint)
                {
                    string body = await request.Content!.ReadAsStringAsync(cancellationToken);
                    Dictionary<string, string> form = body.Split('&')
                        .Select(pair => pair.Split('=', 2))
                        .ToDictionary(pair => Decode(pair[0]), pair => Decode(pair[1]));
                    owner.Requests.Add(
                        $"POST {url} grant_type={form["grant_type"]} client_id={form["client_id"]} client_secret={form["client_secret"]} scope={form["scope"]}");
                    return Json($$"""
                        {"token_type":"Bearer","expires_in":3600,"ext_expires_in":3600,"access_token":"{{AccessToken}}","scope":"{{ArmScope}}"}
                        """);
                }

                if (request.Method == HttpMethod.Get && url == SubscriptionUrl)
                {
                    owner.Requests.Add($"GET {url} {request.Headers.Authorization?.Scheme} {request.Headers.Authorization?.Parameter}");
                    return Json($$"""{"subscriptionId":"{{SubscriptionId}}","displayName":"Development","state":"Enabled"}""");
                }

                owner.Requests.Add($"UNEXPECTED {request.Method} {url}");
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            private static string Decode(string value) => Uri.UnescapeDataString(value.Replace("+", " "));

            private static HttpResponseMessage Json(string body) =>
                new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}

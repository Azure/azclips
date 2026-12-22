// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Diagnostics;
using Core.Abstractions;
using Core.Authentication;
using Core.Runtime.Persistence;
using Moq;
using Tests.Common.Stubs;

namespace Cli.Tests;

/// <summary>
/// Proves the fake Entra ID lets the real MSAL and MsalAuthService complete each login flow with no
/// network, which is what the client-time login benchmark relies on.
/// </summary>
[Collection("Azclips Service Provider Tests")]
public sealed class FakeEntraHttpClientFactoryTests : IDisposable
{
    private const string FirstPartyClientId = "04b07795-8ddb-461a-bbee-02f9e1bf7b46";
    private const string ServicePrincipalClientId = "aaaaaaaa-1111-1111-1111-111111111111";
    private readonly string _directory = Directory.CreateTempSubdirectory("azclips-fake-entra-").FullName;
    private readonly FakeEntraHttpClientFactory _entra = new();

    public FakeEntraHttpClientFactoryTests() => MsalTokenCacheFactory.ForcePlaintextForTests = true;

    private MsalAuthService CreateService()
    {
        var logger = Mock.Of<ILoggingService>();
        var telemetry = Mock.Of<ITelemetryService>();
        var persistence = new FilePersistenceStore(_directory);
        var secrets = new ServicePrincipalSecretStore(persistence, logger);
        var options = new MsalClientOptions(persistence) { HttpClientFactory = _entra };
        return new(
            logger, telemetry, Mock.Of<IProfileService>(), new ClientMetadata(ClientType.CLI, FirstPartyClientId),
            new ManagedIdentityAuthenticator(new AzureCredentialFactory(), logger, telemetry),
            new FederatedTokenAuthenticator(logger, telemetry, secrets, options),
            new ServicePrincipalSecretAuthenticator(logger, telemetry, secrets, options),
            secrets, options);
    }

    [Fact]
    public async Task LoginAsync_ServicePrincipalSecret_UsesRealMsalWithoutNetwork()
    {
        var request = new LoginRequest(
            _entra.Identity.TenantId, null, new AuthCredential.ClientSecret(ServicePrincipalClientId, "benchmark-secret"));

        var result = await CreateService().LoginAsync(request);

        Assert.Equal(FakeEntraHttpClientFactory.AppAccessToken, result.AccessToken);
        Assert.Contains(_entra.Requests, r => r.GrantType == "client_credentials");
    }

    [Fact]
    public async Task LoginAsync_DeviceCode_CompletesOnFirstPollWithoutWaitingTheInterval()
    {
        var stopwatch = Stopwatch.StartNew();

        var result = await CreateService().LoginAsync(new LoginRequest(null, null, new AuthCredential.DeviceCode()));

        stopwatch.Stop();
        Assert.Equal(
            (FakeEntraHttpClientFactory.UserAccessToken, _entra.Identity.UserPrincipalName, _entra.Identity.TenantId, _entra.Identity.ObjectId),
            (result.AccessToken, result.UserPrincipalName, result.TenantId, result.EntraObjectId));
        Assert.Single(_entra.Requests, r => r.GrantType == "device_code");
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(FakeEntraHttpClientFactory.DeviceCodeIntervalSeconds),
            $"Device code login took {stopwatch.Elapsed}; MSAL appears to wait a poll interval before its first poll.");
    }

    [Fact]
    public async Task GetHttpClient_UnknownRequest_Throws()
    {
        var client = _entra.GetHttpClient();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetAsync("https://login.microsoftonline.com/common/unexpected"));
    }

    public void Dispose()
    {
        _entra.Dispose();
        MsalTokenCacheFactory.ForcePlaintextForTests = false;
        Directory.Delete(_directory, recursive: true);
    }
}

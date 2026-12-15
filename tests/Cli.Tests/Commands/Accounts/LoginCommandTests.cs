// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Accounts.Models;
using Moq;
using static Cli.Tests.Commands.Accounts.AccountsCommandContext;
using static Cli.Tests.Commands.CommandTestHelpers;

namespace Cli.Tests.Commands.Accounts;

[Collection("Azclips Service Provider Tests")]
public sealed class LoginCommandTests : IDisposable
{
    private readonly AccountsCommandContext _accounts = new();

    private static readonly string[] ClientSecretLogin =
        ["login", "--client-id", ClientId, "--client-secret", ClientSecret, "--tenant-id", TenantId, "--subscription-id", LoginSubscriptionId];

    public LoginCommandTests()
    {
        _accounts.SetupActiveProfile();
        _accounts.Auth.Setup(a => a.LoginAsync(It.IsAny<LoginRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(_accounts.SignInResult);
        _accounts.Subscriptions.Setup(s => s.GetSubscriptionByIdAsync(LoginToken, LoginSubscriptionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubscriptionInfo(LoginSubscriptionId, "Development", "Enabled"));
        _accounts.Profiles.Setup(p => p.SaveAndActivateProfileAsync(It.IsAny<Profile>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _accounts.SetupToken(_accounts.TokenResult);
    }

    public void Dispose() => _accounts.Dispose();

    [Fact]
    public async Task RunAsync_LoginClientSecret_SignsInWithClientSecretCredential()
    {
        List<LoginRequest> loginRequests = CaptureLoginRequests();

        await _accounts.RunAsync(ClientSecretLogin);

        Assert.Equal(new AuthCredential.ClientSecret(ClientId, ClientSecret), Assert.Single(loginRequests).Credential);
    }

    [Theory]
    [InlineData("--tenant-id")]
    [InlineData("--tenant")]
    [InlineData("-t")]
    public async Task RunAsync_LoginClientSecretTenantFlag_SignsInToGivenTenant(string tenantFlag)
    {
        List<LoginRequest> loginRequests = CaptureLoginRequests();

        await _accounts.RunAsync(["login", "--client-id", ClientId, "--client-secret", ClientSecret, tenantFlag, TenantId, "--subscription-id", LoginSubscriptionId]);

        Assert.Equal(TenantId, Assert.Single(loginRequests).TenantId);
    }

    [Theory]
    [InlineData("--subscription-id")]
    [InlineData("--subscription")]
    [InlineData("-s")]
    public async Task RunAsync_LoginClientSecretSubscriptionFlag_ChecksSubscriptionWithSignInToken(string subscriptionFlag)
    {
        await _accounts.RunAsync(["login", "--client-id", ClientId, "--client-secret", ClientSecret, "--tenant-id", TenantId, subscriptionFlag, LoginSubscriptionId]);

        _accounts.Subscriptions.Verify(s => s.GetSubscriptionByIdAsync(LoginToken, LoginSubscriptionId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RunAsync_LoginWithoutOutProfile_SavesDefaultProfile()
    {
        List<Profile> savedProfiles = CaptureSavedProfiles();

        await _accounts.RunAsync(ClientSecretLogin);

        Assert.Equal("default", Assert.Single(savedProfiles).Name);
    }

    [Fact]
    public async Task RunAsync_LoginOutProfile_SavesNamedProfile()
    {
        List<Profile> savedProfiles = CaptureSavedProfiles();

        await _accounts.RunAsync([
            "login",
            "--client-id", ClientId,
            "--client-secret", ClientSecret,
            "--tenant-id", TenantId,
            "--subscription-id", LoginSubscriptionId,
            "--out-profile", "ci",
        ]);

        Assert.Equal("ci", Assert.Single(savedProfiles).Name);
    }

    [Fact]
    public async Task RunAsync_LoginClientSecret_SavesProfileWithClientId()
    {
        List<Profile> savedProfiles = CaptureSavedProfiles();

        await _accounts.RunAsync(ClientSecretLogin);

        Assert.Equal(ClientId, Assert.Single(savedProfiles).ClientId);
    }

    [Fact]
    public async Task RunAsync_LoginIdentity_SignsInWithSystemAssignedIdentity()
    {
        List<LoginRequest> loginRequests = CaptureLoginRequests();

        await _accounts.RunAsync(["login", "--identity", "--subscription-id", LoginSubscriptionId]);

        Assert.Equal(new AuthCredential.ManagedIdentity(ManagedIdentityIdType.SystemAssigned), Assert.Single(loginRequests).Credential);
    }

    [Fact]
    public async Task RunAsync_LoginIdentityClientId_SignsInWithUserAssignedIdentity()
    {
        List<LoginRequest> loginRequests = CaptureLoginRequests();

        await _accounts.RunAsync(["login", "-i", "--client-id", ClientId, "--subscription-id", LoginSubscriptionId]);

        Assert.Equal(new AuthCredential.ManagedIdentity(ManagedIdentityIdType.ClientId, ClientId), Assert.Single(loginRequests).Credential);
    }

    [Fact]
    public async Task RunAsync_LoginFederatedToken_SignsInWithFederatedCredential()
    {
        List<LoginRequest> loginRequests = CaptureLoginRequests();

        await _accounts.RunAsync([
            "login",
            "--service-principal",
            "--federated-token", "oidc-token",
            "--client-id", ClientId,
            "--tenant-id", TenantId,
            "--subscription-id", LoginSubscriptionId,
        ]);

        Assert.Equal(new AuthCredential.FederatedIdentity(ClientId, "oidc-token"), Assert.Single(loginRequests).Credential);
    }

    [Fact]
    public async Task RunAsync_LoginSubscriptionOnly_SignsInWithBrowserCredentialWithoutTenant()
    {
        List<LoginRequest> loginRequests = CaptureLoginRequests();
        _accounts.Subscriptions.Setup(s => s.ResolveSubscriptionTenantAsync(LoginToken, LoginSubscriptionId, It.IsAny<CancellationToken>())).ReturnsAsync(TenantId);

        await _accounts.RunAsync(["login", "--subscription-id", LoginSubscriptionId]);

        Assert.Equal(new LoginRequest(null, null, new AuthCredential.Browser()), Assert.Single(loginRequests));
    }

    [Fact]
    public async Task RunAsync_LoginSubscriptionOnly_ResolvesSubscriptionTenant()
    {
        _accounts.Subscriptions.Setup(s => s.ResolveSubscriptionTenantAsync(LoginToken, LoginSubscriptionId, It.IsAny<CancellationToken>())).ReturnsAsync(TenantId);

        await _accounts.RunAsync(["login", "--subscription-id", LoginSubscriptionId]);

        _accounts.Subscriptions.Verify(s => s.ResolveSubscriptionTenantAsync(LoginToken, LoginSubscriptionId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RunAsync_LoginSubscriptionInOtherTenant_RequestsTokenFromSubscriptionTenant()
    {
        List<TokenRequest> tokenRequests = _accounts.CaptureTokenRequests();
        _accounts.Subscriptions.Setup(s => s.ResolveSubscriptionTenantAsync(LoginToken, LoginSubscriptionId, It.IsAny<CancellationToken>())).ReturnsAsync(OtherTenantId);
        _accounts.Subscriptions.Setup(s => s.GetSubscriptionByIdAsync(RawToken, LoginSubscriptionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubscriptionInfo(LoginSubscriptionId, "Development", "Enabled"));
        _accounts.Logging.Setup(l => l.Verbose(It.IsAny<string>()));

        await _accounts.RunAsync(["login", "--subscription-id", LoginSubscriptionId]);

        TokenRequest tokenRequest = Assert.Single(tokenRequests);
        Assert.Equal((OtherTenantId, OtherTenantId, LoginSubscriptionId), (tokenRequest.TenantId, tokenRequest.Profile?.TenantId, tokenRequest.Profile?.SubscriptionId));
    }

    [Fact]
    public async Task RunAsync_LoginClientSecret_WritesSavedProfileAsActive()
    {
        await _accounts.RunAsync(ClientSecretLogin);

        Assert.Equal(
            new ProfileResult
            {
                Name = "default",
                TenantId = TenantId,
                SubscriptionId = LoginSubscriptionId,
                CloudName = AzureCloud,
                AuthMethod = AuthMethod.ServicePrincipalSecret,
                IsActive = true,
                ClientId = ClientId,
            },
            Assert.Single(_accounts.Output));
    }

    [Fact]
    public async Task RunAsync_LoginIdentityClientId_WritesManagedIdentityId()
    {
        await _accounts.RunAsync(["login", "--identity", "--client-id", ClientId, "--subscription-id", LoginSubscriptionId]);

        Assert.Equal($"MSIClient@{ClientId}", Assert.IsType<ProfileResult>(Assert.Single(_accounts.Output)).ManagedIdentityId);
    }

    [Fact]
    public async Task RunAsync_LoginSubscriptionInOtherTenant_WritesSubscriptionOwningTenant()
    {
        _accounts.Subscriptions.Setup(s => s.ResolveSubscriptionTenantAsync(LoginToken, LoginSubscriptionId, It.IsAny<CancellationToken>())).ReturnsAsync(OtherTenantId);
        _accounts.Logging.Setup(l => l.Verbose(It.IsAny<string>()));
        // The token reports a third tenant, so the written tenant can only come from the subscription lookup.
        _accounts.SetupToken(_accounts.TokenResult with { TenantId = TokenTenantId });
        _accounts.Subscriptions.Setup(s => s.GetSubscriptionByIdAsync(RawToken, LoginSubscriptionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubscriptionInfo(LoginSubscriptionId, "Development", "Enabled"));

        await _accounts.RunAsync(["login", "--subscription-id", LoginSubscriptionId]);

        Assert.Equal(OtherTenantId, Assert.IsType<ProfileResult>(Assert.Single(_accounts.Output)).TenantId);
    }

    [Fact]
    public async Task RunAsync_LoginInaccessibleSubscription_ThrowsSubscriptionAccessMessage()
    {
        _accounts.Subscriptions.Setup(s => s.GetSubscriptionByIdAsync(LoginToken, LoginSubscriptionId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("403 Forbidden"));

        Exception? exception = await Record.ExceptionAsync(() => _accounts.RunAsync(ClientSecretLogin));

        Assert.Equal(
            $"Failed to access subscription '{LoginSubscriptionId}': 403 Forbidden. Make sure the subscription ID is correct and you have the necessary permissions.",
            Assert.IsType<InvalidInputException>(exception).Message);
    }

    private List<LoginRequest> CaptureLoginRequests()
    {
        List<LoginRequest> loginRequests = [];
        _accounts.Auth.Setup(a => a.LoginAsync(It.IsAny<LoginRequest>(), It.IsAny<CancellationToken>()))
            .Callback((LoginRequest request, CancellationToken _) => loginRequests.Add(request))
            .ReturnsAsync(_accounts.SignInResult);
        return loginRequests;
    }

    private List<Profile> CaptureSavedProfiles()
    {
        List<Profile> savedProfiles = [];
        _accounts.Profiles.Setup(p => p.SaveAndActivateProfileAsync(It.IsAny<Profile>(), It.IsAny<CancellationToken>()))
            .Callback((Profile profile, CancellationToken _) => savedProfiles.Add(profile))
            .Returns(Task.CompletedTask);
        return savedProfiles;
    }
}

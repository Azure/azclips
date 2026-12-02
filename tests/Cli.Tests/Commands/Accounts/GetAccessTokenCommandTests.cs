// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Accounts.Models;
using Moq;
using static Cli.Tests.Commands.Accounts.AccountsCommandContext;
using static Cli.Tests.Commands.CommandTestHelpers;

namespace Cli.Tests.Commands.Accounts;

[Collection("Azclips Service Provider Tests")]
public sealed class GetAccessTokenCommandTests : IDisposable
{
    private readonly AccountsCommandContext _accounts = new();

    public GetAccessTokenCommandTests()
    {
        _accounts.SetupActiveProfile();
        _accounts.SetupToken(_accounts.TokenResult);
    }

    public void Dispose() => _accounts.Dispose();

    [Fact]
    public async Task RunAsync_GetAccessTokenWithoutResource_RequestsArmScope()
    {
        List<TokenRequest> tokenRequests = _accounts.CaptureTokenRequests();

        await _accounts.RunAsync(["account", "get-access-token"]);

        Assert.Equal(["https://management.core.windows.net//.default"], Assert.Single(tokenRequests).Scopes);
    }

    [Fact]
    public async Task RunAsync_GetAccessTokenResource_RequestsResourceDefaultScope()
    {
        List<TokenRequest> tokenRequests = _accounts.CaptureTokenRequests();

        await _accounts.RunAsync(["account", "get-access-token", "--resource", "https://vault.azure.net"]);

        Assert.Equal(["https://vault.azure.net/.default"], Assert.Single(tokenRequests).Scopes);
    }

    [Fact]
    public async Task RunAsync_GetAccessTokenResourceType_RequestsWellKnownResourceScope()
    {
        List<TokenRequest> tokenRequests = _accounts.CaptureTokenRequests();

        await _accounts.RunAsync(["account", "get-access-token", "--resource-type", "ms-graph"]);

        Assert.Equal(["https://graph.microsoft.com//.default"], Assert.Single(tokenRequests).Scopes);
    }

    [Fact]
    public async Task RunAsync_GetAccessTokenScopes_RequestsScopesAsGiven()
    {
        List<TokenRequest> tokenRequests = _accounts.CaptureTokenRequests();

        await _accounts.RunAsync(["account", "get-access-token", "--scope", "api://app/read", "api://app/write"]);

        Assert.Equal(["api://app/read", "api://app/write"], Assert.Single(tokenRequests).Scopes);
    }

    [Fact]
    public async Task RunAsync_GetAccessTokenWithoutTenant_RequestsProfileTenant()
    {
        List<TokenRequest> tokenRequests = _accounts.CaptureTokenRequests();

        await _accounts.RunAsync(["account", "get-access-token"]);

        Assert.Equal(TenantId, Assert.Single(tokenRequests).TenantId);
    }

    [Theory]
    [InlineData("--tenant-id")]
    [InlineData("--tenant")]
    [InlineData("-t")]
    public async Task RunAsync_GetAccessTokenTenantFlag_RequestsGivenTenant(string tenantFlag)
    {
        List<TokenRequest> tokenRequests = _accounts.CaptureTokenRequests();

        await _accounts.RunAsync(["account", "get-access-token", tenantFlag, OtherTenantId]);

        Assert.Equal(OtherTenantId, Assert.Single(tokenRequests).TenantId);
    }

    [Fact]
    public async Task RunAsync_GetAccessToken_RequestsTokenWithoutPrompt()
    {
        List<TokenRequest> tokenRequests = _accounts.CaptureTokenRequests();

        await _accounts.RunAsync(["account", "get-access-token"]);

        Assert.False(Assert.Single(tokenRequests).PromptOnError);
    }

    [Fact]
    public async Task RunAsync_GetAccessToken_RequestsTokenForSessionProfile()
    {
        List<TokenRequest> tokenRequests = _accounts.CaptureTokenRequests();

        await _accounts.RunAsync(["account", "get-access-token"]);

        Assert.Equal(SessionProfileName, Assert.Single(tokenRequests).Profile?.Name);
    }

    [Fact]
    public async Task RunAsync_GetAccessToken_WritesRedactedToken()
    {
        await _accounts.RunAsync(["account", "get-access-token"]);

        Assert.Equal(AccessTokenResult.RedactedPlaceholder, Assert.IsType<AccessTokenResult>(Assert.Single(_accounts.Output)).Token);
    }

    [Fact]
    public async Task RunAsync_GetAccessTokenPlaintext_WritesRawToken()
    {
        await _accounts.RunAsync(["account", "get-access-token", "--plaintext"]);

        Assert.Equal(RawToken, Assert.IsType<AccessTokenResult>(Assert.Single(_accounts.Output)).Token);
    }

    [Fact]
    public async Task RunAsync_GetAccessToken_WritesTokenExpiry()
    {
        _accounts.SetupToken(_accounts.TokenResult with { ExpiresOn = IssuedTokenExpiry });

        await _accounts.RunAsync(["account", "get-access-token"]);

        Assert.Equal(IssuedTokenExpiry, Assert.IsType<AccessTokenResult>(Assert.Single(_accounts.Output)).ExpiresOn);
    }

    [Fact]
    public async Task RunAsync_GetAccessTokenIssuedForOtherTenant_WritesTenantOfIssuedToken()
    {
        _accounts.SetupToken(_accounts.TokenResult with { TenantId = OtherTenantId });

        await _accounts.RunAsync(["account", "get-access-token"]);

        Assert.Equal(OtherTenantId, Assert.IsType<AccessTokenResult>(Assert.Single(_accounts.Output)).TenantId);
    }

    [Fact]
    public async Task RunAsync_GetAccessToken_WritesSessionProfileSubscription()
    {
        await _accounts.RunAsync(["account", "get-access-token"]);

        Assert.Equal(SubscriptionId, Assert.IsType<AccessTokenResult>(Assert.Single(_accounts.Output)).SubscriptionId);
    }

    [Fact]
    public async Task RunAsync_GetAccessTokenProfileWithoutUser_WritesUserFromToken()
    {
        _accounts.SetupToken(_accounts.TokenResult with { UserPrincipalName = "ada@contoso.com" });

        await _accounts.RunAsync(["account", "get-access-token"]);

        Assert.Equal("ada@contoso.com", Assert.IsType<AccessTokenResult>(Assert.Single(_accounts.Output)).UserId);
    }

    [Fact]
    public async Task RunAsync_GetAccessTokenAcquisitionFails_ThrowsNotSignedInWithSignInCommand()
    {
        _accounts.Auth
            .Setup(a => a.AcquireTokenSilentlyAsync(It.IsAny<string[]?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>(), It.IsAny<Profile?>()))
            .ThrowsAsync(new InvalidOperationException("No cached account."));

        Exception? exception = await Record.ExceptionAsync(() => _accounts.RunAsync(["account", "get-access-token"]));

        Assert.Equal(
            (
                "NotSignedIn",
                $"Could not acquire an access token for tenant '{TenantId}'. No cached account. You may not be signed in to that tenant, or it requires additional sign-in "
                + "(for example, multi-factor authentication or a conditional access policy). "
                + $"Run 'az login --tenant-id {TenantId} --subscription-id {SubscriptionId}' to authenticate, then retry."),
            CodeAndMessage(exception));
    }
}

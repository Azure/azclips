// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.DependencyInjection;
using Core.Engine;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using static Cli.Tests.Commands.CommandTestHelpers;
using AccountsIndex = Microsoft.Azure.Azclips.Extensions.Accounts.ExtensionIndex;

namespace Cli.Tests.Commands.Accounts;

/// <summary>
/// Runs Accounts CLI commands through the real engine. The Accounts processors resolve the profile, auth, subscription
/// and logging services from <see cref="AzclipsServiceProvider"/>, so a test class that uses this must join the
/// "Azclips Service Provider Tests" collection. The mocks are strict with no setups, so any call a test did not set up fails it.
/// </summary>
internal sealed class AccountsCommandContext : IDisposable
{
    internal const string ExtensionName = "Accounts";
    internal const string SessionProfileName = "test";
    internal const string OtherTenantId = "22222222-2222-2222-2222-222222222222";
    internal const string TokenTenantId = "44444444-4444-4444-4444-444444444444";
    internal const string LoginSubscriptionId = "aaaaaaaa-0000-0000-0000-000000000001";
    internal const string ClientId = "bbbbbbbb-0000-0000-0000-000000000002";
    internal const string ClientSecret = "app-secret";
    internal const string WorkProfileName = "work";
    internal const string HomeProfileName = "home";
    internal const string MissingProfileName = "missing";
    internal const string LoginToken = "login-token";
    internal const string RawToken = "eyJ.secret.token";
    internal const string AzureCloud = "AzureCloud";

    internal static readonly DateTimeOffset TokenExpiry = DateTimeOffset.UnixEpoch.AddYears(60);
    internal static readonly DateTimeOffset IssuedTokenExpiry = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private readonly Engine _engine;

    public AccountsCommandContext()
    {
        AzclipsServiceProvider.Dispose();
        AzclipsServiceProvider.OverrideRegistration(services =>
        {
            services.AddSingleton(Profiles.Object);
            services.AddSingleton(Auth.Object);
            services.AddSingleton(Subscriptions.Object);
            services.AddSingleton(Logging.Object);
        });
        AzclipsServiceProvider.Initialize(new ClientMetadata(ClientType.CLI, "00000000-0000-0000-0000-000000000000"));
        _engine = CreateEngine(typeof(AccountsIndex).Assembly, Wire);
    }

    public Mock<ISendAsync> Wire { get; } = new(MockBehavior.Strict);

    public Mock<IProfileService> Profiles { get; } = new(MockBehavior.Strict);

    public Mock<IAuthService> Auth { get; } = new(MockBehavior.Strict);

    public Mock<ISubscriptionService> Subscriptions { get; } = new(MockBehavior.Strict);

    public Mock<ILoggingService> Logging { get; } = new(MockBehavior.Strict);

    public List<object> Output { get; } = [];

    public Profile WorkProfile { get; } = new() { Name = WorkProfileName, TenantId = TenantId, SubscriptionId = LoginSubscriptionId, CloudName = AzureCloud };

    public Profile HomeProfile { get; } = new() { Name = HomeProfileName, TenantId = TenantId, SubscriptionId = LoginSubscriptionId, CloudName = AzureCloud };

    public AuthResult SignInResult { get; } = new() { AccessToken = LoginToken, ExpiresOn = TokenExpiry, TenantId = TenantId, Scopes = [] };

    public AuthResult TokenResult { get; } = new() { AccessToken = RawToken, ExpiresOn = TokenExpiry, TenantId = TenantId, Scopes = [] };

    public async Task RunAsync(params string[] commandLine)
    {
        using ISession session = _engine.OpenExecutionSession(CreateInvocation(ExtensionName, commandLine), CreateOutput(Output));
        await session.RunAsync();
    }

    public void SetupActiveProfile() =>
        Profiles.Setup(p => p.GetActiveProfileAsync(It.IsAny<CancellationToken>())).ReturnsAsync(WorkProfile);

    public void SetupToken(AuthResult authResult) =>
        Auth
            .Setup(a => a.AcquireTokenSilentlyAsync(It.IsAny<string[]?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>(), It.IsAny<Profile?>()))
            .ReturnsAsync(authResult);

    public List<TokenRequest> CaptureTokenRequests()
    {
        List<TokenRequest> tokenRequests = [];
        Auth
            .Setup(a => a.AcquireTokenSilentlyAsync(It.IsAny<string[]?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>(), It.IsAny<Profile?>()))
            .Callback((string[]? scopes, string? tenantId, bool promptOnError, CancellationToken _, Profile? profile) =>
                tokenRequests.Add(new(scopes, tenantId, promptOnError, profile)))
            .ReturnsAsync(TokenResult);
        return tokenRequests;
    }

    public void Dispose()
    {
        _engine.Dispose();
        AzclipsServiceProvider.Dispose();
    }

    internal static (string? Code, string? Message) CodeAndMessage(Exception? exception) =>
        exception is AzclipsErrorException error ? (error.Code, error.Message) : (null, exception?.Message);

    internal sealed record TokenRequest(IEnumerable<string>? Scopes, string? TenantId, bool PromptOnError, Profile? Profile);
}

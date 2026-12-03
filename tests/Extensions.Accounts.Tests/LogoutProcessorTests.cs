// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Microsoft.Azure.Azclips.Extensions.Accounts.Processors;
using Moq;
using Tests.Common.Stubs;

namespace Extensions.Accounts.Tests;

/// <summary>
/// Logout must hand the whole profile to the auth service: service principal tokens live in an app cache
/// keyed by application, so a bare user principal name leaves the access token behind.
/// </summary>
public class LogoutProcessorTests
{
    private static LogoutProcessor CreateProcessor(IAccountsProcessorDependencies accounts)
    {
        var processor = new LogoutProcessor();
        processor.Init(new ProcessorContext(
            new FakeHttpPipeline((_, _) => throw new NotSupportedException()),
            new FakeEventPublisher(),
            new FakeAuthHandler(profile: null),
            new FakeOutputHandler())
        {
            Accounts = accounts,
            LoggingService = accounts.LoggingService,
        });
        return processor;
    }

    private static (StubAuthService Auth, StubProfileService Profiles, IAccountsProcessorDependencies Accounts) InitDi(Profile? activeProfile)
    {
        var auth = new StubAuthService();
        var profiles = new StubProfileService(seedDefault: false);
        if (activeProfile is not null)
        {
            profiles.SaveAndActivateProfileAsync(activeProfile).GetAwaiter().GetResult();
        }

        var accounts = LoginProcessorTestHelpers.CreateAccountsDependencies(
            auth: auth,
            profiles: profiles,
            logging: Mock.Of<ILoggingService>(),
            clientMetadata: new ClientMetadata(ClientType.CLI, "00000000-0000-0000-0000-000000000000"));
        return (auth, profiles, accounts);
    }

    private static Profile ServicePrincipalProfile() => new()
    {
        Name = "sp",
        TenantId = "22222222-2222-2222-2222-222222222222",
        SubscriptionId = "33333333-3333-3333-3333-333333333333",
        CloudName = "AzureCloud",
        AuthMethod = AuthMethod.Federated,
        ClientId = "11111111-1111-1111-1111-111111111111",
        UserPrincipalName = "11111111-1111-1111-1111-111111111111",
    };

    [Fact]
    public async Task ProcessAsync_ServicePrincipalProfile_PassesProfileNameToAuthService()
    {
        var profile = ServicePrincipalProfile();
        var (auth, profiles, accounts) = InitDi(profile);

        await CreateProcessor(accounts).ProcessAsync();

        Assert.True(auth.LogoutCalled);
        Assert.Equal(profile.Name, auth.LastLoggedOutProfileName);
        Assert.Null(await profiles.GetActiveProfileAsync());
    }

    [Fact]
    public async Task ProcessAsync_NoActiveProfile_DoesNotCallAuthService()
    {
        var (auth, _, accounts) = InitDi(activeProfile: null);

        await CreateProcessor(accounts).ProcessAsync();

        Assert.False(auth.LogoutCalled);
    }
}

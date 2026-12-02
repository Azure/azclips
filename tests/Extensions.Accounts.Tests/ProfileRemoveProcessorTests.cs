// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Microsoft.Azure.Azclips.Extensions.Accounts.Processors;
using Moq;
using Tests.Common.Stubs;

namespace Extensions.Accounts.Tests;

/// <summary>
/// Removing a profile must take its credentials with it, since tokens that outlive the profile naming
/// them are unreachable and sit on disk until they expire.
/// </summary>
public class ProfileRemoveProcessorTests
{
    private const string ClientA = "11111111-1111-1111-1111-111111111111";

    private static ProfileRemoveProcessor CreateProcessor(string name, IAccountsProcessorDependencies accounts)
    {
        var processor = new ProfileRemoveProcessor { Name = name };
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

    private static (StubAuthService Auth, StubProfileService Profiles, IAccountsProcessorDependencies Accounts) InitDi(params Profile[] seeded)
    {
        var auth = new StubAuthService();
        var profiles = new StubProfileService(seedDefault: false);
        foreach (var profile in seeded)
        {
            profiles.SaveProfileAsync(profile).GetAwaiter().GetResult();
        }

        var accounts = LoginProcessorTestHelpers.CreateAccountsDependencies(
            auth: auth,
            profiles: profiles,
            logging: Mock.Of<ILoggingService>(),
            clientMetadata: new ClientMetadata(ClientType.CLI, "00000000-0000-0000-0000-000000000000"));
        return (auth, profiles, accounts);
    }

    private static Profile ServicePrincipalProfile(string name, string clientId) => new()
    {
        Name = name,
        TenantId = "33333333-3333-3333-3333-333333333333",
        AuthMethod = AuthMethod.Federated,
        ClientId = clientId,
        UserPrincipalName = clientId,
    };

    private static Profile UserProfile(string name, string upn) => new()
    {
        Name = name,
        TenantId = "33333333-3333-3333-3333-333333333333",
        AuthMethod = AuthMethod.Browser,
        UserPrincipalName = upn,
    };

    [Fact]
    public async Task ProcessAsync_ShouldDeleteTheDefinition_WithoutSigningTheUserOut()
    {
        var (auth, profiles, accounts) = InitDi(UserProfile("work", "user@contoso.com"));

        await CreateProcessor("work", accounts).ProcessAsync();

        Assert.Null(await profiles.GetProfileAsync("work"));
        Assert.False(auth.LogoutCalled, "Removing a profile must not end the session it named.");
    }

    [Fact]
    public async Task ProcessAsync_ShouldLeaveServicePrincipalTokensAlone()
    {
        // The app cache is shared, so it stays reachable for any other profile using the same application.
        var (auth, profiles, accounts) = InitDi(ServicePrincipalProfile("sp-a", ClientA));

        await CreateProcessor("sp-a", accounts).ProcessAsync();

        Assert.Null(await profiles.GetProfileAsync("sp-a"));
        Assert.False(auth.LogoutCalled);
    }

    [Fact]
    public async Task ProcessAsync_ShouldLeaveOtherProfilesIntact()
    {
        var (_, profiles, accounts) = InitDi(
            UserProfile("work", "user@contoso.com"),
            UserProfile("personal", "someone@contoso.com"));

        await CreateProcessor("work", accounts).ProcessAsync();

        Assert.Null(await profiles.GetProfileAsync("work"));
        Assert.NotNull(await profiles.GetProfileAsync("personal"));
    }

    [Fact]
    public async Task ProcessAsync_ShouldThrow_WhenProfileDoesNotExist()
    {
        var (auth, _, accounts) = InitDi();

        var ex = await Assert.ThrowsAsync<AzclipsErrorException>(() => CreateProcessor("missing", accounts).ProcessAsync());
        Assert.Equal("ProfileNotFound", ex.Code);
        Assert.False(auth.LogoutCalled);
    }

    [Fact]
    public async Task ProcessAsync_ProfileDoesNotExist_ThrowsProfileNotFound()
    {
        var (_, _, accounts) = InitDi();
        ProfileRemoveProcessor processor = CreateProcessor("missing", accounts);

        Exception? exception = await Record.ExceptionAsync(processor.ProcessAsync);

        Assert.Equal("Profile 'missing' does not exist.", Assert.IsType<AzclipsErrorException>(exception).Message);
    }
}

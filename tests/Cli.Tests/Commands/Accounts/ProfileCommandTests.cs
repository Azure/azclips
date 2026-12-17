// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Accounts.Models;
using Moq;
using static Cli.Tests.Commands.Accounts.AccountsCommandContext;
using static Cli.Tests.Commands.CommandTestHelpers;

namespace Cli.Tests.Commands.Accounts;

[Collection("Azclips Service Provider Tests")]
public sealed class ProfileCommandTests : IDisposable
{
    private readonly AccountsCommandContext _accounts = new();

    public ProfileCommandTests()
    {
        _accounts.SetupActiveProfile();
        _accounts.Profiles.Setup(p => p.GetAllProfilesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([_accounts.WorkProfile, _accounts.HomeProfile]);
        _accounts.Profiles.Setup(p => p.GetProfileAsync(WorkProfileName, It.IsAny<CancellationToken>())).ReturnsAsync(_accounts.WorkProfile);
        _accounts.Profiles.Setup(p => p.GetProfileAsync(HomeProfileName, It.IsAny<CancellationToken>())).ReturnsAsync(_accounts.HomeProfile);
        _accounts.Profiles.Setup(p => p.GetProfileAsync(MissingProfileName, It.IsAny<CancellationToken>())).ReturnsAsync((Profile?)null);
        _accounts.Profiles.Setup(p => p.GetActiveProfileNameAsync(It.IsAny<CancellationToken>())).ReturnsAsync(WorkProfileName);
        _accounts.Profiles.Setup(p => p.SetActiveProfileNameAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _accounts.Profiles.Setup(p => p.RemoveProfileAsync(WorkProfileName, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _accounts.Profiles.Setup(p => p.RemoveProfileAsync(MissingProfileName, It.IsAny<CancellationToken>())).ReturnsAsync(false);
    }

    public void Dispose() => _accounts.Dispose();

    [Fact]
    public async Task RunAsync_ProfileList_WritesEveryProfileName()
    {
        await _accounts.RunAsync(["profile", "list"]);

        Assert.Equal([WorkProfileName, HomeProfileName], Assert.IsType<List<ProfileResult>>(Assert.Single(_accounts.Output)).Select(p => p.Name));
    }

    [Fact]
    public async Task RunAsync_ProfileList_MarksOnlyActiveProfileIgnoringCase()
    {
        _accounts.Profiles.Setup(p => p.GetActiveProfileNameAsync(It.IsAny<CancellationToken>())).ReturnsAsync("HOME");

        await _accounts.RunAsync(["profile", "list"]);

        Assert.Equal([false, true], Assert.IsType<List<ProfileResult>>(Assert.Single(_accounts.Output)).Select(p => p.IsActive));
    }

    [Fact]
    public async Task RunAsync_ProfileListWithoutProfiles_WritesEmptyList()
    {
        _accounts.Profiles.Setup(p => p.GetAllProfilesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);

        await _accounts.RunAsync(["profile", "list"]);

        Assert.Empty(Assert.IsType<List<ProfileResult>>(Assert.Single(_accounts.Output)));
    }

    [Theory]
    [InlineData]
    [InlineData("--active")]
    public async Task RunAsync_ProfileShowWithoutName_ReadsActiveProfile(params string[] args)
    {
        await _accounts.RunAsync(["profile", "show", .. args]);

        _accounts.Profiles.Verify(p => p.GetActiveProfileAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RunAsync_ProfileShowInactiveName_WritesProfileAsInactive()
    {
        await _accounts.RunAsync(["profile", "show", "--name", HomeProfileName]);

        Assert.Equal(
            new ProfileResult
            {
                Name = HomeProfileName,
                TenantId = TenantId,
                SubscriptionId = LoginSubscriptionId,
                CloudName = AzureCloud,
                AuthMethod = AuthMethod.Browser,
                IsActive = false,
            },
            Assert.Single(_accounts.Output));
    }

    [Fact]
    public async Task RunAsync_ProfileShowActive_WritesProfileAsActive()
    {
        await _accounts.RunAsync(["profile", "show", "--active"]);

        Assert.Equal(
            new ProfileResult
            {
                Name = WorkProfileName,
                TenantId = TenantId,
                SubscriptionId = LoginSubscriptionId,
                CloudName = AzureCloud,
                AuthMethod = AuthMethod.Browser,
                IsActive = true,
            },
            Assert.Single(_accounts.Output));
    }

    [Fact]
    public async Task RunAsync_ProfileShowWithoutActiveProfile_ThrowsNotSignedIn()
    {
        _accounts.Profiles.Setup(p => p.GetActiveProfileAsync(It.IsAny<CancellationToken>())).ReturnsAsync((Profile?)null);

        Exception? exception = await Record.ExceptionAsync(() => _accounts.RunAsync(["profile", "show"]));

        Assert.Equal(("NotSignedIn", "No active profile is set."), CodeAndMessage(exception));
    }

    [Fact]
    public async Task RunAsync_ProfileShowUnknownName_ThrowsProfileNotFound()
    {
        Exception? exception = await Record.ExceptionAsync(() => _accounts.RunAsync(["profile", "show", "--name", MissingProfileName]));

        Assert.Equal(("ProfileNotFound", "Profile 'missing' does not exist."), CodeAndMessage(exception));
    }

    [Fact]
    public async Task RunAsync_ProfileSet_ActivatesNamedProfile()
    {
        await _accounts.RunAsync(["profile", "set", "--name", WorkProfileName]);

        _accounts.Profiles.Verify(p => p.SetActiveProfileNameAsync(WorkProfileName, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RunAsync_ProfileSet_WritesProfileAsActive()
    {
        await _accounts.RunAsync(["profile", "set", "--name", WorkProfileName]);

        Assert.Equal(
            new ProfileResult
            {
                Name = WorkProfileName,
                TenantId = TenantId,
                SubscriptionId = LoginSubscriptionId,
                CloudName = AzureCloud,
                AuthMethod = AuthMethod.Browser,
                IsActive = true,
            },
            Assert.Single(_accounts.Output));
    }

    [Fact]
    public async Task RunAsync_ProfileSetUnknownName_ThrowsProfileNotFound()
    {
        Exception? exception = await Record.ExceptionAsync(() => _accounts.RunAsync(["profile", "set", "--name", MissingProfileName]));

        Assert.Equal(("ProfileNotFound", "Profile 'missing' does not exist."), CodeAndMessage(exception));
    }

    [Fact]
    public async Task RunAsync_ProfileRemove_RemovesNamedProfile()
    {
        await _accounts.RunAsync(["profile", "remove", "--name", WorkProfileName]);

        _accounts.Profiles.Verify(p => p.RemoveProfileAsync(WorkProfileName, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RunAsync_ProfileRemove_WritesNothing()
    {
        await _accounts.RunAsync(["profile", "remove", "--name", WorkProfileName]);

        Assert.Empty(_accounts.Output);
    }

    [Fact]
    public async Task RunAsync_ProfileRemoveUnknownName_ThrowsProfileNotFound()
    {
        Exception? exception = await Record.ExceptionAsync(() => _accounts.RunAsync(["profile", "remove", "--name", MissingProfileName]));

        Assert.Equal(("ProfileNotFound", "Profile 'missing' does not exist."), CodeAndMessage(exception));
    }
}

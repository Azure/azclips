// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Moq;
using static Cli.Tests.Commands.Accounts.AccountsCommandContext;

namespace Cli.Tests.Commands.Accounts;

[Collection("Azclips Service Provider Tests")]
public sealed class LogoutCommandTests : IDisposable
{
    private readonly AccountsCommandContext _accounts = new();

    public LogoutCommandTests()
    {
        _accounts.SetupActiveProfile();
        _accounts.Auth.Setup(a => a.LogoutAsync(WorkProfileName, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _accounts.Profiles.Setup(p => p.SetActiveProfileNameAsync(null, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    }

    public void Dispose() => _accounts.Dispose();

    [Fact]
    public async Task RunAsync_LogoutWithActiveProfile_LogsOutActiveProfile()
    {
        await _accounts.RunAsync(["logout"]);

        _accounts.Auth.Verify(a => a.LogoutAsync(WorkProfileName, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RunAsync_LogoutWithActiveProfile_ClearsActiveProfile()
    {
        await _accounts.RunAsync(["logout"]);

        _accounts.Profiles.Verify(p => p.SetActiveProfileNameAsync(null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RunAsync_LogoutWithoutActiveProfile_DoesNotLogOut()
    {
        _accounts.Profiles.Setup(p => p.GetActiveProfileAsync(It.IsAny<CancellationToken>())).ReturnsAsync((Profile?)null);

        await _accounts.RunAsync(["logout"]);

        _accounts.Auth.Verify(a => a.LogoutAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RunAsync_Logout_WritesNothing()
    {
        await _accounts.RunAsync(["logout"]);

        Assert.Empty(_accounts.Output);
    }
}

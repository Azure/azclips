// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Authentication;
using Moq;
using Tests.Common.Stubs;

namespace Cli.Tests;

/// <summary>
/// Proves the fake ARM handler lets the real SubscriptionService answer login's subscription
/// lookups offline, which is what the client-time login benchmark relies on.
/// </summary>
public sealed class FakeArmSubscriptionHandlerTests : IDisposable
{
    private const string SubscriptionId = "33333333-3333-3333-3333-333333333333";
    private readonly FakeArmSubscriptionHandler _arm = new();
    private readonly SubscriptionService _subscriptions;

    public FakeArmSubscriptionHandlerTests() =>
        _subscriptions = new SubscriptionService(new HttpClient(_arm), Mock.Of<ILoggingService>());

    [Fact]
    public async Task ResolveSubscriptionTenantAsync_ReturnsFakeIdentityTenant()
    {
        var tenant = await _subscriptions.ResolveSubscriptionTenantAsync("token", SubscriptionId);

        Assert.Equal(FakeEntraIdentity.Default.TenantId, tenant);
        Assert.Equal($"/subscriptions/{SubscriptionId}", Assert.Single(_arm.Requests));
    }

    [Fact]
    public async Task GetSubscriptionByIdAsync_ReturnsRequestedSubscription()
    {
        var subscription = await _subscriptions.GetSubscriptionByIdAsync("token", SubscriptionId);

        Assert.Equal(SubscriptionId, subscription.SubscriptionId);
    }

    [Fact]
    public async Task ListSubscriptionsAsync_UnsupportedRequest_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _subscriptions.ListSubscriptionsAsync("token"));
    }

    public void Dispose() => _arm.Dispose();
}

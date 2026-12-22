// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Tests.Common.Stubs;

/// <summary>
/// Answers the ARM subscription lookups login makes (tenant resolution and the access check), so
/// the real <c>SubscriptionService</c> runs its request building and parsing with no network. Every
/// subscription is reported as owned by the fake Entra ID's tenant, so login takes the same-tenant path.
/// </summary>
/// <remarks>Anything other than <c>GET /subscriptions/{id}</c> throws.</remarks>
public sealed class FakeArmSubscriptionHandler(FakeEntraIdentity? identity = null) : HttpMessageHandler
{
    public const string ArmHost = "management.azure.com";

    private readonly FakeEntraIdentity _identity = identity ?? FakeEntraIdentity.Default;
    private readonly ConcurrentQueue<string> _requests = new();

    /// <summary>Path of every request received, in order.</summary>
    public IReadOnlyList<string> Requests => [.. _requests];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri
            ?? throw new InvalidOperationException("SubscriptionService sent a request without a URI.");
        _requests.Enqueue(uri.AbsolutePath);

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (request.Method != HttpMethod.Get
            || !string.Equals(uri.Host, ArmHost, StringComparison.OrdinalIgnoreCase)
            || segments is not ["subscriptions", var subscriptionId])
        {
            throw new InvalidOperationException(
                $"Unexpected ARM request: {request.Method} {uri}. Only subscription lookups are answered, " +
                "because a real network call would contaminate a client-time measurement.");
        }

        var body = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["id"] = $"/subscriptions/{subscriptionId}",
            ["subscriptionId"] = subscriptionId,
            ["tenantId"] = _identity.TenantId,
            ["displayName"] = "Benchmark Subscription",
            ["state"] = "Enabled",
        });
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });
    }
}

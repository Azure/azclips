// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net;
using System.Text;
using Core.Abstractions;
using Core.Authentication;
using Core.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Cli.Tests;

public class SubscriptionServiceLookupTests
{
    private const string SubscriptionId = "aaaaaaaa-1111-1111-1111-111111111111";

    [Fact]
    public async Task GetSubscriptionByIdAsync_SendsBearerTokenAndReturnsSubscription()
    {
        var requests = 0;
        using var http = new HttpClient(new StubHandler(request =>
        {
            requests++;
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(
                $"https://management.azure.com/subscriptions/{SubscriptionId}?api-version=2022-12-01",
                request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("unit-test-token", request.Headers.Authorization?.Parameter);
            Assert.True(Guid.TryParse(
                Assert.Single(request.Headers.GetValues(RequestCorrelation.ClientRequestIdHeaderName)), out _));
            return JsonResponse($$"""
                {"subscriptionId":"{{SubscriptionId}}","displayName":"Test subscription","state":"Enabled"}
                """);
        }));
        var service = TestUserAgent.CreateService(http);

        var result = await service.GetSubscriptionByIdAsync("unit-test-token", SubscriptionId);

        Assert.Equal(new SubscriptionInfo(SubscriptionId, "Test subscription", "Enabled"), result);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task ListSubscriptionsAsync_Pagination_SendsDistinctClientRequestIds()
    {
        const string nextLink = "https://management.azure.com/subscriptions?api-version=2022-12-01&$skiptoken=next";
        var requestIds = new List<string>();
        using var http = new HttpClient(new StubHandler(request =>
        {
            var requestId = Assert.Single(request.Headers.GetValues(RequestCorrelation.ClientRequestIdHeaderName));
            Assert.True(Guid.TryParse(requestId, out _));
            requestIds.Add(requestId);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("unit-test-token", request.Headers.Authorization?.Parameter);
            Assert.InRange(requestIds.Count, 1, 2);
            Assert.Equal(
                requestIds.Count == 1
                    ? "https://management.azure.com/subscriptions?api-version=2022-12-01"
                    : nextLink,
                request.RequestUri!.AbsoluteUri);
            return JsonResponse(requestIds.Count == 1
                ? $$"""{"value":[{"subscriptionId":"{{SubscriptionId}}","displayName":"First","state":"Enabled"}],"nextLink":"{{nextLink}}"}"""
                : """{"value":[{"subscriptionId":"bbbbbbbb-2222-2222-2222-222222222222","displayName":"Second","state":"Enabled"}]}""");
        }));
        var service = TestUserAgent.CreateService(http);

        var result = await service.ListSubscriptionsAsync("unit-test-token");

        Assert.Equal(
            [
                new SubscriptionInfo(SubscriptionId, "First", "Enabled"),
                new SubscriptionInfo("bbbbbbbb-2222-2222-2222-222222222222", "Second", "Enabled"),
            ],
            result);
        Assert.Equal(2, requestIds.Count);
        Assert.NotEqual(requestIds[0], requestIds[1]);
    }

    [Fact]
    public async Task GetSubscriptionByIdAsync_OptionalFieldsMissing_ReturnsEmptyStrings()
    {
        using var http = new HttpClient(new StubHandler(_ =>
            JsonResponse($$"""{"subscriptionId":"{{SubscriptionId}}"}""")));
        var service = new SubscriptionService(http, Mock.Of<ILoggingService>(), UserAgentProvider.None);

        var result = await service.GetSubscriptionByIdAsync("unit-test-token", SubscriptionId);

        Assert.Equal(new SubscriptionInfo(SubscriptionId, "", ""), result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task GetSubscriptionByIdAsync_MissingId_RejectsBeforeSendingRequest(string? subscriptionId)
    {
        using var http = new HttpClient(new StubHandler(_ =>
            throw new InvalidOperationException("No request expected.")));
        var service = new SubscriptionService(http, Mock.Of<ILoggingService>(), UserAgentProvider.None);

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetSubscriptionByIdAsync("unit-test-token", subscriptionId!));

        Assert.Equal("subscriptionId", error.ParamName);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task GetSubscriptionByIdAsync_HttpFailure_PropagatesStatus(HttpStatusCode status)
    {
        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(status)));
        var service = new SubscriptionService(http, Mock.Of<ILoggingService>(), UserAgentProvider.None);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.GetSubscriptionByIdAsync("unit-test-token", SubscriptionId));

        Assert.Equal(status, error.StatusCode);
    }

    [Theory]
    [InlineData("null", "Failed to deserialize subscription.")]
    [InlineData("{}", "Subscription ID is missing.")]
    public async Task GetSubscriptionByIdAsync_IncompleteResponse_ReportsError(string body, string expectedMessage)
    {
        using var http = new HttpClient(new StubHandler(_ => JsonResponse(body)));
        var service = new SubscriptionService(http, Mock.Of<ILoggingService>(), UserAgentProvider.None);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GetSubscriptionByIdAsync("unit-test-token", SubscriptionId));

        Assert.Equal(expectedMessage, error.Message);
    }

    [Fact]
    public async Task GetSubscriptionByIdAsync_Cancellation_Propagates()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var http = new HttpClient(new StubHandler(_ => JsonResponse("{}")));
        var service = new SubscriptionService(http, Mock.Of<ILoggingService>(), UserAgentProvider.None);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GetSubscriptionByIdAsync("unit-test-token", SubscriptionId, cancellation.Token));
    }

    [Fact]
    public async Task ListSubscriptionsAsync_ShouldSendHostUserAgent_WhenResolvedFromDi()
    {
        var (provider, http, _, getCapturedUserAgent) = CreateDiSubscriptionProvider();
        using (provider)
        using (http)
        {
            provider.GetRequiredService<IHttpPipelineService>();
            var service = provider.GetRequiredService<ISubscriptionService>();

            await service.ListSubscriptionsAsync("unit-test-token");

            Assert.Equal(TestUserAgent.Expected, getCapturedUserAgent());
        }
    }

    [Fact]
    public async Task ListSubscriptionsAsync_ShouldResolveProductVersionOnce_WhenSharedWithPipeline()
    {
        var (provider, http, version, _) = CreateDiSubscriptionProvider();
        using (provider)
        using (http)
        {
            provider.GetRequiredService<IHttpPipelineService>();
            var service = provider.GetRequiredService<ISubscriptionService>();

            await service.ListSubscriptionsAsync("unit-test-token");

            version.VerifyGet(p => p.ProductVersion, Times.Once);
        }
    }

    [Fact]
    public async Task ListSubscriptionsAsync_ShouldApplyUserAgentToNextLink_WhenPaginating()
    {
        const string nextLink = "https://management.azure.com/subscriptions?api-version=2022-12-01&$skiptoken=next";
        var requests = 0;
        string? secondPageUserAgent = null;
        using var http = new HttpClient(new StubHandler(request =>
        {
            requests++;
            if (requests == 2)
            {
                secondPageUserAgent = request.Headers.UserAgent.ToString();
            }

            return JsonResponse(requests == 1
                ? $$"""{"value":[{"subscriptionId":"{{SubscriptionId}}","displayName":"First","state":"Enabled"}],"nextLink":"{{nextLink}}"}"""
                : """{"value":[]}""");
        }));
        var service = TestUserAgent.CreateService(http);

        await service.ListSubscriptionsAsync("unit-test-token");

        Assert.Equal(TestUserAgent.Expected, secondPageUserAgent);
    }

    [Fact]
    public async Task GetSubscriptionByIdAsync_ShouldApplyUserAgent_WhenProviderSuppliesValue()
    {
        string? capturedUserAgent = null;
        using var http = new HttpClient(new StubHandler(request =>
        {
            capturedUserAgent = request.Headers.UserAgent.ToString();
            return JsonResponse($$"""
                {"subscriptionId":"{{SubscriptionId}}","displayName":"Test subscription","state":"Enabled"}
                """);
        }));
        var service = TestUserAgent.CreateService(http);

        await service.GetSubscriptionByIdAsync("unit-test-token", SubscriptionId);

        Assert.Equal(TestUserAgent.Expected, capturedUserAgent);
    }

    [Fact]
    public async Task ListSubscriptionsAsync_ShouldLeaveUserAgentEmpty_WhenProviderIsNone()
    {
        string? capturedUserAgent = null;
        using var http = new HttpClient(new StubHandler(request =>
        {
            capturedUserAgent = request.Headers.UserAgent.ToString();
            return JsonResponse("""{"value":[]}""");
        }));
        var service = new SubscriptionService(http, Mock.Of<ILoggingService>(), UserAgentProvider.None);

        await service.ListSubscriptionsAsync("unit-test-token");

        Assert.Equal(string.Empty, capturedUserAgent);
    }

    [Fact]
    public async Task ListSubscriptionsAsync_ShouldSendClientRequestId_WhenUserAgentProviderIsNone()
    {
        string[]? capturedRequestIds = null;
        using var http = new HttpClient(new StubHandler(request =>
        {
            capturedRequestIds = request.Headers.TryGetValues(RequestCorrelation.ClientRequestIdHeaderName, out var ids)
                ? [.. ids]
                : [];
            return JsonResponse("""{"value":[]}""");
        }));
        var service = new SubscriptionService(http, Mock.Of<ILoggingService>(), UserAgentProvider.None);

        await service.ListSubscriptionsAsync("unit-test-token");

        var requestId = Assert.Single(capturedRequestIds!);
        Assert.True(Guid.TryParse(requestId, out _));
    }

    private static (ServiceProvider Provider, HttpClient Http, Mock<IProductVersionProvider> Version,
        Func<string?> GetCapturedUserAgent) CreateDiSubscriptionProvider()
    {
        string? capturedUserAgent = null;
        var http = new HttpClient(new StubHandler(request =>
        {
            capturedUserAgent = request.Headers.UserAgent.ToString();
            return JsonResponse("""{"value":[]}""");
        }));
        var version = new Mock<IProductVersionProvider>();
        version.SetupGet(p => p.ProductVersion).Returns("0.0.0-test");
        var services = new ServiceCollection().RegisterRuntimeServices()
            .RegisterAuthenticationServices()
            .AddSingleton(http)
            .AddSingleton(Mock.Of<ILoggingService>())
            .AddSingleton(version.Object)
            .AddSingleton<IUserAgentProvider>(sp => new UserAgentProvider(
                $"AZURECLI/{sp.GetRequiredService<IProductVersionProvider>().ProductVersion} {UserAgentProvider.PreviewProduct}"));
        return (services.BuildServiceProvider(), http, version, () => capturedUserAgent);
    }

    private static HttpResponseMessage JsonResponse(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }
}

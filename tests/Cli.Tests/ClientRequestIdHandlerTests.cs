// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;
using Core.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Cli.Tests;

public class ClientRequestIdHandlerTests
{
    [Fact]
    public async Task HttpAddClientRequestIdStep_ShouldUseRegisteredHandler_WhenCustomHandlerIsRegistered()
    {
        var handler = new Mock<IClientRequestIdHandler>();
        handler.SetupGet(h => h.SendAsync).Returns((request, callback, next) =>
        {
            request.Headers.Add(RequestCorrelation.ClientRequestIdHeaderName, "custom-id");
            return next.SendAsync(request, callback);
        });
        using var provider = new ServiceCollection().RegisterRuntimeServices()
            .AddSingleton(handler.Object)
            .BuildServiceProvider();
        var step = provider.GetRequiredService<IHttpPipelineService>().HttpAddClientRequestIdStep;
        using var request = new HttpRequestMessage();
        var terminal = new SendAsyncTerminalFactory((_, _) => Task.FromResult(new HttpResponseMessage()));

        using var response = await step(request, Mock.Of<IEventPublisher>(), terminal);

        Assert.Equal("custom-id", Assert.Single(request.Headers.GetValues(RequestCorrelation.ClientRequestIdHeaderName)));
    }

    [Fact]
    public async Task HttpPipeline_ShouldReturnSuccessResponse_WhenRetrySucceeds()
    {
        var (provider, pipeline, publisher, _, _) = CreateRetryingPipeline();
        using (provider)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/");

            using var response = await pipeline.SendAsync(request, publisher);

            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task HttpPipeline_ShouldPreserveClientRequestIdAcrossRetries_WhenFirstAttemptFails()
    {
        var (provider, pipeline, publisher, observedIds, _) = CreateRetryingPipeline();
        using (provider)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/");

            using var response = await pipeline.SendAsync(request, publisher);

            Assert.Equal(2, observedIds.Count);
            var firstId = Assert.Single(observedIds[0]);
            var secondId = Assert.Single(observedIds[1]);
            Assert.True(Guid.TryParse(firstId, out _));
            Assert.Equal(firstId, secondId);
        }
    }

    [Fact]
    public async Task HttpPipeline_ShouldOmitUserAgentOnRetry_WhenFirstAttemptFails()
    {
        var (provider, pipeline, publisher, _, observedUserAgents) = CreateRetryingPipeline();
        using (provider)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/");

            using var response = await pipeline.SendAsync(request, publisher);

            // RuntimeExtensions.Clone currently excludes User-Agent on retries.
            Assert.Equal([TestUserAgent.Expected, string.Empty], observedUserAgents);
        }
    }

    private static (ServiceProvider Provider, HttpPipeline Pipeline, IEventPublisher Publisher,
        List<string[]> ObservedIds, List<string> ObservedUserAgents) CreateRetryingPipeline()
    {
        var provider = new ServiceCollection().RegisterRuntimeServices()
            .AddSingleton<IUserAgentProvider>(new UserAgentProvider(TestUserAgent.Expected))
            .BuildServiceProvider();
        var observedIds = new List<string[]>();
        var observedUserAgents = new List<string>();
        var terminal = new SendAsyncTerminalFactory((request, _) =>
        {
            observedIds.Add(request.Headers.TryGetValues(RequestCorrelation.ClientRequestIdHeaderName, out var values)
                ? [.. values]
                : []);
            observedUserAgents.Add(request.Headers.UserAgent.ToString());
            return Task.FromResult(new HttpResponseMessage(
                observedIds.Count == 1 ? System.Net.HttpStatusCode.InternalServerError : System.Net.HttpStatusCode.OK));
        });
        var pipeline = new HttpPipeline(terminal, maxRetry: 1, maxRetryFor429: 0);
        var steps = provider.GetRequiredService<IHttpPipelineService>();
        pipeline.Prepend(steps.HttpAddUserAgentStep);
        pipeline.Prepend(steps.HttpAddClientRequestIdStep);

        var publisher = new Mock<IEventPublisher>();
        publisher.SetReturnsDefault(Task.CompletedTask);
        return (provider, pipeline, publisher.Object, observedIds, observedUserAgents);
    }
}

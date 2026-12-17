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
    public void EnsureClientRequestId_PreservesExistingId()
    {
        using var request = new HttpRequestMessage();
        request.Headers.Add(RequestCorrelation.ClientRequestIdHeaderName, "caller-id");

        RequestCorrelation.EnsureClientRequestId(request);

        Assert.Equal("caller-id",
            Assert.Single(request.Headers.GetValues(RequestCorrelation.ClientRequestIdHeaderName)));
    }

    [Fact]
    public async Task Pipeline_UsesRegisteredClientRequestIdHandlerInsteadOfDefault()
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
    public async Task Pipeline_PreservesRequestIdAcrossRetries()
    {
        using var provider = new ServiceCollection().RegisterRuntimeServices()
            .AddSingleton<IUserAgentProvider>(new UserAgentProvider(TestUserAgent.Expected))
            .BuildServiceProvider();
        var observedIds = new List<string>();
        var observedUserAgents = new List<string>();
        var terminal = new SendAsyncTerminalFactory((request, _) =>
        {
            observedIds.Add(Assert.Single(request.Headers.GetValues(RequestCorrelation.ClientRequestIdHeaderName)));
            observedUserAgents.Add(request.Headers.UserAgent.ToString());
            return Task.FromResult(new HttpResponseMessage(
                observedIds.Count == 1 ? System.Net.HttpStatusCode.InternalServerError : System.Net.HttpStatusCode.OK));
        });
        var pipeline = new HttpPipeline(terminal, maxRetry: 1, maxRetryFor429: 0);
        var steps = provider.GetRequiredService<IHttpPipelineService>();
        pipeline.Prepend(steps.HttpAddUserAgentStep);
        pipeline.Prepend(steps.HttpAddClientRequestIdStep);

        using var request = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/");
        var publisher = new Mock<IEventPublisher>();
        publisher.SetReturnsDefault(Task.CompletedTask);

        using var response = await pipeline.SendAsync(request, publisher.Object);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, observedIds.Count);
        Assert.True(Guid.TryParse(observedIds[0], out _));
        Assert.Equal(observedIds[0], observedIds[1]);
        // RuntimeExtensions.Clone currently excludes User-Agent on retries.
        Assert.Equal([TestUserAgent.Expected, string.Empty], observedUserAgents);
    }
}

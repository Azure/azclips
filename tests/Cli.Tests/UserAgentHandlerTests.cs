// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;
using Core.Runtime;
using Core.Runtime.Handler;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Cli.Tests;

public class UserAgentHandlerTests
{
    [Fact]
    public async Task SendAsync_ShouldReturnResponseFromNextStep_WhenHandlerExecutes()
    {
        var handler = new UserAgentHandler(new UserAgentProvider(TestUserAgent.Expected));
        using var request = new HttpRequestMessage();
        using var expectedResponse = new HttpResponseMessage(System.Net.HttpStatusCode.Accepted);
        var publisher = Mock.Of<IEventPublisher>();
        var next = new Mock<ISendAsync>();
        next.Setup(s => s.SendAsync(request, publisher)).ReturnsAsync(expectedResponse);

        var response = await handler.SendAsync(request, publisher, next.Object);

        Assert.Same(expectedResponse, response);
    }

    [Fact]
    public async Task RegisterRuntimeServices_ShouldLeaveUserAgentHeaderAbsent_WhenNoHostProviderIsRegistered()
    {
        using var provider = new ServiceCollection().RegisterRuntimeServices().BuildServiceProvider();
        var step = provider.GetRequiredService<IHttpPipelineService>().HttpAddUserAgentStep;
        using var request = new HttpRequestMessage();
        var terminal = new SendAsyncTerminalFactory((_, _) => Task.FromResult(new HttpResponseMessage()));

        using var response = await step(request, Mock.Of<IEventPublisher>(), terminal);

        Assert.False(request.Headers.Contains("User-Agent"));
    }

    [Theory]
    [InlineData("1.2.3", "MyTool/1 AZURECLI/1.2.3 azclips/public-preview")]
    [InlineData("1.2.3;bad", "MyTool/1 AZURECLI/1.2.3;bad azclips/public-preview")]
    [InlineData(null, "MyTool/1")]
    public async Task HttpAddUserAgentStep_ShouldApplyUserAgent_WhenProviderIsConfigured(string? cliVersion, string expected)
    {
        using var provider = CreateProvider(cliVersion);
        var step = provider.GetRequiredService<IHttpPipelineService>().HttpAddUserAgentStep;
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd("MyTool/1");
        string? observedUserAgent = null;
        var terminal = new SendAsyncTerminalFactory((req, _) =>
        {
            observedUserAgent = string.Join(" ", req.Headers.GetValues("User-Agent"));
            return Task.FromResult(new HttpResponseMessage());
        });

        using var response = await step(request, Mock.Of<IEventPublisher>(), terminal);

        Assert.Equal(expected, observedUserAgent);
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.2.3;bad")]
    [InlineData(null)]
    public async Task HttpAddUserAgentStep_ShouldNotAddClientRequestId_WhenInvoked(string? cliVersion)
    {
        using var provider = CreateProvider(cliVersion);
        var step = provider.GetRequiredService<IHttpPipelineService>().HttpAddUserAgentStep;
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd("MyTool/1");
        var hasClientRequestId = false;
        var terminal = new SendAsyncTerminalFactory((req, _) =>
        {
            hasClientRequestId = req.Headers.Contains(RequestCorrelation.ClientRequestIdHeaderName);
            return Task.FromResult(new HttpResponseMessage());
        });

        using var response = await step(request, Mock.Of<IEventPublisher>(), terminal);

        Assert.False(hasClientRequestId);
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.2.3;bad")]
    [InlineData(null)]
    public async Task HttpAddUserAgentStep_ShouldForwardRequestOnce_WhenInvoked(string? cliVersion)
    {
        using var provider = CreateProvider(cliVersion);
        var step = provider.GetRequiredService<IHttpPipelineService>().HttpAddUserAgentStep;
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd("MyTool/1");
        var publisher = Mock.Of<IEventPublisher>();
        var next = new Mock<ISendAsync>();
        next.Setup(s => s.SendAsync(request, publisher)).ReturnsAsync(new HttpResponseMessage());

        using var response = await step(request, publisher, next.Object);

        next.Verify(s => s.SendAsync(request, publisher), Times.Once);
    }

    [Fact]
    public async Task HttpPipeline_ShouldUseRegisteredUserAgentHandler_WhenCustomHandlerIsRegistered()
    {
        var handler = new Mock<IUserAgentHandler>();
        handler.SetupGet(h => h.SendAsync).Returns((request, callback, next) =>
        {
            request.Headers.UserAgent.ParseAdd("Custom/1");
            return next.SendAsync(request, callback);
        });
        using var provider = CreatePipelineProviderWithCustomUserAgentHandler(handler.Object);
        var pipeline = CreatePipeline(provider);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/");

        using var response = await pipeline.SendAsync(request, Mock.Of<IEventPublisher>());

        Assert.Equal("Custom/1", request.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task HttpPipeline_ShouldStampClientRequestIdBeforeUserAgentHandler_WhenCustomHandlerIsRegistered()
    {
        string[]? observedIds = null;
        var handler = new Mock<IUserAgentHandler>();
        handler.SetupGet(h => h.SendAsync).Returns((request, callback, next) =>
        {
            observedIds = request.Headers.TryGetValues(RequestCorrelation.ClientRequestIdHeaderName, out var values)
                ? [.. values]
                : [];
            request.Headers.UserAgent.ParseAdd("Custom/1");
            return next.SendAsync(request, callback);
        });
        using var provider = CreatePipelineProviderWithCustomUserAgentHandler(handler.Object);
        var pipeline = CreatePipeline(provider);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/");

        using var response = await pipeline.SendAsync(request, Mock.Of<IEventPublisher>());

        var requestId = Assert.Single(observedIds!);
        Assert.True(Guid.TryParse(requestId, out _));
    }

    private static ServiceProvider CreateProvider(string? cliVersion)
    {
        var services = new ServiceCollection().RegisterRuntimeServices();
        if (cliVersion is not null)
        {
            services.AddSingleton<IUserAgentProvider>(
                new UserAgentProvider($"AZURECLI/{cliVersion} {UserAgentProvider.PreviewProduct}"));
        }

        return services.BuildServiceProvider();
    }

    private static ServiceProvider CreatePipelineProviderWithCustomUserAgentHandler(IUserAgentHandler handler) =>
        new ServiceCollection().RegisterRuntimeServices()
            .AddSingleton<IUserAgentProvider>(new UserAgentProvider("Default/1"))
            .AddSingleton(handler)
            .BuildServiceProvider();

    private static HttpPipeline CreatePipeline(IServiceProvider provider)
    {
        var steps = provider.GetRequiredService<IHttpPipelineService>();
        var terminal = new SendAsyncTerminalFactory((_, _) => Task.FromResult(new HttpResponseMessage()));
        var pipeline = new HttpPipeline(terminal);
        pipeline.Prepend(steps.HttpAddUserAgentStep);
        pipeline.Prepend(steps.HttpAddClientRequestIdStep);
        return pipeline;
    }
}

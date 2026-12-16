// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Cli.Tests;

public class RequestHeadersTests
{
    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.2.3;bad")]
    public void EnsureHeaders_PreservesCallerIdAndAppendsHostOnlyOnce(string version)
    {
        var userAgent = RequestHeaders.CreateUserAgent(new ClientMetadata(ClientType.CLI, "test-app-id"),
            Mock.Of<IProductVersionProvider>(p => p.ProductVersion == version));
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd("MyTool/1");
        request.Headers.Add(RequestHeaders.ClientRequestIdHeaderName, "caller-id");

        RequestHeaders.EnsureHeaders(request, userAgent);
        RequestHeaders.EnsureHeaders(request, userAgent);

        Assert.Equal("caller-id", Assert.Single(request.Headers.GetValues(RequestHeaders.ClientRequestIdHeaderName)));
        Assert.Equal($"MyTool/1 AZURECLI/{version} azclips/public-preview",
            string.Join(" ", request.Headers.GetValues("User-Agent")));
    }

    [Theory]
    [InlineData(ClientType.CLI, "1.2.3", "MyTool/1 AZURECLI/1.2.3 azclips/public-preview")]
    [InlineData(ClientType.PowerShell, "2.0", "MyTool/1 AzurePowershell/2.0 azclips/public-preview")]
    [InlineData(ClientType.CLI, "1.2.3;bad", "MyTool/1 AZURECLI/1.2.3;bad azclips/public-preview")]
    [InlineData(ClientType.TUI, "1.2.3", "MyTool/1")]
    public async Task Pipeline_AppliesHeadersAndForwardsOnce(ClientType host, string version, string expected)
    {
        using var provider = CreateProvider(host, version);
        var step = provider.GetRequiredService<IHttpPipelineService>().HttpAddRequestHeadersStep;
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd("MyTool/1");
        var publisher = Mock.Of<IEventPublisher>();
        var next = new Mock<ISendAsync>();
        next.Setup(s => s.SendAsync(request, publisher))
            .Callback(() =>
            {
                Assert.True(Guid.TryParse(Assert.Single(request.Headers.GetValues(RequestHeaders.ClientRequestIdHeaderName)), out _));
                Assert.Equal(expected, string.Join(" ", request.Headers.GetValues("User-Agent")));
            })
            .ReturnsAsync(new HttpResponseMessage());

        using var response = await step(request, publisher, next.Object);

        next.Verify(s => s.SendAsync(request, publisher), Times.Once);
    }

    [Fact]
    public async Task Pipeline_PreservesRequestIdAcrossRetries()
    {
        using var provider = CreateProvider(ClientType.CLI, "0.0.0-test");
        var observedIds = new List<string>();
        var observedUserAgents = new List<string>();
        var terminal = new SendAsyncTerminalFactory((request, _) =>
        {
            observedIds.Add(Assert.Single(request.Headers.GetValues(RequestHeaders.ClientRequestIdHeaderName)));
            observedUserAgents.Add(request.Headers.UserAgent.ToString());
            return Task.FromResult(new HttpResponseMessage(
                observedIds.Count == 1 ? System.Net.HttpStatusCode.InternalServerError : System.Net.HttpStatusCode.OK));
        });
        var pipeline = new HttpPipeline(terminal, maxRetry: 1, maxRetryFor429: 0);
        pipeline.Prepend(provider.GetRequiredService<IHttpPipelineService>().HttpAddRequestHeadersStep);

        using var request = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/");
        var publisher = new Mock<IEventPublisher>();
        publisher.SetReturnsDefault(Task.CompletedTask);

        using var response = await pipeline.SendAsync(request, publisher.Object);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, observedIds.Count);
        Assert.True(Guid.TryParse(observedIds[0], out _));
        Assert.Equal(observedIds[0], observedIds[1]);
        // Retry clones intentionally omit the User-Agent.
        Assert.Equal([TestUserAgent.Expected, string.Empty], observedUserAgents);
    }

    private static ServiceProvider CreateProvider(ClientType host, string version) =>
        new ServiceCollection().RegisterRuntimeServices()
            .AddSingleton(new ClientMetadata(host, "test-app-id"))
            .AddSingleton(Mock.Of<IProductVersionProvider>(p => p.ProductVersion == version))
            .BuildServiceProvider();
}

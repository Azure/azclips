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
    [Fact]
    public void EnsureClientRequestId_PreservesExistingId()
    {
        using var request = new HttpRequestMessage();
        request.Headers.Add(RequestHeaders.ClientRequestIdHeaderName, "caller-id");

        RequestHeaders.EnsureClientRequestId(request);

        Assert.Equal("caller-id",
            Assert.Single(request.Headers.GetValues(RequestHeaders.ClientRequestIdHeaderName)));
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.2.3;bad")]
    public void EnsureUserAgent_AppendsHostOnlyOnce(string version)
    {
        var userAgent = $"AZURECLI/{version} {RequestHeaders.PreviewProduct}";
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd("MyTool/1");

        RequestHeaders.EnsureUserAgent(request, userAgent);
        RequestHeaders.EnsureUserAgent(request, userAgent);

        Assert.Equal($"MyTool/1 {userAgent}",
            string.Join(" ", request.Headers.GetValues("User-Agent")));
    }

    [Theory]
    [InlineData("1.2.3", "MyTool/1 AZURECLI/1.2.3 azclips/public-preview")]
    [InlineData("1.2.3;bad", "MyTool/1 AZURECLI/1.2.3;bad azclips/public-preview")]
    [InlineData(null, "MyTool/1")]
    public async Task Pipeline_AppliesHeadersAndForwardsOnce(string? cliVersion, string expected)
    {
        using var provider = CreateProvider(cliVersion);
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
        using var provider = CreateProvider("0.0.0-test");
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

    private static ServiceProvider CreateProvider(string? cliVersion)
    {
        var services = new ServiceCollection().RegisterRuntimeServices();
        if (cliVersion is not null)
        {
            services.AddSingleton(Mock.Of<IProductVersionProvider>(p => p.ProductVersion == cliVersion));
            Core.Cli.Program.RegisterUserAgent(services);
        }

        return services.BuildServiceProvider();
    }
}

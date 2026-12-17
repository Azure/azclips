// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;
using Core.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Cli.Tests;

public class UserAgentHandlerTests
{
    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.2.3;bad")]
    public void EnsureUserAgent_AppendsHostOnlyOnce(string version)
    {
        var userAgent = $"AZURECLI/{version} {RequestUserAgent.PreviewProduct}";
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd("MyTool/1");

        RequestUserAgent.EnsureUserAgent(request, userAgent);
        RequestUserAgent.EnsureUserAgent(request, userAgent);

        Assert.Equal($"MyTool/1 {userAgent}",
            string.Join(" ", request.Headers.GetValues("User-Agent")));
    }

    [Theory]
    [InlineData("1.2.3", "MyTool/1 AZURECLI/1.2.3 azclips/public-preview")]
    [InlineData("1.2.3;bad", "MyTool/1 AZURECLI/1.2.3;bad azclips/public-preview")]
    [InlineData(null, "MyTool/1")]
    public async Task UserAgentStep_AppliesOnlyUserAgentAndForwardsOnce(string? cliVersion, string expected)
    {
        using var provider = CreateProvider(cliVersion);
        var step = provider.GetRequiredService<IHttpPipelineService>().HttpAddUserAgentStep;
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd("MyTool/1");
        var publisher = Mock.Of<IEventPublisher>();
        var next = new Mock<ISendAsync>();
        next.Setup(s => s.SendAsync(request, publisher))
            .Callback(() =>
            {
                Assert.False(request.Headers.Contains(RequestCorrelation.ClientRequestIdHeaderName));
                Assert.Equal(expected, string.Join(" ", request.Headers.GetValues("User-Agent")));
            })
            .ReturnsAsync(new HttpResponseMessage());

        using var response = await step(request, publisher, next.Object);

        next.Verify(s => s.SendAsync(request, publisher), Times.Once);
    }

    [Fact]
    public async Task Pipeline_CanReplaceUserAgentHandlerWithoutLosingCorrelation()
    {
        var handler = new Mock<IUserAgentHandler>();
        handler.SetupGet(h => h.SendAsync).Returns((request, callback, next) =>
        {
            Assert.True(Guid.TryParse(Assert.Single(request.Headers.GetValues(RequestCorrelation.ClientRequestIdHeaderName)), out _));
            request.Headers.UserAgent.ParseAdd("Custom/1");
            return next.SendAsync(request, callback);
        });
        using var provider = new ServiceCollection().RegisterRuntimeServices()
            .AddSingleton<IUserAgentProvider>(new UserAgentProvider("Default/1"))
            .AddSingleton(handler.Object)
            .BuildServiceProvider();
        var steps = provider.GetRequiredService<IHttpPipelineService>();
        var terminal = new SendAsyncTerminalFactory((_, _) => Task.FromResult(new HttpResponseMessage()));
        var pipeline = new HttpPipeline(terminal);
        pipeline.Prepend(steps.HttpAddUserAgentStep);
        pipeline.Prepend(steps.HttpAddClientRequestIdStep);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/");

        using var response = await pipeline.SendAsync(request, Mock.Of<IEventPublisher>());

        Assert.Equal("Custom/1", request.Headers.UserAgent.ToString());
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

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Cli.Tests;

public class RequestUserAgentTests
{
    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.2.3;bad")]
    public void EnsureUserAgent_OnlyAddsCompleteValueOnce(string version)
    {
        var userAgent = new RequestUserAgent(new ClientMetadata(ClientType.CLI, "test-app-id"),
            Mock.Of<IProductVersionProvider>(p => p.ProductVersion == version));
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd("MyTool/1");

        userAgent.EnsureUserAgent(request);
        userAgent.EnsureUserAgent(request);

        Assert.Equal($"MyTool/1 AZURECLI/{version} azclips/public-preview",
            string.Join(" ", request.Headers.GetValues("User-Agent")));
    }

    [Theory]
    [InlineData(ClientType.CLI, "1.2.3", "MyTool/1 AZURECLI/1.2.3 azclips/public-preview")]
    [InlineData(ClientType.PowerShell, "2.0", "MyTool/1 AzurePowershell/2.0 azclips/public-preview")]
    [InlineData(ClientType.CLI, "1.2.3;bad", "MyTool/1 AZURECLI/1.2.3;bad azclips/public-preview")]
    [InlineData(ClientType.TUI, "1.2.3", "MyTool/1")]
    public async Task Pipeline_AppendsHostUserAgentAndForwardsOnce(ClientType host, string version, string expected)
    {
        var services = new ServiceCollection().RegisterRuntimeServices();
        services.AddSingleton(new ClientMetadata(host, "test-app-id"));
        services.AddSingleton(Mock.Of<IProductVersionProvider>(p => p.ProductVersion == version));
        using var provider = services.BuildServiceProvider();
        var step = provider.GetRequiredService<IHttpPipelineService>().HttpAddUserAgentStep;
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd("MyTool/1");
        var publisher = Mock.Of<IEventPublisher>();
        var next = new Mock<ISendAsync>();
        next.Setup(s => s.SendAsync(request, publisher))
            .Callback(() => Assert.Equal(expected, string.Join(" ", request.Headers.GetValues("User-Agent"))))
            .ReturnsAsync(new HttpResponseMessage());

        using var response = await step(request, publisher, next.Object);

        next.Verify(s => s.SendAsync(request, publisher), Times.Once);
    }
}

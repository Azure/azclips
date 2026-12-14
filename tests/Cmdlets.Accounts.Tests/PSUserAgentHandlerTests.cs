// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Microsoft.Azure.Azclips.Cmdlets.Accounts;
using Moq;

namespace Cmdlets.Accounts.Tests;

public class PSUserAgentHandlerTests
{
    private static PSUserAgentHandler CreateHandler(string version)
    {
        var assemblyLoading = new Mock<IAssemblyLoadingService>();
        assemblyLoading.Setup(service => service.GetProductVersion()).Returns(version);
        return new PSUserAgentHandler(assemblyLoading.Object);
    }

    [Fact]
    public void Apply_SetsPowerShellUserAgentHeader()
    {
        var handler = CreateHandler("1.2.3");
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/");

        handler.Apply(request);

        Assert.Equal("AzurePowershell/1.2.3 azclips/public-preview", request.Headers.UserAgent.ToString());
    }

    [Fact]
    public void Apply_UnparseableVersion_FallsBackToUnvalidatedHeader()
    {
        var handler = CreateHandler("1.2.3;bad");
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/");

        handler.Apply(request);

        Assert.Equal("AzurePowershell/1.2.3;bad azclips/public-preview", string.Join(" ", request.Headers.GetValues("User-Agent")));
    }

    [Fact]
    public async Task SendAsync_SetsPowerShellUserAgentHeader()
    {
        var handler = CreateHandler("1.2.3");
        string? capturedUserAgent = null;
        var next = new Mock<ISendAsync>();
        next.Setup(sender => sender.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()))
            .Callback<HttpRequestMessage, IEventPublisher>((req, _) => capturedUserAgent = req.Headers.UserAgent.ToString())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK));
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/");

        using var _ = await handler.SendAsync(request, Mock.Of<IEventPublisher>(), next.Object);

        Assert.Equal("AzurePowershell/1.2.3 azclips/public-preview", capturedUserAgent);
    }

    [Fact]
    public async Task SendAsync_ForwardsCallbackToNext()
    {
        var handler = CreateHandler("1.2.3");
        var publisher = Mock.Of<IEventPublisher>();
        IEventPublisher? forwardedPublisher = null;
        var next = new Mock<ISendAsync>();
        next.Setup(sender => sender.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()))
            .Callback<HttpRequestMessage, IEventPublisher>((_, callback) => forwardedPublisher = callback)
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK));
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://management.azure.com/");

        using var _ = await handler.SendAsync(request, publisher, next.Object);

        Assert.Same(publisher, forwardedPublisher);
    }
}

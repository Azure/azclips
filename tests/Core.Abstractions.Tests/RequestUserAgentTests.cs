// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Abstractions.Tests;

public class RequestUserAgentTests
{
    [Fact]
    public void EnsureUserAgent_ShouldThrowArgumentNullException_WhenRequestIsNull()
    {
        Action act = () => RequestUserAgent.EnsureUserAgent(null!, "AZURECLI/1.2.3 azclips/public-preview");

        Assert.Throws<ArgumentNullException>("request", act);
    }

    [Fact]
    public void EnsureUserAgent_ShouldLeaveHeaderAbsent_WhenUserAgentIsNull()
    {
        using var request = new HttpRequestMessage();

        RequestUserAgent.EnsureUserAgent(request, null);

        Assert.False(request.Headers.Contains("User-Agent"));
    }

    [Theory]
    [InlineData("AZURECLI/1.2.3 azclips/public-preview")]
    [InlineData("AZURECLI/1.2.3;bad azclips/public-preview")]
    public void EnsureUserAgent_ShouldSetHeader_WhenRequestHasNoUserAgent(string userAgent)
    {
        using var request = new HttpRequestMessage();

        RequestUserAgent.EnsureUserAgent(request, userAgent);

        Assert.Equal(userAgent, string.Join(" ", request.Headers.GetValues("User-Agent")));
    }

    [Theory]
    [InlineData("AZURECLI/1.2.3 azclips/public-preview")]
    [InlineData("AZURECLI/1.2.3;bad azclips/public-preview")]
    public void EnsureUserAgent_ShouldAppendToExistingHeader_WhenHostProductIsAbsent(string userAgent)
    {
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd("MyTool/1");

        RequestUserAgent.EnsureUserAgent(request, userAgent);

        Assert.Equal($"MyTool/1 {userAgent}", string.Join(" ", request.Headers.GetValues("User-Agent")));
    }

    [Theory]
    [InlineData("AZURECLI/1.2.3 azclips/public-preview")]
    [InlineData("AZURECLI/1.2.3;bad azclips/public-preview")]
    public void EnsureUserAgent_ShouldNotDuplicateHeader_WhenUserAgentIsAlreadyPresent(string userAgent)
    {
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd("MyTool/1");
        request.Headers.TryAddWithoutValidation("User-Agent", userAgent);

        RequestUserAgent.EnsureUserAgent(request, userAgent);

        Assert.Equal($"MyTool/1 {userAgent}", string.Join(" ", request.Headers.GetValues("User-Agent")));
    }

    [Theory]
    [InlineData("AzurePowershell/1.0 azclips/public-preview")]
    [InlineData("Tool/1 (using AZURECLI/1.2.3 azclips/public-preview here)")]
    public void EnsureUserAgent_ShouldAppendUserAgent_WhenHostProductPairIsAbsent(string existing)
    {
        const string userAgent = "AZURECLI/1.2.3 azclips/public-preview";
        using var request = new HttpRequestMessage();
        request.Headers.UserAgent.ParseAdd(existing);

        RequestUserAgent.EnsureUserAgent(request, userAgent);

        Assert.Equal($"{existing} {userAgent}", string.Join(" ", request.Headers.GetValues("User-Agent")));
    }
}

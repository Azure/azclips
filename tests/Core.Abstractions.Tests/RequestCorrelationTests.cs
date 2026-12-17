// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Abstractions.Tests;

public class RequestCorrelationTests
{
    [Fact]
    public void EnsureClientRequestId_ShouldPreserveExistingId_WhenHeaderIsAlreadyPresent()
    {
        using var request = new HttpRequestMessage();
        request.Headers.Add(RequestCorrelation.ClientRequestIdHeaderName, "caller-id");

        RequestCorrelation.EnsureClientRequestId(request);

        Assert.Equal(["caller-id"], request.Headers.GetValues(RequestCorrelation.ClientRequestIdHeaderName));
    }
}

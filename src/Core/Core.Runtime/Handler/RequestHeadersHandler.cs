// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;

namespace Core.Runtime.Handler;

public sealed class RequestHeadersHandler(ClientMetadata clientMetadata, IProductVersionProvider versionProvider)
    : IRequestHeadersHandler
{
    private readonly string? _userAgent = RequestHeaders.CreateUserAgent(clientMetadata, versionProvider);

    public SendAsyncStep SendAsync => (request, callback, next) =>
    {
        EnsureHeaders(request);
        return next.SendAsync(request, callback);
    };

    public void EnsureHeaders(HttpRequestMessage request) =>
        RequestHeaders.EnsureHeaders(request, _userAgent);
}

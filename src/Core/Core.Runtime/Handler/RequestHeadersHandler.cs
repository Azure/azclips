// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;

namespace Core.Runtime.Handler;

public sealed class RequestHeadersHandler(IUserAgentProvider userAgentProvider) : IRequestHeadersHandler
{
    public SendAsyncStep SendAsync => (request, callback, next) =>
    {
        RequestHeaderStamping.EnsureClientRequestId(request);
        RequestHeaderStamping.EnsureUserAgent(request, userAgentProvider.UserAgent);
        return next.SendAsync(request, callback);
    };
}

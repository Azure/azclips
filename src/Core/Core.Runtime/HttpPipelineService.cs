// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;

namespace Core.Runtime;

public class HttpPipelineService(
    IHttpTerminateHandler httpTerminateHandler,
    ITracingInterceptor tracingInterceptor,
    RequestUserAgent userAgent,
    IClientRequestIdHandler clientRequestIdHandler) : IHttpPipelineService
{
    public SendAsyncStep HttpPipelineTerminatingStep => httpTerminateHandler.SendAsync;
    public SendAsyncStep HttpRequestMessageTracingStep => tracingInterceptor.SendAsync;
    public SendAsyncStep HttpAddClientRequestIdStep => clientRequestIdHandler.SendAsync;

    public SendAsyncStep HttpAddUserAgentStep => (request, callback, next) =>
    {
        userAgent.EnsureUserAgent(request);
        return next.SendAsync(request, callback);
    };
}
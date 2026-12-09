// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net;
using System.Text;
using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;

namespace Benchmark.Stubs;

internal sealed class StubHttpTerminateHandler : IHttpTerminateHandler
{
    public StubHttpTerminateHandler(BenchmarkFixture fixture)
    {
        SendAsync = (request, _, _) =>
        {
            if (!fixture.TryGetBody(request, out var body))
            {
                throw new InvalidOperationException(
                    $"Benchmark fixture '{fixture.FilePath}' has no entry for '{BenchmarkFixture.KeyFor(request)}'.");
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
            // TODO: Fixtures hold bodies only; add per-response headers to the fixture format when a benchmark needs them.
            response.Headers.TryAddWithoutValidation("Retry-After", "0");
            return Task.FromResult(response);
        };
    }

    public SendAsyncStep SendAsync { get; }
}

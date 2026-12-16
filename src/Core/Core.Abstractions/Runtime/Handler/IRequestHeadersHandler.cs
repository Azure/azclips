// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Abstractions.Runtime.Handler;

public interface IRequestHeadersHandler
{
    SendAsyncStep SendAsync { get; }

    /// <summary>Applies standard headers to requests sent outside the HTTP pipeline.</summary>
    void EnsureHeaders(HttpRequestMessage request);
}

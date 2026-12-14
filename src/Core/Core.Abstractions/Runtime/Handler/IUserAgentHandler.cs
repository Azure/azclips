// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Abstractions.Runtime.Handler;

public interface IUserAgentHandler
{
    /// <summary>
    /// Stamps the User-Agent header on an outgoing HTTP request.
    /// </summary>
    void Apply(HttpRequestMessage request);

    /// <summary>
    /// Pipeline step that stamps the User-Agent header on outgoing HTTP requests.
    /// </summary>
    SendAsyncStep SendAsync { get; }
}

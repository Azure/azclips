// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Abstractions.Runtime.Handler;

namespace Microsoft.Azure.Azclips.Cmdlets.Accounts;

/// <summary>
/// PowerShell-specific User-Agent handler that stamps
/// <c>AzurePowershell/{version} azclips/public-preview</c> on every outgoing ARM request.
/// </summary>
public class PSUserAgentHandler : IUserAgentHandler
{
    private readonly string _userAgent;

    public PSUserAgentHandler(IAssemblyLoadingService assemblyLoadingService)
    {
        _userAgent = $"AzurePowershell/{assemblyLoadingService.GetProductVersion()} azclips/public-preview";
    }

    public void Apply(HttpRequestMessage request)
    {
        if (!request.Headers.UserAgent.TryParseAdd(_userAgent))
        {
            request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
        }
    }

    public SendAsyncStep SendAsync => (request, callback, next) =>
    {
        Apply(request);
        return next.SendAsync(request, callback);
    };

}

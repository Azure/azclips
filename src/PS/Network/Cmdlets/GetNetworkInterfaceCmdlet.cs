// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Management.Automation;
using Core.Abstractions;
using Core.DependencyInjection;
using Microsoft.Azure.Azclips.Cmdlets.Common;

namespace Microsoft.Azure.Azclips.Cmdlets.Network;

[Cmdlet(VerbsCommon.Get, "AzNetworkInterface", DefaultParameterSetName = "List")]
[OutputType("Microsoft.Azure.Azclips.Extensions.Network.Models.NetworkInterface")]
public class GetNetworkInterfaceCmdlet : PSCmdlet
{
    private readonly CancellationTokenSource _cts = new();
    private OutputStreams streams = null!;
    private IEngine engine = null!;

    [Parameter(ParameterSetName = "List")]
    [Parameter(ParameterSetName = "Get")]
    public string SubscriptionId { get; set; } = "";

    [Parameter(ParameterSetName = "List")]
    [Parameter(ParameterSetName = "Get", Mandatory = true)]
    public string ResourceGroupName { get; set; } = "";

    [Parameter(ParameterSetName = "Get", Mandatory = true)]
    [Alias("ResourceName")]
    public string Name { get; set; } = "";

    [Parameter(ParameterSetName = "Get")]
    public string? ExpandResource { get; set; }

    [Parameter]
    public string? Profile { get; set; }

    protected override void BeginProcessing()
    {
        streams = CmdletOutputStreamsFactory.Create(this, "NetworkInterfaceError", ErrorCategory.NotSpecified, enumerateOutput: true);
        engine = AzclipsServiceProvider.GetRequiredService<IEngine>();
    }

    protected override void ProcessRecord() => this.Run(
        engine,
        $"Get-AzNetworkInterface_{ParameterSetName}",
        this.GivenArguments(
            (nameof(SubscriptionId), SubscriptionId),
            (nameof(ResourceGroupName), ResourceGroupName),
            (nameof(Name), Name),
            (nameof(ExpandResource), ExpandResource),
            (nameof(Profile), Profile)),
        streams,
        _cts.Token);

    protected override void EndProcessing() => _cts.Dispose();

    protected override void StopProcessing() => _cts.Cancel();
}

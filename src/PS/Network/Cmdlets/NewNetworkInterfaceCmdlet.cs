// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections;
using System.Management.Automation;
using Core.Abstractions;
using Core.DependencyInjection;
using Microsoft.Azure.Azclips.Cmdlets.Common;

namespace Microsoft.Azure.Azclips.Cmdlets.Network;

[Cmdlet(VerbsCommon.New, "AzNetworkInterface", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType("Microsoft.Azure.Azclips.Extensions.Network.Models.NetworkInterface")]
public class NewNetworkInterfaceCmdlet : PSCmdlet
{
    private readonly CancellationTokenSource _cts = new();
    private OutputStreams streams = null!;
    private IEngine engine = null!;

    [Parameter(Mandatory = true)]
    [Alias("ResourceName")]
    public string Name { get; set; } = "";

    [Parameter(Mandatory = true)]
    [ValidateNotNullOrWhiteSpace]
    public string Location { get; set; } = "";

    [Parameter(Mandatory = true)]
    public string ResourceGroupName { get; set; } = "";

    [Parameter(Mandatory = true)]
    public string SubnetId { get; set; } = "";

    [Parameter]
    public string SubscriptionId { get; set; } = "";

    [Parameter]
    public string? PublicIpAddressId { get; set; }

    [Parameter]
    public string? NetworkSecurityGroupId { get; set; }

    [Parameter]
    public string? PrivateIpAddress { get; set; }

    [Parameter]
    public string? IpConfigurationName { get; set; }

    [Parameter]
    [Alias("DnsServers")]
    public string[]? DnsServer { get; set; }

    [Parameter]
    public string? InternalDnsNameLabel { get; set; }

    [Parameter]
    public SwitchParameter EnableAcceleratedNetworking { get; set; }

    [Parameter]
    public SwitchParameter EnableIPForwarding { get; set; }

    [Parameter]
    public string? EdgeZone { get; set; }

    [Parameter]
    [Alias("Tags")]
    public Hashtable? Tag { get; set; }

    [Parameter]
    public string? Profile { get; set; }

    protected override void BeginProcessing()
    {
        streams = CmdletOutputStreamsFactory.Create(this, "NetworkInterfaceError", ErrorCategory.NotSpecified);
        engine = AzclipsServiceProvider.GetRequiredService<IEngine>();
    }

    protected override void ProcessRecord()
    {
        if (!ShouldProcess($"Network interface '{Name}' in resource group '{ResourceGroupName}'", "Create"))
        {
            return;
        }

        this.Run(
            engine,
            "New-AzNetworkInterface",
            this.GivenArguments(
                (nameof(Name), Name),
                (nameof(Location), Location),
                (nameof(ResourceGroupName), ResourceGroupName),
                (nameof(SubnetId), SubnetId),
                (nameof(SubscriptionId), SubscriptionId),
                (nameof(PublicIpAddressId), PublicIpAddressId),
                (nameof(NetworkSecurityGroupId), NetworkSecurityGroupId),
                (nameof(PrivateIpAddress), PrivateIpAddress),
                (nameof(IpConfigurationName), IpConfigurationName),
                (nameof(DnsServer), NetworkCmdletArgumentConverter.ToList(DnsServer)),
                (nameof(InternalDnsNameLabel), InternalDnsNameLabel),
                (nameof(EnableAcceleratedNetworking), EnableAcceleratedNetworking),
                (nameof(EnableIPForwarding), EnableIPForwarding),
                (nameof(EdgeZone), EdgeZone),
                (nameof(Tag), NetworkCmdletArgumentConverter.ToKeyValueList(Tag, nameof(Tag))),
                (nameof(Profile), Profile)),
            streams,
            _cts.Token);
    }

    protected override void EndProcessing() => _cts.Dispose();

    protected override void StopProcessing() => _cts.Cancel();
}

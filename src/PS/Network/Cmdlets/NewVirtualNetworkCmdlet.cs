// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections;
using System.Management.Automation;
using Core.Abstractions;
using Core.DependencyInjection;
using Microsoft.Azure.Azclips.Cmdlets.Common;

namespace Microsoft.Azure.Azclips.Cmdlets.Network;

[Cmdlet(VerbsCommon.New, "AzVirtualNetwork", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType("Microsoft.Azure.Azclips.Extensions.Network.Models.VirtualNetwork")]
public class NewVirtualNetworkCmdlet : PSCmdlet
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

    [Parameter]
    public string SubscriptionId { get; set; } = "";

    [Parameter]
    [Alias("AddressPrefixes")]
    public string[]? AddressPrefix { get; set; }

    [Parameter]
    [Alias("Subnets")]
    public object[]? Subnet { get; set; }

    [Parameter]
    public string[]? SubnetNames { get; set; }

    [Parameter]
    public string[][]? SubnetAddressPrefixes { get; set; }

    [Parameter]
    [Alias("DnsServers")]
    public string[]? DnsServer { get; set; }

    [Parameter]
    [Alias("Tags")]
    public Hashtable? Tag { get; set; }

    [Parameter]
    public SwitchParameter EnableDdosProtection { get; set; }

    [Parameter]
    public string? DdosProtectionPlanId { get; set; }

    [Parameter]
    public SwitchParameter EnableVmProtection { get; set; }

    [Parameter]
    [ValidateRange(4, 30)]
    public int FlowTimeout { get; set; }

    [Parameter]
    public string? BgpCommunity { get; set; }

    [Parameter]
    public SwitchParameter EnableEncryption { get; set; }

    [Parameter]
    [ValidateSet("DropUnencrypted", "AllowUnencrypted")]
    public string? EncryptionEnforcementPolicy { get; set; }

    [Parameter]
    public string? EdgeZone { get; set; }

    [Parameter]
    [ValidateSet("Disabled", "Basic")]
    public string? PrivateEndpointVNetPoliciesValue { get; set; }

    [Parameter]
    public string[]? IpAllocation { get; set; }

    [Parameter]
    public string[]? IpamPoolPrefixAllocation { get; set; }

    [Parameter]
    public string[]? SummarizedGatewayPrefix { get; set; }

    [Parameter]
    public string? Profile { get; set; }

    protected override void BeginProcessing()
    {
        streams = CmdletOutputStreamsFactory.Create(this, "VirtualNetworkError", ErrorCategory.NotSpecified);
        engine = AzclipsServiceProvider.GetRequiredService<IEngine>();
    }

    protected override void ProcessRecord()
    {
        if (!ShouldProcess($"Virtual network '{Name}' in resource group '{ResourceGroupName}'", "Create"))
        {
            return;
        }

        this.Run(
            engine,
            "New-AzVirtualNetwork",
            this.GivenArguments(
                (nameof(Name), Name),
                (nameof(Location), Location),
                (nameof(ResourceGroupName), ResourceGroupName),
                (nameof(SubscriptionId), SubscriptionId),
                (nameof(AddressPrefix), NetworkCmdletArgumentConverter.ToList(AddressPrefix)),
                (nameof(Subnet), NetworkCmdletArgumentConverter.ToSubnetList(Subnet)),
                (nameof(SubnetNames), NetworkCmdletArgumentConverter.ToList(SubnetNames)),
                (nameof(SubnetAddressPrefixes), NetworkCmdletArgumentConverter.ToNestedList(SubnetAddressPrefixes)),
                (nameof(DnsServer), NetworkCmdletArgumentConverter.ToList(DnsServer)),
                (nameof(Tag), NetworkCmdletArgumentConverter.ToKeyValueList(Tag, nameof(Tag))),
                (nameof(EnableDdosProtection), EnableDdosProtection),
                (nameof(DdosProtectionPlanId), DdosProtectionPlanId),
                (nameof(EnableVmProtection), EnableVmProtection),
                (nameof(FlowTimeout), FlowTimeout),
                (nameof(BgpCommunity), BgpCommunity),
                (nameof(EnableEncryption), EnableEncryption),
                (nameof(EncryptionEnforcementPolicy), EncryptionEnforcementPolicy),
                (nameof(EdgeZone), EdgeZone),
                (nameof(PrivateEndpointVNetPoliciesValue), PrivateEndpointVNetPoliciesValue),
                (nameof(IpAllocation), NetworkCmdletArgumentConverter.ToList(IpAllocation)),
                (nameof(IpamPoolPrefixAllocation), NetworkCmdletArgumentConverter.ToList(IpamPoolPrefixAllocation)),
                (nameof(SummarizedGatewayPrefix), NetworkCmdletArgumentConverter.ToList(SummarizedGatewayPrefix)),
                (nameof(Profile), Profile)),
            streams,
            _cts.Token);
    }

    protected override void EndProcessing() => _cts.Dispose();

    protected override void StopProcessing() => _cts.Cancel();
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections;
using System.Management.Automation;
using Core.Abstractions;
using Core.DependencyInjection;
using Microsoft.Azure.Azclips.Cmdlets.Common;

namespace Microsoft.Azure.Azclips.Cmdlets.Network;

[Cmdlet(VerbsCommon.New, "AzPublicIpAddress", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType("Microsoft.Azure.Azclips.Extensions.Network.Models.PublicIPAddress")]
public class NewPublicIpAddressCmdlet : PSCmdlet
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
    [ValidateSet("Basic", "Standard", "StandardV2")]
    public string? Sku { get; set; }

    [Parameter]
    [ValidateSet("Regional", "Global")]
    public string? Tier { get; set; }

    [Parameter]
    [ValidateSet("Static", "Dynamic")]
    public string? AllocationMethod { get; set; }

    [Parameter]
    [ValidateSet("IPv4", "IPv6")]
    public string? IpAddressVersion { get; set; }

    [Parameter]
    public string? DomainNameLabel { get; set; }

    [Parameter]
    [ValidateSet("TenantReuse", "SubscriptionReuse", "ResourceGroupReuse", "NoReuse")]
    public string? DomainNameLabelScope { get; set; }

    [Parameter]
    public string? ReverseFqdn { get; set; }

    [Parameter]
    [ValidateRange(4, 30)]
    public int IdleTimeoutInMinutes { get; set; }

    [Parameter]
    public string? IpAddress { get; set; }

    [Parameter]
    [Alias("IpTags")]
    public Hashtable? IpTag { get; set; }

    [Parameter]
    public string? PublicIpPrefix { get; set; }

    [Parameter]
    [ValidateSet("VirtualNetworkInherited", "Enabled", "Disabled")]
    public string? DdosProtectionMode { get; set; }

    [Parameter]
    public string? DdosProtectionPlanId { get; set; }

    [Parameter]
    public string? DdosCustomPolicyId { get; set; }

    [Parameter]
    [Alias("Zones")]
    public string[]? Zone { get; set; }

    [Parameter]
    public string? EdgeZone { get; set; }

    [Parameter]
    [Alias("Tags")]
    public Hashtable? Tag { get; set; }

    [Parameter]
    public string? Profile { get; set; }

    protected override void BeginProcessing()
    {
        streams = CmdletOutputStreamsFactory.Create(this, "PublicIpAddressError", ErrorCategory.NotSpecified);
        engine = AzclipsServiceProvider.GetRequiredService<IEngine>();
    }

    protected override void ProcessRecord()
    {
        if (!ShouldProcess($"Public IP address '{Name}' in resource group '{ResourceGroupName}'", "Create"))
        {
            return;
        }

        this.Run(
            engine,
            "New-AzPublicIpAddress",
            this.GivenArguments(
                (nameof(Name), Name),
                (nameof(Location), Location),
                (nameof(ResourceGroupName), ResourceGroupName),
                (nameof(SubscriptionId), SubscriptionId),
                (nameof(Sku), Sku),
                (nameof(Tier), Tier),
                (nameof(AllocationMethod), AllocationMethod),
                (nameof(IpAddressVersion), IpAddressVersion),
                (nameof(DomainNameLabel), DomainNameLabel),
                (nameof(DomainNameLabelScope), DomainNameLabelScope),
                (nameof(ReverseFqdn), ReverseFqdn),
                (nameof(IdleTimeoutInMinutes), IdleTimeoutInMinutes),
                (nameof(IpAddress), IpAddress),
                (nameof(IpTag), NetworkCmdletArgumentConverter.ToKeyValueList(IpTag, nameof(IpTag))),
                (nameof(PublicIpPrefix), PublicIpPrefix),
                (nameof(DdosProtectionMode), DdosProtectionMode),
                (nameof(DdosProtectionPlanId), DdosProtectionPlanId),
                (nameof(DdosCustomPolicyId), DdosCustomPolicyId),
                (nameof(Zone), NetworkCmdletArgumentConverter.ToList(Zone)),
                (nameof(EdgeZone), EdgeZone),
                (nameof(Tag), NetworkCmdletArgumentConverter.ToKeyValueList(Tag, nameof(Tag))),
                (nameof(Profile), Profile)),
            streams,
            _cts.Token);
    }

    protected override void EndProcessing() => _cts.Dispose();

    protected override void StopProcessing() => _cts.Cancel();
}

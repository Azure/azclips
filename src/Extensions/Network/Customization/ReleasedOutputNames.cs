// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json.Serialization;

namespace Microsoft.Azure.Azclips.Extensions.Network.Models;

// Output property names from releases before API version 2026-05-01. The generated models now expose a
// referenced resource as one object, for example Subnet, and not as separate values. These read-only
// properties keep PowerShell scripts working. They are not in the JSON, so CLI output and request bodies
// do not change.
//
// Three rules decide what is here:
// - Every model keeps the ID and the name of the resource that it references.
// - NetworkInterfaceIPConfiguration also keeps the values of its subnet and public IP address, because
//   the --expand option of the network interface commands makes Azure return them.
// - VirtualNetworkTap keeps all its values, and NetworkInterfaceTapConfiguration keeps the values of its tap.
//   The generator does not flatten VirtualNetworkTapPropertiesFormat (see aceconfig.yaml), because the
//   flattened names differ only in letter case and PowerShell cannot read such an object.
// The values of a resource two references away are only on the object, for example Subnet.SecurityRules.

public partial class NetworkInterfaceIPConfiguration
{
    [JsonIgnore]
    public string? SubnetId => Properties?.Subnet?.Id;

    [JsonIgnore]
    public string? SubnetName => Properties?.Subnet?.Name;

    [JsonIgnore]
    public string? SubnetType => Properties?.Subnet?.Type;

    [JsonIgnore]
    public string? SubnetEtag => Properties?.Subnet?.Etag;

    [JsonIgnore]
    public string? AddressPrefix => Properties?.Subnet?.Properties?.AddressPrefix;

    [JsonIgnore]
    public IList<string>? AddressPrefixes => Properties?.Subnet?.Properties?.AddressPrefixes;

    [JsonIgnore]
    public IList<ServiceEndpointPropertiesFormat>? ServiceEndpoints => Properties?.Subnet?.Properties?.ServiceEndpoints;

    [JsonIgnore]
    public IList<ServiceEndpointPolicy>? ServiceEndpointPolicies => Properties?.Subnet?.Properties?.ServiceEndpointPolicies;

    [JsonIgnore]
    public IList<PrivateEndpoint>? PrivateEndpoints => Properties?.Subnet?.Properties?.PrivateEndpoints;

    [JsonIgnore]
    public IList<IPConfiguration>? IpConfigurations => Properties?.Subnet?.Properties?.IpConfigurations;

    [JsonIgnore]
    public IList<IPConfigurationProfile>? IpConfigurationProfiles => Properties?.Subnet?.Properties?.IpConfigurationProfiles;

    [JsonIgnore]
    public IList<SubResource>? IpAllocations => Properties?.Subnet?.Properties?.IpAllocations;

    [JsonIgnore]
    public IList<ResourceNavigationLink>? ResourceNavigationLinks => Properties?.Subnet?.Properties?.ResourceNavigationLinks;

    [JsonIgnore]
    public IList<ServiceAssociationLink>? ServiceAssociationLinks => Properties?.Subnet?.Properties?.ServiceAssociationLinks;

    [JsonIgnore]
    public IList<Delegation>? Delegations => Properties?.Subnet?.Properties?.Delegations;

    [JsonIgnore]
    public string? Purpose => Properties?.Subnet?.Properties?.Purpose;

    [JsonIgnore]
    public string? PropertiesProvisioningState => Properties?.Subnet?.Properties?.ProvisioningState;

    [JsonIgnore]
    public string? PrivateEndpointNetworkPolicies => Properties?.Subnet?.Properties?.PrivateEndpointNetworkPolicies;

    [JsonIgnore]
    public string? PrivateLinkServiceNetworkPolicies => Properties?.Subnet?.Properties?.PrivateLinkServiceNetworkPolicies;

    [JsonIgnore]
    public IList<ApplicationGatewayIPConfiguration>? ApplicationGatewayIPConfigurations => Properties?.Subnet?.Properties?.ApplicationGatewayIPConfigurations;

    [JsonIgnore]
    public string? SharingScope => Properties?.Subnet?.Properties?.SharingScope;

    [JsonIgnore]
    public bool? DefaultOutboundAccess => Properties?.Subnet?.Properties?.DefaultOutboundAccess;

    [JsonIgnore]
    public IList<IpamPoolPrefixAllocation>? IpamPoolPrefixAllocations => Properties?.Subnet?.Properties?.IpamPoolPrefixAllocations;

    [JsonIgnore]
    public string? NetworkSecurityGroupId => Properties?.Subnet?.Properties?.NetworkSecurityGroup?.Id;

    [JsonIgnore]
    public string? RouteTableId => Properties?.Subnet?.Properties?.RouteTable?.Id;

    [JsonIgnore]
    public string? PropertiesNatGatewayId => Properties?.Subnet?.Properties?.NatGateway?.Id;

    [JsonIgnore]
    public string? ServiceGatewayId => Properties?.Subnet?.Properties?.ServiceGateway?.Id;

    [JsonIgnore]
    public string? PublicIpAddressId => Properties?.PublicIPAddress?.Id;

    [JsonIgnore]
    public string? PublicIpAddressName => Properties?.PublicIPAddress?.Name;

    [JsonIgnore]
    public string? PublicIpAddressType => Properties?.PublicIPAddress?.Type;

    [JsonIgnore]
    public string? PublicIpAddressLocation => Properties?.PublicIPAddress?.Location;

    [JsonIgnore]
    public IDictionary<string, string>? PublicIpAddressTags => Properties?.PublicIPAddress?.Tags;

    [JsonIgnore]
    public string? PublicIpAddressEtag => Properties?.PublicIPAddress?.Etag;

    [JsonIgnore]
    public IList<string>? PublicIpAddressZones => Properties?.PublicIPAddress?.Zones;

    [JsonIgnore]
    public string? PublicIPAllocationMethod => Properties?.PublicIPAddress?.Properties?.PublicIPAllocationMethod;

    [JsonIgnore]
    public string? PublicIPAddressVersion => Properties?.PublicIPAddress?.Properties?.PublicIPAddressVersion;

    [JsonIgnore]
    public IList<IpTag>? IpTags => Properties?.PublicIPAddress?.Properties?.IpTags;

    [JsonIgnore]
    public string? IpAddress => Properties?.PublicIPAddress?.Properties?.IpAddress;

    [JsonIgnore]
    public int? IdleTimeoutInMinutes => Properties?.PublicIPAddress?.Properties?.IdleTimeoutInMinutes;

    [JsonIgnore]
    public string? ResourceGuid => Properties?.PublicIPAddress?.Properties?.ResourceGuid;

    [JsonIgnore]
    public string? PublicIpAddressPropertiesProvisioningState => Properties?.PublicIPAddress?.Properties?.ProvisioningState;

    [JsonIgnore]
    public string? MigrationPhase => Properties?.PublicIPAddress?.Properties?.MigrationPhase;

    [JsonIgnore]
    public string? DeleteOption => Properties?.PublicIPAddress?.Properties?.DeleteOption;

    [JsonIgnore]
    public string? DnsSettingsDomainNameLabel => Properties?.PublicIPAddress?.Properties?.DnsSettings?.DomainNameLabel;

    [JsonIgnore]
    public string? DnsSettingsDomainNameLabelScope => Properties?.PublicIPAddress?.Properties?.DnsSettings?.DomainNameLabelScope;

    [JsonIgnore]
    public string? DnsSettingsFqdn => Properties?.PublicIPAddress?.Properties?.DnsSettings?.Fqdn;

    [JsonIgnore]
    public string? DnsSettingsReverseFqdn => Properties?.PublicIPAddress?.Properties?.DnsSettings?.ReverseFqdn;

    [JsonIgnore]
    public string? DdosSettingsProtectionMode => Properties?.PublicIPAddress?.Properties?.DdosSettings?.ProtectionMode;

    [JsonIgnore]
    public string? DdosCustomPolicyId => Properties?.PublicIPAddress?.Properties?.DdosSettings?.DdosCustomPolicy?.Id;

    [JsonIgnore]
    public string? DdosProtectionPlanId => Properties?.PublicIPAddress?.Properties?.DdosSettings?.DdosProtectionPlan?.Id;

    [JsonIgnore]
    public string? PublicIpPrefixId => Properties?.PublicIPAddress?.Properties?.PublicIPPrefix?.Id;

    [JsonIgnore]
    public string? NatGatewayId => Properties?.PublicIPAddress?.Properties?.NatGateway?.Id;

    [JsonIgnore]
    public string? ExtendedLocationName => Properties?.PublicIPAddress?.ExtendedLocation?.Name;

    [JsonIgnore]
    public string? ExtendedLocationType => Properties?.PublicIPAddress?.ExtendedLocation?.Type;

    [JsonIgnore]
    public string? SkuName => Properties?.PublicIPAddress?.Sku?.Name;

    [JsonIgnore]
    public string? SkuTier => Properties?.PublicIPAddress?.Sku?.Tier;
}

public partial class NetworkInterface
{
    [JsonIgnore]
    public string? SubnetId => Properties?.PrivateEndpoint?.Properties?.Subnet?.Id;

    [JsonIgnore]
    public string? SubnetName => Properties?.PrivateEndpoint?.Properties?.Subnet?.Name;
}

public partial class PrivateEndpoint
{
    [JsonIgnore]
    public string? SubnetId => Properties?.Subnet?.Id;

    [JsonIgnore]
    public string? SubnetName => Properties?.Subnet?.Name;
}

public partial class PrivateEndpointConnection
{
    [JsonIgnore]
    public string? SubnetId => Properties?.PrivateEndpoint?.Properties?.Subnet?.Id;

    [JsonIgnore]
    public string? SubnetName => Properties?.PrivateEndpoint?.Properties?.Subnet?.Name;
}

public partial class PrivateLinkServiceIpConfiguration
{
    [JsonIgnore]
    public string? SubnetId => Properties?.Subnet?.Id;

    [JsonIgnore]
    public string? SubnetName => Properties?.Subnet?.Name;
}

public partial class IPConfigurationProfile
{
    [JsonIgnore]
    public string? SubnetId => Properties?.Subnet?.Id;

    [JsonIgnore]
    public string? SubnetName => Properties?.Subnet?.Name;
}

public partial class IPConfiguration
{
    [JsonIgnore]
    public string? PrivateIPAddress => Properties?.PrivateIPAddress;

    [JsonIgnore]
    public string? SubnetId => Properties?.Subnet?.Id;
}

public partial class FrontendIPConfiguration
{
    [JsonIgnore]
    public string? SubnetId => Properties?.Subnet?.Id;

    [JsonIgnore]
    public string? SubnetName => Properties?.Subnet?.Name;

    [JsonIgnore]
    public string? PublicIpAddressId => Properties?.PublicIPAddress?.Id;

    [JsonIgnore]
    public string? PublicIpAddressName => Properties?.PublicIPAddress?.Name;

    [JsonIgnore]
    public string? IpAddress => Properties?.PublicIPAddress?.Properties?.IpAddress;

    [JsonIgnore]
    public string? DdosCustomPolicyId => Properties?.DdosSettings?.DdosCustomPolicy?.Id;
}

public partial class NetworkInterfaceTapConfiguration
{
    [JsonIgnore]
    public IList<NetworkInterfaceTapConfiguration>? NetworkInterfaceTapConfigurations => Properties?.VirtualNetworkTap?.Properties?.NetworkInterfaceTapConfigurations;

    [JsonIgnore]
    public string? ResourceGuid => Properties?.VirtualNetworkTap?.Properties?.ResourceGuid;

    [JsonIgnore]
    public string? PropertiesProvisioningState => Properties?.VirtualNetworkTap?.Properties?.ProvisioningState;

    [JsonIgnore]
    public NetworkInterfaceIPConfiguration? DestinationNetworkInterfaceIPConfiguration => Properties?.VirtualNetworkTap?.Properties?.DestinationNetworkInterfaceIPConfiguration;

    [JsonIgnore]
    public FrontendIPConfiguration? DestinationLoadBalancerFrontEndIPConfiguration => Properties?.VirtualNetworkTap?.Properties?.DestinationLoadBalancerFrontEndIPConfiguration;

    [JsonIgnore]
    public int? DestinationPort => Properties?.VirtualNetworkTap?.Properties?.DestinationPort;
}

public partial class VirtualNetworkTap
{
    [JsonIgnore]
    public IList<NetworkInterfaceTapConfiguration>? NetworkInterfaceTapConfigurations => Properties?.NetworkInterfaceTapConfigurations;

    [JsonIgnore]
    public string? ResourceGuid => Properties?.ResourceGuid;

    [JsonIgnore]
    public string? ProvisioningState => Properties?.ProvisioningState;

    [JsonIgnore]
    public int? DestinationPort => Properties?.DestinationPort;

    [JsonIgnore]
    public NetworkInterfaceIPConfiguration? DestinationNetworkInterfaceIPConfiguration => Properties?.DestinationNetworkInterfaceIPConfiguration;

    [JsonIgnore]
    public FrontendIPConfiguration? DestinationLoadBalancerFrontEndIPConfiguration => Properties?.DestinationLoadBalancerFrontEndIPConfiguration;
}

public partial class InboundNatRule
{
    [JsonIgnore]
    public NetworkInterfaceIPConfiguration? BackendIPConfiguration => Properties?.BackendIPConfiguration;
}

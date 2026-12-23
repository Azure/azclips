// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;

namespace Microsoft.Azure.Azclips.Extensions.Network
{
    [ExtensionVerb("network")]
    public class ExtensionIndex : IExtensionIndex
    {
        // ── Help text ──
        private const string SubscriptionHelp = "Azure Subscription Id. Defaults to the active profile's subscription.";
        private const string ResourceGroupHelp = "The resource group name.";
        private const string ExpandHelp = "Linked resources to include in full, as an OData $expand value.";
        private const string DefaultLocationHelp = "Defaults to the resource group's location.";
        private const string TagsHelp = "Tags for the resource, as KEY[=VALUE].";
        private const string EdgeZoneHelp = "The name of the edge zone.";
        private const string DnsServersHelp = "IP addresses of the DNS servers.";

        private const string VirtualNetworkNameHelp = "The name of the virtual network.";
        private const string VirtualNetworkCreateNameHelp = "The name of the virtual network. A virtual network that already has this name is replaced, and subnets that are not given are removed.";
        private const string VirtualNetworkLocationHelp = "Location for the virtual network.";
        private const string AddressPrefixesHelp = "IP address prefixes for the virtual network. Default: 10.0.0.0/16, unless an IPAM pool is given.";
        private const string InlineSubnetsHelp = "A subnet as KEY=VALUE words. Repeat the option for each subnet. Keys: name (required), address-prefix, address-prefixes, network-security-group (or nsg), route-table, nat-gateway, default-outbound-access, service-endpoints, service-endpoint-policy, delegations, ipam-pool-prefix-allocations, disable-private-endpoint-network-policies, disable-private-link-service-network-policies. Use commas between the values of one key.";
        private const string InlineSubnetObjectsHelp = "Subnets as hashtables or subnet objects. Hashtable keys: name (required), address-prefix, address-prefixes, network-security-group (or nsg), route-table, nat-gateway, default-outbound-access, service-endpoints, service-endpoint-policy, delegations, ipam-pool-prefix-allocations, disable-private-endpoint-network-policies, disable-private-link-service-network-policies.";
        private const string SubnetNamesHelp = "Names of the subnets to create in the virtual network. Ignored when subnets are given as key-value input.";
        private const string SubnetAddressPrefixesHelp = "IP address prefixes for the named subnets: one list for each subnet name, in the same order.";
        private const string DdosProtectionHelp = "Whether DDoS protection is enabled. It needs a DDoS protection plan.";
        private const string DdosProtectionPlanHelp = "Name or resource ID of the DDoS protection plan.";
        private const string VmProtectionHelp = "Whether VM protection is enabled for all subnets in the virtual network.";
        private const string FlowTimeoutHelp = "Flow timeout for intra-VM flows, in minutes from 4 to 30.";
        private const string BgpCommunityHelp = "The BGP community sent with the routes of the virtual network, for example 12076:20000.";
        private const string EnableEncryptionHelp = "Whether encryption is enabled on the virtual network.";
        private const string EncryptionPolicyHelp = "What to do with traffic of virtual machines that do not support encryption.";
        private const string PrivateEndpointVNetPoliciesHelp = "Private endpoint policies for the virtual network.";
        private const string IpAllocationsHelp = "Resource IDs of the IP allocations.";
        private const string IpamPoolsHelp = "Resource IDs of the IPAM pools that give the address space.";
        private const string SummarizedGatewayPrefixesHelp = "Summarized IP address prefixes that the gateway of the virtual network advertises.";

        private const string NetworkSecurityGroupNameHelp = "The name of the network security group.";
        private const string NetworkSecurityGroupCreateNameHelp = "The name of the network security group. A group that already has this name is replaced, and its custom security rules are removed.";
        private const string NetworkSecurityGroupLocationHelp = "Location for the network security group.";

        private const string SubnetNameHelp = "The name of the subnet.";
        private const string SubnetCreateNameHelp = "The name of the subnet. A subnet that already has this name is replaced.";
        private const string SubnetPrefixesHelp = "IP address prefixes for the subnet. Ignored when an IPAM pool is given.";
        private const string SubnetNetworkSecurityGroupHelp = "Name or resource ID of the network security group.";
        private const string SubnetRouteTableHelp = "Name or resource ID of the route table.";
        private const string SubnetNatGatewayHelp = "Name or resource ID of the NAT gateway.";
        private const string SubnetServiceEndpointsHelp = "Services that get a service endpoint, for example Microsoft.Storage.";
        private const string SubnetServiceEndpointPoliciesHelp = "Names or resource IDs of the service endpoint policies.";
        private const string SubnetDelegationsHelp = "Services to delegate the subnet to, for example Microsoft.Web/serverFarms.";
        private const string SubnetIpamAllocationsHelp = "An IPAM pool for the subnet, as id=POOL_ID [number-of-ip-addresses=NUMBER]. Repeat the option for each pool.";
        private const string SubnetPrivateEndpointPoliciesHelp = "Network policies for private endpoints. The default is Disabled.";
        private const string SubnetPrivateLinkServicePoliciesHelp = "Network policies for private link services. The default is Enabled.";
        private const string SubnetDisablePrivateEndpointPoliciesHelp = "Disable network policies for private endpoints. Deprecated: use --private-endpoint-network-policies.";
        private const string SubnetDisablePrivateLinkServicePoliciesHelp = "Disable network policies for private link services. Deprecated: use --private-link-service-network-policies.";
        private const string SubnetSharingScopeHelp = "Tenant sharing scope for the subnet.";
        private const string SubnetDefaultOutboundHelp = "Whether default outbound access is enabled.";

        private const string PublicIpNameHelp = "The name of the public IP address.";
        private const string PublicIpCreateNameHelp = "The name of the public IP address. A public IP address that already has this name is replaced.";
        private const string PublicIpLocationHelp = "Location for the public IP address.";
        private const string PublicIpSkuHelp = "The SKU of the public IP address. It must match the public IP prefix, if one is given. Default: Standard.";
        private const string PublicIpTierHelp = "The SKU tier of the public IP address.";
        private const string PublicIpAllocationHelp = "The IP address allocation method. Default: Static, or Dynamic for the Basic SKU.";
        private const string PublicIpVersionHelp = "The IP address version. It must match the public IP prefix, if one is given. Default: IPv4.";
        private const string PublicIpDnsNameHelp = "The domain name label. It is the first part of the DNS name of the public IP address.";
        private const string PublicIpDnsNameScopeHelp = "The scope in which the domain name label can be used again.";
        private const string PublicIpReverseFqdnHelp = "The reverse FQDN: a full domain name that resolves to this public IP address.";
        private const string PublicIpIdleTimeoutHelp = "Idle timeout in minutes, from 4 to 30. Default: 4.";
        private const string PublicIpAddressHelp = "The IP address to use.";
        private const string PublicIpTagsHelp = "IP tags, as TYPE=VALUE, for example RoutingPreference=Internet.";
        private const string PublicIpPrefixHelp = "Name or resource ID of the public IP prefix to take the address from.";
        private const string PublicIpDdosModeHelp = "The DDoS protection mode of the public IP address.";
        private const string PublicIpDdosPlanHelp = "Name or resource ID of the DDoS protection plan.";
        private const string PublicIpDdosPolicyHelp = "Name or resource ID of the DDoS custom policy.";
        private const string PublicIpZonesHelp = "Availability zones for the public IP address.";

        private const string NicNameHelp = "The name of the network interface.";
        private const string NicCreateNameHelp = "The name of the network interface. A network interface that already has this name is replaced.";
        private const string NicLocationHelp = "Location for the network interface.";
        private const string NicSubnetHelp = "Name or resource ID of the subnet. A name also needs --vnet-name.";
        private const string NicSubnetIdHelp = "Resource ID of the subnet.";
        private const string NicVnetNameHelp = "The name of the virtual network of the subnet. Ignored when the subnet is a resource ID.";
        private const string NicPublicIpHelp = "Name or resource ID of the public IP address.";
        private const string NicSecurityGroupHelp = "Name or resource ID of the network security group.";
        private const string NicPrivateIpHelp = "Static private IP address. When it is not given, Azure allocates one.";
        private const string NicPrivateIpVersionHelp = "The version of the private IP address.";
        private const string NicIpConfigurationNameHelp = "The name of the IP configuration. Default: ipconfig1.";
        private const string NicAcceleratedNetworkingHelp = "Whether accelerated networking is enabled.";
        private const string NicIpForwardingHelp = "Whether IP forwarding is enabled.";
        private const string NicInternalDnsNameHelp = "The internal DNS name, for communication between virtual machines in the same virtual network.";

        // ── Allowed values ──
        private static readonly string[] s_encryptionPolicies = ["DropUnencrypted", "AllowUnencrypted"];
        private static readonly string[] s_vnetPrivateEndpointPolicies = ["Disabled", "Basic"];
        private static readonly string[] s_privateEndpointPolicies = ["Disabled", "Enabled", "NetworkSecurityGroupEnabled", "RouteTableEnabled"];
        private static readonly string[] s_privateLinkServicePolicies = ["Disabled", "Enabled"];
        private static readonly string[] s_sharingScopes = ["DelegatedServices", "Tenant"];
        private static readonly string[] s_publicIpSkus = ["Basic", "Standard", "StandardV2"];
        private static readonly string[] s_publicIpTiers = ["Regional", "Global"];
        private static readonly string[] s_publicIpAllocationMethods = ["Static", "Dynamic"];
        private static readonly string[] s_ipVersions = ["IPv4", "IPv6"];
        private static readonly string[] s_publicIpDnsNameScopes = ["TenantReuse", "SubscriptionReuse", "ResourceGroupReuse", "NoReuse"];
        private static readonly string[] s_publicIpDdosModes = ["VirtualNetworkInherited", "Enabled", "Disabled"];
        private static readonly string[] s_publicIpZones = ["1", "2", "3"];

        // ── Virtual network: PowerShell ──
        private static readonly CommandMetadata s_newVirtualNetwork_PS = new(
            Name: "CreateOrUpdateVirtualNetworksProcessor_Customization",
            InvocationName: "New-AzVirtualNetwork",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.CreateOrUpdateVirtualNetworksProcessor_Customization",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.CreateOrUpdateVirtualNetworksProcessor_Customization),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]                   = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Name"]                             = new("VirtualNetworkName", "Name", typeof(string), VirtualNetworkCreateNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["Location"]                         = new("Location", "Location", typeof(string), VirtualNetworkLocationHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"]                = new("ResourceGroupName", "ResourceGroupName", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["AddressPrefix"]                    = new("AddressSpaceAddressPrefixes", "AddressPrefix", typeof(List<string>), AddressPrefixesHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Subnet"]                           = new("SubnetInputs", "Subnet", typeof(List<object>), InlineSubnetObjectsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["SubnetNames"]                      = new("SubnetNames", "SubnetNames", typeof(List<string>), SubnetNamesHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["SubnetAddressPrefixes"]            = new("SubnetAddressPrefixes", "SubnetAddressPrefixes", typeof(List<List<string>>), SubnetAddressPrefixesHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["DnsServer"]                        = new("DhcpOptionsDnsServers", "DnsServer", typeof(List<string>), DnsServersHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Tag"]                              = new("TagSpecs", "Tag", typeof(List<string>), TagsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["EnableDdosProtection"]             = new("EnableDdosProtection", "EnableDdosProtection", typeof(bool), DdosProtectionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["DdosProtectionPlanId"]             = new("DdosProtectionPlanId", "DdosProtectionPlanId", typeof(string), DdosProtectionPlanHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["EnableVmProtection"]               = new("EnableVmProtection", "EnableVmProtection", typeof(bool), VmProtectionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["FlowTimeout"]                      = new("FlowTimeoutInMinutes", "FlowTimeout", typeof(int), FlowTimeoutHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["BgpCommunity"]                     = new("BgpCommunitiesVirtualNetworkCommunity", "BgpCommunity", typeof(string), BgpCommunityHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["EnableEncryption"]                 = new("EncryptionEnabled", "EnableEncryption", typeof(bool), EnableEncryptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["EncryptionEnforcementPolicy"]      = new("EncryptionEnforcement", "EncryptionEnforcementPolicy", typeof(string), EncryptionPolicyHelp, IsRequired: false, Aliases: [], AllowedValues: s_encryptionPolicies),
                ["EdgeZone"]                         = new("ExtendedLocationName", "EdgeZone", typeof(string), EdgeZoneHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["PrivateEndpointVNetPoliciesValue"] = new("PrivateEndpointVNetPolicies", "PrivateEndpointVNetPoliciesValue", typeof(string), PrivateEndpointVNetPoliciesHelp, IsRequired: false, Aliases: [], AllowedValues: s_vnetPrivateEndpointPolicies),
                ["IpAllocation"]                     = new("IpAllocationIds", "IpAllocation", typeof(List<string>), IpAllocationsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["IpamPoolPrefixAllocation"]         = new("IpamPoolIds", "IpamPoolPrefixAllocation", typeof(List<string>), IpamPoolsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["SummarizedGatewayPrefix"]          = new("SummarizedGatewayPrefixesAddressPrefixes", "SummarizedGatewayPrefix", typeof(List<string>), SummarizedGatewayPrefixesHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["AddressPrefixes"] = "AddressPrefix",
                ["Subnets"]         = "Subnet",
                ["DnsServers"]      = "DnsServer",
                ["Tags"]            = "Tag",
            }
        );

        private static readonly CommandMetadata s_getVirtualNetwork_PS = new(
            Name: "GetVirtualNetworksProcessor",
            InvocationName: "Get-AzVirtualNetwork_Get",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.GetVirtualNetworksProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.GetVirtualNetworksProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Name"]              = new("VirtualNetworkName", "Name", typeof(string), VirtualNetworkNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ExpandResource"]    = new("Expand", "ExpandResource", typeof(string), ExpandHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>()
        );

        private static readonly CommandMetadata s_listVirtualNetwork_PS = new(
            Name: "ListAllVirtualNetworksProcessor_Orchestrator",
            InvocationName: "Get-AzVirtualNetwork_List",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.ListAllVirtualNetworksProcessor_Orchestrator",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.ListAllVirtualNetworksProcessor_Orchestrator),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), "The resource group name. Omit to list every virtual network in the subscription.", IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>()
        );

        private static readonly CommandMetadata s_deleteVirtualNetwork_PS = new(
            Name: "DeleteVirtualNetworksProcessor",
            InvocationName: "Remove-AzVirtualNetwork",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.DeleteVirtualNetworksProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.DeleteVirtualNetworksProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Name"]              = new("VirtualNetworkName", "Name", typeof(string), VirtualNetworkNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>()
        );

        // ── Network security group: PowerShell ──
        private static readonly CommandMetadata s_newNetworkSecurityGroup_PS = new(
            Name: "CreateOrUpdateNetworkSecurityGroupsProcessor_Customization",
            InvocationName: "New-AzNetworkSecurityGroup",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.CreateOrUpdateNetworkSecurityGroupsProcessor_Customization",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.CreateOrUpdateNetworkSecurityGroupsProcessor_Customization),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Name"]              = new("NetworkSecurityGroupName", "Name", typeof(string), NetworkSecurityGroupCreateNameHelp, IsRequired: true, Aliases: ["ResourceName"], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["Location"]          = new("Location", "Location", typeof(string), NetworkSecurityGroupLocationHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["Tag"]               = new("TagSpecs", "Tag", typeof(List<string>), TagsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["ResourceName"] = "Name",
            }
        );

        private static readonly CommandMetadata s_getNetworkSecurityGroup_PS = new(
            Name: "GetNetworkSecurityGroupsProcessor",
            InvocationName: "Get-AzNetworkSecurityGroup_Get",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.GetNetworkSecurityGroupsProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.GetNetworkSecurityGroupsProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Name"]              = new("NetworkSecurityGroupName", "Name", typeof(string), NetworkSecurityGroupNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ExpandResource"]    = new("Expand", "ExpandResource", typeof(string), ExpandHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>()
        );

        private static readonly CommandMetadata s_listNetworkSecurityGroup_PS = new(
            Name: "ListAllNetworkSecurityGroupsProcessor_Orchestrator",
            InvocationName: "Get-AzNetworkSecurityGroup_List",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.ListAllNetworkSecurityGroupsProcessor_Orchestrator",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.ListAllNetworkSecurityGroupsProcessor_Orchestrator),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), "The resource group name. Omit to list every network security group in the subscription.", IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>()
        );

        private static readonly CommandMetadata s_deleteNetworkSecurityGroup_PS = new(
            Name: "DeleteNetworkSecurityGroupsProcessor",
            InvocationName: "Remove-AzNetworkSecurityGroup",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.DeleteNetworkSecurityGroupsProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.DeleteNetworkSecurityGroupsProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Name"]              = new("NetworkSecurityGroupName", "Name", typeof(string), NetworkSecurityGroupNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>()
        );

        // ── Public IP address: PowerShell ──
        private static readonly CommandMetadata s_newPublicIpAddress_PS = new(
            Name: "CreateOrUpdatePublicIPAddressesProcessor_Customization",
            InvocationName: "New-AzPublicIpAddress",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.CreateOrUpdatePublicIPAddressesProcessor_Customization",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.CreateOrUpdatePublicIPAddressesProcessor_Customization),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]       = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Name"]                 = new("PublicIpAddressName", "Name", typeof(string), PublicIpCreateNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["Location"]             = new("Location", "Location", typeof(string), PublicIpLocationHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"]    = new("ResourceGroupName", "ResourceGroupName", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["Sku"]                  = new("SkuName", "Sku", typeof(string), PublicIpSkuHelp, IsRequired: false, Aliases: [], AllowedValues: s_publicIpSkus),
                ["Tier"]                 = new("SkuTier", "Tier", typeof(string), PublicIpTierHelp, IsRequired: false, Aliases: [], AllowedValues: s_publicIpTiers),
                ["AllocationMethod"]     = new("PublicIPAllocationMethod", "AllocationMethod", typeof(string), PublicIpAllocationHelp, IsRequired: false, Aliases: [], AllowedValues: s_publicIpAllocationMethods),
                ["IpAddressVersion"]     = new("PublicIPAddressVersion", "IpAddressVersion", typeof(string), PublicIpVersionHelp, IsRequired: false, Aliases: [], AllowedValues: s_ipVersions),
                ["DomainNameLabel"]      = new("DnsSettingsDomainNameLabel", "DomainNameLabel", typeof(string), PublicIpDnsNameHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["DomainNameLabelScope"] = new("DnsSettingsDomainNameLabelScope", "DomainNameLabelScope", typeof(string), PublicIpDnsNameScopeHelp, IsRequired: false, Aliases: [], AllowedValues: s_publicIpDnsNameScopes),
                ["ReverseFqdn"]          = new("DnsSettingsReverseFqdn", "ReverseFqdn", typeof(string), PublicIpReverseFqdnHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["IdleTimeoutInMinutes"] = new("IdleTimeoutInMinutes", "IdleTimeoutInMinutes", typeof(int), PublicIpIdleTimeoutHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["IpAddress"]            = new("IpAddress", "IpAddress", typeof(string), PublicIpAddressHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["IpTag"]                = new("IpTagSpecs", "IpTag", typeof(List<string>), PublicIpTagsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["PublicIpPrefix"]       = new("PublicIpPrefix", "PublicIpPrefix", typeof(string), PublicIpPrefixHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["DdosProtectionMode"]   = new("DdosSettingsProtectionMode", "DdosProtectionMode", typeof(string), PublicIpDdosModeHelp, IsRequired: false, Aliases: [], AllowedValues: s_publicIpDdosModes),
                ["DdosProtectionPlanId"] = new("DdosProtectionPlan", "DdosProtectionPlanId", typeof(string), PublicIpDdosPlanHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["DdosCustomPolicyId"]   = new("DdosCustomPolicy", "DdosCustomPolicyId", typeof(string), PublicIpDdosPolicyHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Zone"]                 = new("Zones", "Zone", typeof(List<string>), PublicIpZonesHelp, IsRequired: false, Aliases: [], AllowedValues: s_publicIpZones),
                ["EdgeZone"]             = new("ExtendedLocationName", "EdgeZone", typeof(string), EdgeZoneHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Tag"]                  = new("TagSpecs", "Tag", typeof(List<string>), TagsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["Tags"]   = "Tag",
                ["IpTags"] = "IpTag",
                ["Zones"]  = "Zone",
            }
        );

        private static readonly CommandMetadata s_getPublicIpAddress_PS = new(
            Name: "GetPublicIPAddressesProcessor",
            InvocationName: "Get-AzPublicIpAddress_Get",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.GetPublicIPAddressesProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.GetPublicIPAddressesProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Name"]              = new("PublicIpAddressName", "Name", typeof(string), PublicIpNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ExpandResource"]    = new("Expand", "ExpandResource", typeof(string), ExpandHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>()
        );

        private static readonly CommandMetadata s_listPublicIpAddress_PS = new(
            Name: "ListAllPublicIPAddressesProcessor_Orchestrator",
            InvocationName: "Get-AzPublicIpAddress_List",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.ListAllPublicIPAddressesProcessor_Orchestrator",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.ListAllPublicIPAddressesProcessor_Orchestrator),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), "The resource group name. Omit to list every public IP address in the subscription.", IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>()
        );

        private static readonly CommandMetadata s_deletePublicIpAddress_PS = new(
            Name: "DeletePublicIPAddressesProcessor",
            InvocationName: "Remove-AzPublicIpAddress",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.DeletePublicIPAddressesProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.DeletePublicIPAddressesProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Name"]              = new("PublicIpAddressName", "Name", typeof(string), PublicIpNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>()
        );

        // ── Network interface: PowerShell ──
        private static readonly CommandMetadata s_newNetworkInterface_PS = new(
            Name: "CreateOrUpdateNetworkInterfacesProcessor_Customization",
            InvocationName: "New-AzNetworkInterface",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.CreateOrUpdateNetworkInterfacesProcessor_Customization",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.CreateOrUpdateNetworkInterfacesProcessor_Customization),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]              = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Name"]                        = new("NetworkInterfaceName", "Name", typeof(string), NicCreateNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["Location"]                    = new("Location", "Location", typeof(string), NicLocationHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"]           = new("ResourceGroupName", "ResourceGroupName", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["SubnetId"]                    = new("Subnet", "SubnetId", typeof(string), NicSubnetIdHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["PublicIpAddressId"]           = new("PublicIpAddress", "PublicIpAddressId", typeof(string), NicPublicIpHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["NetworkSecurityGroupId"]      = new("NetworkSecurityGroup", "NetworkSecurityGroupId", typeof(string), NicSecurityGroupHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["PrivateIpAddress"]            = new("PrivateIpAddress", "PrivateIpAddress", typeof(string), NicPrivateIpHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["IpConfigurationName"]         = new("IpConfigurationName", "IpConfigurationName", typeof(string), NicIpConfigurationNameHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["DnsServer"]                   = new("DnsSettingsDnsServers", "DnsServer", typeof(List<string>), DnsServersHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["InternalDnsNameLabel"]        = new("DnsSettingsInternalDnsNameLabel", "InternalDnsNameLabel", typeof(string), NicInternalDnsNameHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["EnableAcceleratedNetworking"] = new("EnableAcceleratedNetworking", "EnableAcceleratedNetworking", typeof(bool), NicAcceleratedNetworkingHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["EnableIPForwarding"]          = new("EnableIPForwarding", "EnableIPForwarding", typeof(bool), NicIpForwardingHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["EdgeZone"]                    = new("ExtendedLocationName", "EdgeZone", typeof(string), EdgeZoneHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Tag"]                         = new("TagSpecs", "Tag", typeof(List<string>), TagsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["DnsServers"] = "DnsServer",
                ["Tags"]       = "Tag",
            }
        );

        private static readonly CommandMetadata s_getNetworkInterface_PS = new(
            Name: "GetNetworkInterfacesProcessor",
            InvocationName: "Get-AzNetworkInterface_Get",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.GetNetworkInterfacesProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.GetNetworkInterfacesProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Name"]              = new("NetworkInterfaceName", "Name", typeof(string), NicNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ExpandResource"]    = new("Expand", "ExpandResource", typeof(string), ExpandHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>()
        );

        private static readonly CommandMetadata s_listNetworkInterface_PS = new(
            Name: "ListNetworkInterfacesProcessor_Orchestrator",
            InvocationName: "Get-AzNetworkInterface_List",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.ListNetworkInterfacesProcessor_Orchestrator",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.ListNetworkInterfacesProcessor_Orchestrator),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), "The resource group name. Omit to list every network interface in the subscription.", IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>()
        );

        private static readonly CommandMetadata s_deleteNetworkInterface_PS = new(
            Name: "DeleteNetworkInterfacesProcessor",
            InvocationName: "Remove-AzNetworkInterface",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.DeleteNetworkInterfacesProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.DeleteNetworkInterfacesProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["SubscriptionId"]    = new("SubscriptionId", "SubscriptionId", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["Name"]              = new("NetworkInterfaceName", "Name", typeof(string), NicNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["ResourceGroupName"] = new("ResourceGroupName", "ResourceGroupName", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>()
        );

        // ── Virtual network: CLI ──
        private static readonly CommandMetadata s_newVirtualNetwork_CLI = new(
            Name: "CreateOrUpdateVirtualNetworksProcessor_Customization",
            InvocationName: "network vnet create",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.CreateOrUpdateVirtualNetworksProcessor_Customization",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.CreateOrUpdateVirtualNetworksProcessor_Customization),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"]         = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["name"]                    = new("VirtualNetworkName", "name", typeof(string), VirtualNetworkCreateNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["location"]                = new("Location", "location", typeof(string), $"{VirtualNetworkLocationHelp} {DefaultLocationHelp}", IsRequired: false, Aliases: ["l"], AllowedValues: []),
                ["resource-group"]          = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
                ["address-prefixes"]        = new("AddressSpaceAddressPrefixes", "address-prefixes", typeof(List<string>), AddressPrefixesHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["subnets"]                 = new("SubnetSpecs", "subnets", typeof(List<List<string>>), InlineSubnetsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["subnet-names"]            = new("SubnetNames", "subnet-names", typeof(List<string>), SubnetNamesHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["subnet-address-prefixes"] = new("SubnetAddressPrefixes", "subnet-address-prefixes", typeof(List<List<string>>), SubnetAddressPrefixesHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["dns-servers"]             = new("DhcpOptionsDnsServers", "dns-servers", typeof(List<string>), DnsServersHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["tags"]                    = new("TagSpecs", "tags", typeof(List<string>), TagsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["ddos-protection"]         = new("EnableDdosProtection", "ddos-protection", typeof(bool), DdosProtectionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["ddos-protection-plan"]    = new("DdosProtectionPlanId", "ddos-protection-plan", typeof(string), DdosProtectionPlanHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["vm-protection"]           = new("EnableVmProtection", "vm-protection", typeof(bool), VmProtectionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["flowtimeout"]             = new("FlowTimeoutInMinutes", "flowtimeout", typeof(int), FlowTimeoutHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["bgp-community"]           = new("BgpCommunitiesVirtualNetworkCommunity", "bgp-community", typeof(string), BgpCommunityHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["enable-encryption"]       = new("EncryptionEnabled", "enable-encryption", typeof(bool), EnableEncryptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["encryption-policy"]       = new("EncryptionEnforcement", "encryption-policy", typeof(string), EncryptionPolicyHelp, IsRequired: false, Aliases: [], AllowedValues: s_encryptionPolicies),
                ["extended-location"]       = new("ExtendedLocationName", "extended-location", typeof(string), EdgeZoneHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["pe-vnet-policies"]        = new("PrivateEndpointVNetPolicies", "pe-vnet-policies", typeof(string), PrivateEndpointVNetPoliciesHelp, IsRequired: false, Aliases: [], AllowedValues: s_vnetPrivateEndpointPolicies),
                ["ip-allocations"]          = new("IpAllocationIds", "ip-allocations", typeof(List<string>), IpAllocationsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["ipam-allocations"]        = new("IpamPoolIds", "ipam-allocations", typeof(List<string>), IpamPoolsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["sgp"]                     = new("SummarizedGatewayPrefixesAddressPrefixes", "sgp", typeof(List<string>), SummarizedGatewayPrefixesHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["g"]                              = "resource-group",
                ["n"]                              = "name",
                ["l"]                              = "location",
                ["encryption-enforcement-policy"]  = "encryption-policy",
                ["private-endpoint-vnet-policies"] = "pe-vnet-policies",
                ["ipam-pool-prefix-allocations"]   = "ipam-allocations",
                ["summarized-gateway-prefixes"]    = "sgp",
            }
        );

        private static readonly CommandMetadata s_getVirtualNetwork_CLI = new(
            Name: "GetVirtualNetworksProcessor",
            InvocationName: "network vnet show",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.GetVirtualNetworksProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.GetVirtualNetworksProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["name"]            = new("VirtualNetworkName", "name", typeof(string), VirtualNetworkNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
                ["expand"]          = new("Expand", "expand", typeof(string), ExpandHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["n"] = "name",
                ["g"] = "resource-group",
            }
        );

        private static readonly CommandMetadata s_listVirtualNetwork_CLI = new(
            Name: "ListAllVirtualNetworksProcessor_Orchestrator",
            InvocationName: "network vnet list",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.ListAllVirtualNetworksProcessor_Orchestrator",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.ListAllVirtualNetworksProcessor_Orchestrator),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), "The resource group name. Omit to list every virtual network in the subscription.", IsRequired: false, Aliases: ["g"], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["g"] = "resource-group",
            }
        );

        private static readonly CommandMetadata s_deleteVirtualNetwork_CLI = new(
            Name: "DeleteVirtualNetworksProcessor",
            InvocationName: "network vnet delete",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.DeleteVirtualNetworksProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.DeleteVirtualNetworksProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["name"]            = new("VirtualNetworkName", "name", typeof(string), VirtualNetworkNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["n"] = "name",
                ["g"] = "resource-group",
            }
        );

        // ── Network security group: CLI ──
        private static readonly CommandMetadata s_newNetworkSecurityGroup_CLI = new(
            Name: "CreateOrUpdateNetworkSecurityGroupsProcessor_Customization",
            InvocationName: "network nsg create",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.CreateOrUpdateNetworkSecurityGroupsProcessor_Customization",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.CreateOrUpdateNetworkSecurityGroupsProcessor_Customization),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["name"]            = new("NetworkSecurityGroupName", "name", typeof(string), NetworkSecurityGroupCreateNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
                ["location"]        = new("Location", "location", typeof(string), $"{NetworkSecurityGroupLocationHelp} {DefaultLocationHelp}", IsRequired: false, Aliases: ["l"], AllowedValues: []),
                ["tags"]            = new("TagSpecs", "tags", typeof(List<string>), TagsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["n"] = "name",
                ["g"] = "resource-group",
                ["l"] = "location",
            }
        );

        private static readonly CommandMetadata s_getNetworkSecurityGroup_CLI = new(
            Name: "GetNetworkSecurityGroupsProcessor",
            InvocationName: "network nsg show",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.GetNetworkSecurityGroupsProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.GetNetworkSecurityGroupsProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["name"]            = new("NetworkSecurityGroupName", "name", typeof(string), NetworkSecurityGroupNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
                ["expand"]          = new("Expand", "expand", typeof(string), ExpandHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["n"] = "name",
                ["g"] = "resource-group",
            }
        );

        private static readonly CommandMetadata s_listNetworkSecurityGroup_CLI = new(
            Name: "ListAllNetworkSecurityGroupsProcessor_Orchestrator",
            InvocationName: "network nsg list",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.ListAllNetworkSecurityGroupsProcessor_Orchestrator",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.ListAllNetworkSecurityGroupsProcessor_Orchestrator),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), "The resource group name. Omit to list every network security group in the subscription.", IsRequired: false, Aliases: ["g"], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["g"] = "resource-group",
            }
        );

        private static readonly CommandMetadata s_deleteNetworkSecurityGroup_CLI = new(
            Name: "DeleteNetworkSecurityGroupsProcessor",
            InvocationName: "network nsg delete",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.DeleteNetworkSecurityGroupsProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.DeleteNetworkSecurityGroupsProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["name"]            = new("NetworkSecurityGroupName", "name", typeof(string), NetworkSecurityGroupNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["n"] = "name",
                ["g"] = "resource-group",
            }
        );

        // ── Subnet: CLI ──
        private static readonly CommandMetadata s_newSubnet_CLI = new(
            Name: "CreateOrUpdateSubnetsProcessor_Customization",
            InvocationName: "network vnet subnet create",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.CreateOrUpdateSubnetsProcessor_Customization",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.CreateOrUpdateSubnetsProcessor_Customization),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"]                               = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["resource-group"]                                = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
                ["vnet-name"]                                     = new("VirtualNetworkName", "vnet-name", typeof(string), VirtualNetworkNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["name"]                                          = new("SubnetName", "name", typeof(string), SubnetCreateNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["address-prefixes"]                              = new("AddressPrefixes", "address-prefixes", typeof(List<string>), SubnetPrefixesHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["network-security-group"]                        = new("NetworkSecurityGroup", "network-security-group", typeof(string), SubnetNetworkSecurityGroupHelp, IsRequired: false, Aliases: ["-nsg"], AllowedValues: []),
                ["route-table"]                                   = new("RouteTable", "route-table", typeof(string), SubnetRouteTableHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["nat-gateway"]                                   = new("NatGateway", "nat-gateway", typeof(string), SubnetNatGatewayHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["service-endpoints"]                             = new("ServiceEndpointServices", "service-endpoints", typeof(List<string>), SubnetServiceEndpointsHelp, IsRequired: false, Aliases: ["-endpoints"], AllowedValues: []),
                ["service-endpoint-policy"]                       = new("ServiceEndpointPolicyNames", "service-endpoint-policy", typeof(List<string>), SubnetServiceEndpointPoliciesHelp, IsRequired: false, Aliases: ["-service-endpoint-policies", "-policies"], AllowedValues: []),
                ["delegations"]                                   = new("DelegatedServices", "delegations", typeof(List<string>), SubnetDelegationsHelp, IsRequired: false, Aliases: ["-delegated-services"], AllowedValues: []),
                ["ipam-allocations"]                              = new("IpamPoolPrefixAllocationSpecs", "ipam-allocations", typeof(List<List<string>>), SubnetIpamAllocationsHelp, IsRequired: false, Aliases: ["-ipam-pool-prefix-allocations"], AllowedValues: []),
                ["private-endpoint-network-policies"]             = new("PrivateEndpointNetworkPolicies", "private-endpoint-network-policies", typeof(string), SubnetPrivateEndpointPoliciesHelp, IsRequired: false, Aliases: ["-ple-network-policies"], AllowedValues: s_privateEndpointPolicies),
                ["private-link-service-network-policies"]         = new("PrivateLinkServiceNetworkPolicies", "private-link-service-network-policies", typeof(string), SubnetPrivateLinkServicePoliciesHelp, IsRequired: false, Aliases: ["-pls-network-policies"], AllowedValues: s_privateLinkServicePolicies),
                ["disable-private-endpoint-network-policies"]     = new("DisablePrivateEndpointNetworkPolicies", "disable-private-endpoint-network-policies", typeof(bool), SubnetDisablePrivateEndpointPoliciesHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["disable-private-link-service-network-policies"] = new("DisablePrivateLinkServiceNetworkPolicies", "disable-private-link-service-network-policies", typeof(bool), SubnetDisablePrivateLinkServicePoliciesHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["sharing-scope"]                                 = new("SharingScope", "sharing-scope", typeof(string), SubnetSharingScopeHelp, IsRequired: false, Aliases: [], AllowedValues: s_sharingScopes),
                ["default-outbound-access"]                       = new("DefaultOutboundAccessValue", "default-outbound-access", typeof(bool), SubnetDefaultOutboundHelp, IsRequired: false, Aliases: ["-default-outbound"], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["g"]                            = "resource-group",
                ["n"]                            = "name",
                ["nsg"]                          = "network-security-group",
                ["endpoints"]                    = "service-endpoints",
                ["service-endpoint-policies"]    = "service-endpoint-policy",
                ["policies"]                     = "service-endpoint-policy",
                ["delegated-services"]           = "delegations",
                ["ipam-pool-prefix-allocations"] = "ipam-allocations",
                ["ple-network-policies"]         = "private-endpoint-network-policies",
                ["pls-network-policies"]         = "private-link-service-network-policies",
                ["default-outbound"]             = "default-outbound-access",
            }
        );

        private static readonly CommandMetadata s_getSubnet_CLI = new(
            Name: "GetSubnetsProcessor",
            InvocationName: "network vnet subnet show",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.GetSubnetsProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.GetSubnetsProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
                ["vnet-name"]       = new("VirtualNetworkName", "vnet-name", typeof(string), VirtualNetworkNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["name"]            = new("SubnetName", "name", typeof(string), SubnetNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["expand"]          = new("Expand", "expand", typeof(string), ExpandHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["g"] = "resource-group",
                ["n"] = "name",
            }
        );

        private static readonly CommandMetadata s_listSubnet_CLI = new(
            Name: "ListSubnetsProcessor",
            InvocationName: "network vnet subnet list",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.ListSubnetsProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.ListSubnetsProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
                ["vnet-name"]       = new("VirtualNetworkName", "vnet-name", typeof(string), VirtualNetworkNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["g"] = "resource-group",
            }
        );

        private static readonly CommandMetadata s_deleteSubnet_CLI = new(
            Name: "DeleteSubnetsProcessor",
            InvocationName: "network vnet subnet delete",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.DeleteSubnetsProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.DeleteSubnetsProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
                ["vnet-name"]       = new("VirtualNetworkName", "vnet-name", typeof(string), VirtualNetworkNameHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["name"]            = new("SubnetName", "name", typeof(string), SubnetNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["g"] = "resource-group",
                ["n"] = "name",
            }
        );

        // ── Public IP address: CLI ──
        private static readonly CommandMetadata s_newPublicIpAddress_CLI = new(
            Name: "CreateOrUpdatePublicIPAddressesProcessor_Customization",
            InvocationName: "network public-ip create",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.CreateOrUpdatePublicIPAddressesProcessor_Customization",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.CreateOrUpdatePublicIPAddressesProcessor_Customization),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"]      = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["name"]                 = new("PublicIpAddressName", "name", typeof(string), PublicIpCreateNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["location"]             = new("Location", "location", typeof(string), $"{PublicIpLocationHelp} {DefaultLocationHelp}", IsRequired: false, Aliases: ["l"], AllowedValues: []),
                ["resource-group"]       = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
                ["sku"]                  = new("SkuName", "sku", typeof(string), PublicIpSkuHelp, IsRequired: false, Aliases: [], AllowedValues: s_publicIpSkus),
                ["tier"]                 = new("SkuTier", "tier", typeof(string), PublicIpTierHelp, IsRequired: false, Aliases: [], AllowedValues: s_publicIpTiers),
                ["allocation-method"]    = new("PublicIPAllocationMethod", "allocation-method", typeof(string), PublicIpAllocationHelp, IsRequired: false, Aliases: [], AllowedValues: s_publicIpAllocationMethods),
                ["version"]              = new("PublicIPAddressVersion", "version", typeof(string), PublicIpVersionHelp, IsRequired: false, Aliases: [], AllowedValues: s_ipVersions),
                ["dns-name"]             = new("DnsSettingsDomainNameLabel", "dns-name", typeof(string), PublicIpDnsNameHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["dns-name-scope"]       = new("DnsSettingsDomainNameLabelScope", "dns-name-scope", typeof(string), PublicIpDnsNameScopeHelp, IsRequired: false, Aliases: [], AllowedValues: s_publicIpDnsNameScopes),
                ["reverse-fqdn"]         = new("DnsSettingsReverseFqdn", "reverse-fqdn", typeof(string), PublicIpReverseFqdnHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["idle-timeout"]         = new("IdleTimeoutInMinutes", "idle-timeout", typeof(int), PublicIpIdleTimeoutHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["ip-address"]           = new("IpAddress", "ip-address", typeof(string), PublicIpAddressHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["ip-tags"]              = new("IpTagSpecs", "ip-tags", typeof(List<string>), PublicIpTagsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["public-ip-prefix"]     = new("PublicIpPrefix", "public-ip-prefix", typeof(string), PublicIpPrefixHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["protection-mode"]      = new("DdosSettingsProtectionMode", "protection-mode", typeof(string), PublicIpDdosModeHelp, IsRequired: false, Aliases: [], AllowedValues: s_publicIpDdosModes),
                ["ddos-protection-plan"] = new("DdosProtectionPlan", "ddos-protection-plan", typeof(string), PublicIpDdosPlanHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["ddos-custom-policy"]   = new("DdosCustomPolicy", "ddos-custom-policy", typeof(string), PublicIpDdosPolicyHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["zone"]                 = new("Zones", "zone", typeof(List<string>), PublicIpZonesHelp, IsRequired: false, Aliases: ["z"], AllowedValues: s_publicIpZones),
                ["edge-zone"]            = new("ExtendedLocationName", "edge-zone", typeof(string), EdgeZoneHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["tags"]                 = new("TagSpecs", "tags", typeof(List<string>), TagsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["g"]                    = "resource-group",
                ["n"]                    = "name",
                ["l"]                    = "location",
                ["z"]                    = "zone",
                ["ddos-protection-mode"] = "protection-mode",
            }
        );

        private static readonly CommandMetadata s_getPublicIpAddress_CLI = new(
            Name: "GetPublicIPAddressesProcessor",
            InvocationName: "network public-ip show",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.GetPublicIPAddressesProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.GetPublicIPAddressesProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["name"]            = new("PublicIpAddressName", "name", typeof(string), PublicIpNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
                ["expand"]          = new("Expand", "expand", typeof(string), ExpandHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["n"] = "name",
                ["g"] = "resource-group",
            }
        );

        private static readonly CommandMetadata s_listPublicIpAddress_CLI = new(
            Name: "ListAllPublicIPAddressesProcessor_Orchestrator",
            InvocationName: "network public-ip list",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.ListAllPublicIPAddressesProcessor_Orchestrator",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.ListAllPublicIPAddressesProcessor_Orchestrator),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), "The resource group name. Omit to list every public IP address in the subscription.", IsRequired: false, Aliases: ["g"], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["g"] = "resource-group",
            }
        );

        private static readonly CommandMetadata s_deletePublicIpAddress_CLI = new(
            Name: "DeletePublicIPAddressesProcessor",
            InvocationName: "network public-ip delete",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.DeletePublicIPAddressesProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.DeletePublicIPAddressesProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["name"]            = new("PublicIpAddressName", "name", typeof(string), PublicIpNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["n"] = "name",
                ["g"] = "resource-group",
            }
        );

        // ── Network interface: CLI ──
        private static readonly CommandMetadata s_newNetworkInterface_CLI = new(
            Name: "CreateOrUpdateNetworkInterfacesProcessor_Customization",
            InvocationName: "network nic create",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.CreateOrUpdateNetworkInterfacesProcessor_Customization",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.CreateOrUpdateNetworkInterfacesProcessor_Customization),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"]            = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["name"]                       = new("NetworkInterfaceName", "name", typeof(string), NicCreateNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["location"]                   = new("Location", "location", typeof(string), $"{NicLocationHelp} {DefaultLocationHelp}", IsRequired: false, Aliases: ["l"], AllowedValues: []),
                ["resource-group"]             = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
                ["subnet"]                     = new("Subnet", "subnet", typeof(string), NicSubnetHelp, IsRequired: true, Aliases: [], AllowedValues: []),
                ["vnet-name"]                  = new("VnetName", "vnet-name", typeof(string), NicVnetNameHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["public-ip-address"]          = new("PublicIpAddress", "public-ip-address", typeof(string), NicPublicIpHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["network-security-group"]     = new("NetworkSecurityGroup", "network-security-group", typeof(string), NicSecurityGroupHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["private-ip-address"]         = new("PrivateIpAddress", "private-ip-address", typeof(string), NicPrivateIpHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["private-ip-address-version"] = new("PrivateIpAddressVersion", "private-ip-address-version", typeof(string), NicPrivateIpVersionHelp, IsRequired: false, Aliases: [], AllowedValues: s_ipVersions),
                ["accelerated-networking"]     = new("EnableAcceleratedNetworking", "accelerated-networking", typeof(bool), NicAcceleratedNetworkingHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["ip-forwarding"]              = new("EnableIPForwarding", "ip-forwarding", typeof(bool), NicIpForwardingHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["dns-servers"]                = new("DnsSettingsDnsServers", "dns-servers", typeof(List<string>), DnsServersHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["internal-dns-name"]          = new("DnsSettingsInternalDnsNameLabel", "internal-dns-name", typeof(string), NicInternalDnsNameHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["edge-zone"]                  = new("ExtendedLocationName", "edge-zone", typeof(string), EdgeZoneHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["tags"]                       = new("TagSpecs", "tags", typeof(List<string>), TagsHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["g"] = "resource-group",
                ["n"] = "name",
                ["l"] = "location",
            }
        );

        private static readonly CommandMetadata s_getNetworkInterface_CLI = new(
            Name: "GetNetworkInterfacesProcessor",
            InvocationName: "network nic show",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.GetNetworkInterfacesProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.GetNetworkInterfacesProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["name"]            = new("NetworkInterfaceName", "name", typeof(string), NicNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
                ["expand"]          = new("Expand", "expand", typeof(string), ExpandHelp, IsRequired: false, Aliases: [], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["n"] = "name",
                ["g"] = "resource-group",
            }
        );

        private static readonly CommandMetadata s_listNetworkInterface_CLI = new(
            Name: "ListNetworkInterfacesProcessor_Orchestrator",
            InvocationName: "network nic list",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.ListNetworkInterfacesProcessor_Orchestrator",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.ListNetworkInterfacesProcessor_Orchestrator),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), "The resource group name. Omit to list every network interface in the subscription.", IsRequired: false, Aliases: ["g"], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["g"] = "resource-group",
            }
        );

        private static readonly CommandMetadata s_deleteNetworkInterface_CLI = new(
            Name: "DeleteNetworkInterfacesProcessor",
            InvocationName: "network nic delete",
            Aliases: [],
            FullName: "Microsoft.Azure.Azclips.Extensions.Network.Processors.DeleteNetworkInterfacesProcessor",
            AssemblyName: "Microsoft.Azure.Azclips.Extensions.Network",
            ProcessorType: typeof(Processors.DeleteNetworkInterfacesProcessor),
            Parameters: new Dictionary<string, ParameterMetadata>
            {
                ["subscription-id"] = new("SubscriptionId", "subscription-id", typeof(string), SubscriptionHelp, IsRequired: false, Aliases: [], AllowedValues: []),
                ["name"]            = new("NetworkInterfaceName", "name", typeof(string), NicNameHelp, IsRequired: true, Aliases: ["n"], AllowedValues: []),
                ["resource-group"]  = new("ResourceGroupName", "resource-group", typeof(string), ResourceGroupHelp, IsRequired: true, Aliases: ["g"], AllowedValues: []),
            },
            ParameterAliases: new Dictionary<string, string>
            {
                ["n"] = "name",
                ["g"] = "resource-group",
            }
        );

        // ── Dispatch tables ──
        private static readonly Dictionary<string, CommandMetadata> s_psTable = new()
        {
            ["New-AzVirtualNetwork"]            = s_newVirtualNetwork_PS,
            ["Get-AzVirtualNetwork_Get"]        = s_getVirtualNetwork_PS,
            ["Get-AzVirtualNetwork_List"]       = s_listVirtualNetwork_PS,
            ["Remove-AzVirtualNetwork"]         = s_deleteVirtualNetwork_PS,
            ["New-AzNetworkSecurityGroup"]      = s_newNetworkSecurityGroup_PS,
            ["Get-AzNetworkSecurityGroup_Get"]  = s_getNetworkSecurityGroup_PS,
            ["Get-AzNetworkSecurityGroup_List"] = s_listNetworkSecurityGroup_PS,
            ["Remove-AzNetworkSecurityGroup"]   = s_deleteNetworkSecurityGroup_PS,
            ["New-AzPublicIpAddress"]           = s_newPublicIpAddress_PS,
            ["Get-AzPublicIpAddress_Get"]       = s_getPublicIpAddress_PS,
            ["Get-AzPublicIpAddress_List"]      = s_listPublicIpAddress_PS,
            ["Remove-AzPublicIpAddress"]        = s_deletePublicIpAddress_PS,
            ["New-AzNetworkInterface"]          = s_newNetworkInterface_PS,
            ["Get-AzNetworkInterface_Get"]      = s_getNetworkInterface_PS,
            ["Get-AzNetworkInterface_List"]     = s_listNetworkInterface_PS,
            ["Remove-AzNetworkInterface"]       = s_deleteNetworkInterface_PS,
        };

        // Each key is the full command path after the executable name. It starts with an [ExtensionVerb] value.
        private static readonly Dictionary<string, CommandMetadata> s_cliTable = new()
        {
            ["network vnet create"]        = s_newVirtualNetwork_CLI,
            ["network vnet show"]          = s_getVirtualNetwork_CLI,
            ["network vnet list"]          = s_listVirtualNetwork_CLI,
            ["network vnet delete"]        = s_deleteVirtualNetwork_CLI,
            ["network nsg create"]         = s_newNetworkSecurityGroup_CLI,
            ["network nsg show"]           = s_getNetworkSecurityGroup_CLI,
            ["network nsg list"]           = s_listNetworkSecurityGroup_CLI,
            ["network nsg delete"]         = s_deleteNetworkSecurityGroup_CLI,
            ["network vnet subnet create"] = s_newSubnet_CLI,
            ["network vnet subnet show"]   = s_getSubnet_CLI,
            ["network vnet subnet list"]   = s_listSubnet_CLI,
            ["network vnet subnet delete"] = s_deleteSubnet_CLI,
            ["network public-ip create"]   = s_newPublicIpAddress_CLI,
            ["network public-ip show"]     = s_getPublicIpAddress_CLI,
            ["network public-ip list"]     = s_listPublicIpAddress_CLI,
            ["network public-ip delete"]   = s_deletePublicIpAddress_CLI,
            ["network nic create"]         = s_newNetworkInterface_CLI,
            ["network nic show"]           = s_getNetworkInterface_CLI,
            ["network nic list"]           = s_listNetworkInterface_CLI,
            ["network nic delete"]         = s_deleteNetworkInterface_CLI,
        };

        // Adds the --profile / -Profile override to every command. The Engine resolves the named
        // profile before the processor runs.
        static ExtensionIndex()
        {
            foreach (var metadata in s_psTable.Values)
            {
                AddProfile(metadata, "Profile");
            }

            // A CLI command has one parameter set, so the binder can check the required options.
            // PowerShell checks its own parameter sets in the cmdlets.
            foreach (var (command, metadata) in s_cliTable.ToArray())
            {
                AddProfile(metadata, "profile");
                s_cliTable[command] = metadata with
                {
                    ParameterSets = new Dictionary<string, ParameterSetMetadata>
                    {
                        ["Default"] = new("Default", IsDefault: true, Parameters: metadata.Parameters.Values.ToDictionary(
                            parameter => parameter.Name,
                            parameter => new ParameterReference(parameter.Name, parameter.IsRequired))),
                    },
                };
            }
        }

        private static void AddProfile(CommandMetadata metadata, string invocationName)
            => metadata.Parameters.Add(invocationName, new ParameterMetadata("Profile", invocationName, typeof(string), "Use the named profile for this command (overrides the active profile).", IsRequired: false, Aliases: [], AllowedValues: []));

        // ── Lookup ──
        public CommandMetadata GetCommandMetadata(string name, ClientType clientType)
            => GetTable(clientType).TryGetValue(name, out var metadata)
                ? metadata
                : throw new KeyNotFoundException($"Command '{name}' not found for client type '{clientType}'.");

        public IReadOnlyDictionary<string, CommandMetadata> GetCommandTable(ClientType clientType) => GetTable(clientType);

        public IEnumerable<CommandMetadata> GetAllCommands(ClientType clientType) => GetTable(clientType).Values;

        public IEnumerable<string> GetCommandKeys(ClientType clientType) => GetTable(clientType).Keys;

        private static Dictionary<string, CommandMetadata> GetTable(ClientType clientType) => clientType switch
        {
            ClientType.PowerShell => s_psTable,
            ClientType.CLI => s_cliTable,
            _ => throw new ArgumentException($"Client type '{clientType}' is not supported.")
        };
    }
}

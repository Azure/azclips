// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Network.Models;

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>
/// Create behind <c>az network vnet create</c> and <c>New-AzVirtualNetwork</c>. It builds the body from
/// simple text values and inline subnets. A PUT on an existing virtual network replaces it.
/// </summary>
public class CreateOrUpdateVirtualNetworksProcessor_Customization : CreateOrUpdateVirtualNetworksProcessor
{
    private const string DefaultAddressPrefix = "10.0.0.0/16";

    /// <summary>Tags as <c>KEY[=VALUE]</c> texts.</summary>
    public List<string>? TagSpecs { get; set; }

    /// <summary>
    /// Subnets from PowerShell: hashtables, <see cref="Subnet"/> objects, one text of <c>KEY=VALUE</c>
    /// words, or a list of such words. Wins over the other subnet inputs.
    /// </summary>
    public List<object>? SubnetInputs { get; set; }

    /// <summary>
    /// Subnets as <c>KEY=VALUE</c> words, one inner list for each subnet. Wins over
    /// <see cref="SubnetNames"/> and <see cref="SubnetAddressPrefixes"/>.
    /// </summary>
    public List<List<string>>? SubnetSpecs { get; set; }

    /// <summary>One name for each subnet.</summary>
    public List<string>? SubnetNames { get; set; }

    /// <summary>One list of address prefixes for each name in <see cref="SubnetNames"/>, by position.</summary>
    public List<List<string>>? SubnetAddressPrefixes { get; set; }

    /// <summary>Resource IDs of the IP allocations.</summary>
    public List<string>? IpAllocationIds { get; set; }

    /// <summary>Resource IDs of the IPAM pools for the address space.</summary>
    public List<string>? IpamPoolIds { get; set; }

    // These two hide the generated properties. There, a blank policy also creates the encryption object.

    /// <summary>
    /// Enables or disables encryption. Null means "not given". A policy alone then sends <c>false</c>.
    /// </summary>
    public new bool? EncryptionEnabled { get; set; }

    /// <summary>The encryption policy. It is also sent when <see cref="EncryptionEnabled"/> is not given.</summary>
    public new string? EncryptionEnforcement { get; set; }

    protected override async Task BeforeProcessAsync()
    {
        await base.BeforeProcessAsync();

        // All input errors come from here, before the first request.
        VirtualNetwork virtualNetwork = BuildVirtualNetwork();
        virtualNetwork.Location = await ResolveLocationAsync(Location, SubscriptionId, ResourceGroupName);
        Body = virtualNetwork;
    }

    // Starts from a new object, so that a blank input that the engine set on the generated properties
    // leaves no empty object in the body.
    private VirtualNetwork BuildVirtualNetwork()
    {
        VirtualNetwork virtualNetwork = new()
        {
            Tags = NetworkInput.ParseTags(TagSpecs),
            EnableDdosProtection = EnableDdosProtection,
            EnableVmProtection = EnableVmProtection,
            FlowTimeoutInMinutes = FlowTimeoutInMinutes
        };

        SetAddressSpace(virtualNetwork);

        if (NetworkInput.Values(DhcpOptionsDnsServers) is { } dnsServers)
        {
            virtualNetwork.DhcpOptionsDnsServers = dnsServers;
        }

        if (NetworkResourceId.Resolve(
            DdosProtectionPlanId, NetworkResourceId.DdosProtectionPlans, SubscriptionId, ResourceGroupName) is { } planId)
        {
            virtualNetwork.DdosProtectionPlanId = planId;
        }

        if (!string.IsNullOrWhiteSpace(BgpCommunitiesVirtualNetworkCommunity))
        {
            virtualNetwork.BgpCommunitiesVirtualNetworkCommunity = BgpCommunitiesVirtualNetworkCommunity;
        }

        if (EncryptionEnabled is { } encryptionEnabled)
        {
            virtualNetwork.EncryptionEnabled = encryptionEnabled;
        }

        if (!string.IsNullOrWhiteSpace(EncryptionEnforcement))
        {
            virtualNetwork.EncryptionEnforcement = EncryptionEnforcement;
        }

        if (!string.IsNullOrWhiteSpace(ExtendedLocationName))
        {
            virtualNetwork.ExtendedLocationName = ExtendedLocationName;
            virtualNetwork.ExtendedLocationType = NetworkInput.EdgeZoneType;
        }

        if (!string.IsNullOrWhiteSpace(PrivateEndpointVNetPolicies))
        {
            virtualNetwork.PrivateEndpointVNetPolicies = PrivateEndpointVNetPolicies;
        }

        if (NetworkInput.Values(IpAllocationIds) is { } ipAllocationIds)
        {
            virtualNetwork.IpAllocations = ipAllocationIds.Select(ToIpAllocation).ToList();
        }

        if (NetworkInput.Values(SummarizedGatewayPrefixesAddressPrefixes) is { } summarizedGatewayPrefixes)
        {
            virtualNetwork.SummarizedGatewayPrefixesAddressPrefixes = summarizedGatewayPrefixes;
        }

        if (new InlineSubnetParser(SubscriptionId, ResourceGroupName)
            .Parse(SubnetInputs, SubnetSpecs, SubnetNames, SubnetAddressPrefixes) is { } subnets)
        {
            virtualNetwork.Subnets = subnets;
        }

        return virtualNetwork;
    }

    private void SetAddressSpace(VirtualNetwork virtualNetwork)
    {
        // A list with only blank values is sent as given, so that Azure rejects it.
        IList<string>? addressPrefixes = NetworkInput.Values(AddressSpaceAddressPrefixes) ?? AddressSpaceAddressPrefixes;
        if (NetworkInput.Values(IpamPoolIds) is { } poolIds)
        {
            virtualNetwork.AddressSpaceIpamPoolPrefixAllocations =
                poolIds.Select(poolId => new IpamPoolPrefixAllocation
                {
                    PoolId = NetworkResourceId.RequireId(poolId, NetworkInput.IpamPool)
                }).ToList();

            if (addressPrefixes is not null)
            {
                virtualNetwork.AddressSpaceAddressPrefixes = addressPrefixes;
            }
        }
        else
        {
            virtualNetwork.AddressSpaceAddressPrefixes = addressPrefixes is { Count: > 0 } ? addressPrefixes : [DefaultAddressPrefix];
        }
    }

    private static SubResource ToIpAllocation(string id)
        => new() { Id = NetworkResourceId.RequireId(id, "IP allocation") };
}

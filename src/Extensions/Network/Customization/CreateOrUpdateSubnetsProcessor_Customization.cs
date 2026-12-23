// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Network.Models;

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>
/// Creates or replaces one subnet from simple text values, such as resource names, service names and
/// IPAM allocation words.
/// </summary>
public class CreateOrUpdateSubnetsProcessor_Customization : CreateOrUpdateSubnetsProcessor
{
    private const string IpamOption = "--ipam-allocations";
    private const string IpamFormat = "id=POOL_ID [number-of-ip-addresses=NUMBER]";
    private const string DefaultPrivateEndpointPolicies = "Disabled";
    private const string DefaultPrivateLinkServicePolicies = "Enabled";

    private static readonly string[] s_ipamKeys = ["id", "number-of-ip-addresses"];

    /// <summary>Name or resource ID of the network security group.</summary>
    public string? NetworkSecurityGroup { get; set; }

    /// <summary>Name or resource ID of the route table.</summary>
    public string? RouteTable { get; set; }

    /// <summary>Name or resource ID of the NAT gateway.</summary>
    public string? NatGateway { get; set; }

    /// <summary>Service names for the service endpoints, for example <c>Microsoft.Storage</c>.</summary>
    public List<string>? ServiceEndpointServices { get; set; }

    /// <summary>Names or resource IDs of the service endpoint policies.</summary>
    public List<string>? ServiceEndpointPolicyNames { get; set; }

    /// <summary>Service names for the delegations, for example <c>Microsoft.Web/serverFarms</c>.</summary>
    public List<string>? DelegatedServices { get; set; }

    /// <summary>
    /// IPAM allocation words, one inner list for each use of the option:
    /// <c>id=POOL_ID number-of-ip-addresses=256</c>.
    /// </summary>
    public List<List<string>>? IpamPoolPrefixAllocationSpecs { get; set; }

    /// <summary>Deprecated. Wins over <c>PrivateEndpointNetworkPolicies</c>.</summary>
    public bool? DisablePrivateEndpointNetworkPolicies { get; set; }

    /// <summary>Deprecated. Wins over <c>PrivateLinkServiceNetworkPolicies</c>.</summary>
    public bool? DisablePrivateLinkServiceNetworkPolicies { get; set; }

    /// <summary>Default outbound access. Null means "not given", and the API default applies.</summary>
    public bool? DefaultOutboundAccessValue { get; set; }

    protected override async Task BeforeProcessAsync()
    {
        await base.BeforeProcessAsync();

        if (DisablePrivateEndpointNetworkPolicies is not null)
        {
            await WarnAsync(
                "--disable-private-endpoint-network-policies is deprecated. Use --private-endpoint-network-policies instead.");
        }

        if (DisablePrivateLinkServiceNetworkPolicies is not null)
        {
            await WarnAsync(
                "--disable-private-link-service-network-policies is deprecated. Use --private-link-service-network-policies instead.");
        }
    }

    // Builds a new subnet from the inputs on each call and does not change them. Only values that
    // are given are assigned, because a null assignment can put an empty object in the body.
    protected override Subnet? CreateRequestBody()
    {
        Subnet subnet = new();

        // Azure takes the prefixes from the IPAM pool, so given prefixes are not sent with one.
        if (ParseIpamAllocations(IpamPoolPrefixAllocationSpecs) is { } allocations)
        {
            subnet.IpamPoolPrefixAllocations = allocations;
        }
        else if (NetworkInput.Values(AddressPrefixes) is { } addressPrefixes)
        {
            subnet.AddressPrefixes = addressPrefixes;
        }

        if (ResolveId(NetworkSecurityGroup, NetworkResourceId.NetworkSecurityGroups) is { } networkSecurityGroupId)
        {
            subnet.NetworkSecurityGroupId = networkSecurityGroupId;
        }

        if (ResolveId(RouteTable, NetworkResourceId.RouteTables) is { } routeTableId)
        {
            subnet.RouteTableId = routeTableId;
        }

        if (ResolveId(NatGateway, NetworkResourceId.NatGateways) is { } natGatewayId)
        {
            subnet.NatGatewayId = natGatewayId;
        }

        if (NetworkSubnetValues.ServiceEndpoints(ServiceEndpointServices) is { } serviceEndpoints)
        {
            subnet.ServiceEndpoints = serviceEndpoints;
        }

        if (NetworkSubnetValues.ServiceEndpointPolicies(
            ServiceEndpointPolicyNames, SubscriptionId, ResourceGroupName) is { } serviceEndpointPolicies)
        {
            subnet.ServiceEndpointPolicies = serviceEndpointPolicies;
        }

        if (NetworkSubnetValues.Delegations(DelegatedServices) is { } delegations)
        {
            subnet.Delegations = delegations;
        }

        // Subnet create always sends both policies. Inline subnets of a virtual network do not.
        subnet.PrivateEndpointNetworkPolicies =
            NetworkSubnetValues.NetworkPolicies(DisablePrivateEndpointNetworkPolicies)
            ?? ValueOrDefault(PrivateEndpointNetworkPolicies, DefaultPrivateEndpointPolicies);
        subnet.PrivateLinkServiceNetworkPolicies =
            NetworkSubnetValues.NetworkPolicies(DisablePrivateLinkServiceNetworkPolicies)
            ?? ValueOrDefault(PrivateLinkServiceNetworkPolicies, DefaultPrivateLinkServicePolicies);

        if (DefaultOutboundAccessValue is { } defaultOutboundAccess)
        {
            subnet.DefaultOutboundAccess = defaultOutboundAccess;
        }

        if (!string.IsNullOrWhiteSpace(SharingScope))
        {
            subnet.SharingScope = SharingScope;
        }

        return subnet;
    }

    private static string ValueOrDefault(string? value, string defaultValue)
        => string.IsNullOrWhiteSpace(value) ? defaultValue : value;

    private string? ResolveId(string? nameOrId, string resourceType)
        => NetworkResourceId.Resolve(nameOrId, resourceType, SubscriptionId, ResourceGroupName);

    /// <summary>
    /// Reads the words of each use of the option on its own. Each pool ID starts a new allocation. A
    /// number belongs to the pool ID before it. If that pool already has a number, or there is no pool
    /// ID before it, the number belongs to the next pool ID. Without a next pool ID, the last number
    /// wins. Returns null when there are no words.
    /// </summary>
    /// <exception cref="InvalidInputException">A word is not valid, or one use has a number but no pool ID.</exception>
    private static List<IpamPoolPrefixAllocation>? ParseIpamAllocations(List<List<string>>? specs)
    {
        List<IpamPoolPrefixAllocation> allocations = [];
        foreach (List<string> spec in specs ?? [])
        {
            List<string> words = NetworkInput.Values(spec) ?? [];
            IpamPoolPrefixAllocation? current = null;
            string? pendingNumber = null;
            foreach (string word in words)
            {
                (string key, string value) = NetworkResourceId.IsId(word)
                    ? ("id", word)
                    : NetworkInput.SplitKeyValue(word, IpamOption, IpamFormat);

                switch (NetworkInput.NormalizeKey(key))
                {
                    case "id":
                        if (string.IsNullOrWhiteSpace(value))
                        {
                            throw AzclipsErrorException.InvalidInput(
                                $"The pool ID is empty in {IpamOption}. Expected {IpamFormat}.");
                        }

                        current = new IpamPoolPrefixAllocation
                        {
                            PoolId = NetworkResourceId.RequireId(value, NetworkInput.IpamPool),
                            NumberOfIpAddresses = pendingNumber
                        };
                        pendingNumber = null;
                        allocations.Add(current);
                        break;

                    case "numberofipaddresses":
                        if (string.IsNullOrWhiteSpace(value))
                        {
                            break;
                        }

                        if (current is { NumberOfIpAddresses: null })
                        {
                            current.NumberOfIpAddresses = value;
                        }
                        else
                        {
                            pendingNumber = value;
                        }

                        break;

                    default:
                        throw NetworkInput.UnknownKey(key, IpamOption, s_ipamKeys);
                }
            }

            if (words.Count > 0 && current is null)
            {
                throw AzclipsErrorException.InvalidInput(
                    $"'{string.Join(' ', words)}' in {IpamOption} has no pool ID. Expected {IpamFormat}.");
            }

            if (current is not null && pendingNumber is not null)
            {
                current.NumberOfIpAddresses = pendingNumber;
            }
        }

        return allocations.Count == 0 ? null : allocations;
    }
}

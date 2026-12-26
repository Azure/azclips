// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections;
using System.Globalization;
using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Network.Models;

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>
/// Builds the subnets inside the virtual network create body. Do not use it for subnet create, which
/// has a different address prefix rule.
/// </summary>
internal sealed class InlineSubnetParser(string subscriptionId, string resourceGroupName)
{
    private const string ObjectOption = "-Subnet";
    private const string TextOption = "--subnets";

    // The error for an unknown key shows this list.
    private static readonly string[] s_supportedKeys =
    [
        "name",
        "address-prefix",
        "address-prefixes",
        "nsg",
        "network-security-group",
        "route-table",
        "nat-gateway",
        "default-outbound-access",
        "service-endpoints",
        "service-endpoint-policy",
        "delegations",
        "ipam-pool-prefix-allocations",
        "disable-private-endpoint-network-policies",
        "disable-private-link-service-network-policies"
    ];

    // Other normalized forms of the supported keys.
    private static readonly Dictionary<string, string> s_keyAliases = new(StringComparer.Ordinal)
    {
        ["networksecuritygroup"] = "nsg",
        ["serviceendpoint"] = "service-endpoints",
        ["serviceendpointpolicies"] = "service-endpoint-policy",
        ["delegation"] = "delegations",
        ["ipampoolprefixallocation"] = "ipam-pool-prefix-allocations"
    };

    /// <summary>
    /// Reads the first source that is not empty and ignores the others. Returns null when all are empty.
    /// </summary>
    /// <exception cref="InvalidInputException">The selected source is not valid.</exception>
    internal List<Subnet>? Parse(
        IEnumerable<object>? inputs,
        IEnumerable<List<string>>? specs,
        List<string>? names,
        List<List<string>>? addressPrefixes)
    {
        List<object> givenInputs = inputs?
            .Where(input => input is not null && !(input is string text && string.IsNullOrWhiteSpace(text)))
            .ToList() ?? [];
        if (givenInputs.Count > 0)
        {
            return givenInputs.Select(FromInput).ToList();
        }

        List<List<string>> givenSpecs = specs?.Where(spec => NetworkInput.Values(spec) is not null).ToList() ?? [];
        if (givenSpecs.Count > 0)
        {
            return givenSpecs.Select(spec => FromWords(spec, TextOption)).ToList();
        }

        return FromNames(names ?? [], addressPrefixes ?? []);
    }

    private Subnet FromInput(object input) => input switch
    {
        Subnet subnet => subnet,
        string text => FromWords(text.Split([' ', ';']), ObjectOption),
        IDictionary table => FromWords(ToWords(table), ObjectOption),
        IEnumerable<object> words when words.All(word => word is string) => FromWords(words.Cast<string>(), ObjectOption),
        _ => throw AzclipsErrorException.InvalidInput(
            $"Invalid value '{input}' in {ObjectOption}. Expected a hashtable, a subnet object or KEY=VALUE text.")
    };

    private static IEnumerable<string> ToWords(IDictionary table)
    {
        foreach (DictionaryEntry entry in table)
        {
            string? value = entry.Value switch
            {
                string text => text,
                IEnumerable items => string.Join(",", items.Cast<object?>()),
                _ => Convert.ToString(entry.Value, CultureInfo.InvariantCulture)
            };
            yield return $"{entry.Key}={value}";
        }
    }

    private Subnet FromWords(IEnumerable<string> words, string option)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        foreach (string word in NetworkInput.Values(words) ?? [])
        {
            (string key, string value) = NetworkInput.SplitKeyValue(word, option);
            values[ToSupportedKey(key, option)] = value;
        }

        string? Text(string key)
            => values.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value) ? value : null;

        List<string>? Items(string key)
            => NetworkInput.Values(Text(key)?.Split(',', StringSplitOptions.TrimEntries));

        // Unlike the other keys, a flag without a value is an error.
        bool? Flag(string key)
        {
            if (!values.TryGetValue(key, out string? text))
            {
                return null;
            }

            return bool.TryParse(text, out bool flag)
                ? flag
                : throw AzclipsErrorException.InvalidInput(
                    $"Invalid value '{text}' for key '{key}' in {option}. Expected true or false.");
        }

        string? Id(string key, string resourceType)
            => NetworkResourceId.Resolve(Text(key), resourceType, subscriptionId, resourceGroupName);

        Subnet subnet = new()
        {
            Name = Text("name") ?? throw AzclipsErrorException.InvalidInput(
                $"A subnet in {option} has no name. Add name=SUBNET_NAME.")
        };

        SetAddressPrefixes(subnet, Text("address-prefix"), Items("address-prefixes"));

        // Only given values are assigned, because a null assignment can put an empty object in the body.
        if (Id("nsg", NetworkResourceId.NetworkSecurityGroups) is { } networkSecurityGroupId)
        {
            subnet.NetworkSecurityGroupId = networkSecurityGroupId;
        }

        if (Id("route-table", NetworkResourceId.RouteTables) is { } routeTableId)
        {
            subnet.RouteTableId = routeTableId;
        }

        if (Id("nat-gateway", NetworkResourceId.NatGateways) is { } natGatewayId)
        {
            subnet.NatGatewayId = natGatewayId;
        }

        if (Flag("default-outbound-access") is { } defaultOutboundAccess)
        {
            subnet.DefaultOutboundAccess = defaultOutboundAccess;
        }

        if (NetworkSubnetValues.ServiceEndpoints(Items("service-endpoints")) is { } serviceEndpoints)
        {
            subnet.ServiceEndpoints = serviceEndpoints;
        }

        if (NetworkSubnetValues.ServiceEndpointPolicies(
            Items("service-endpoint-policy"), subscriptionId, resourceGroupName) is { } serviceEndpointPolicies)
        {
            subnet.ServiceEndpointPolicies = serviceEndpointPolicies;
        }

        if (NetworkSubnetValues.Delegations(Items("delegations")) is { } delegations)
        {
            subnet.Delegations = delegations;
        }

        if (Items("ipam-pool-prefix-allocations") is { } allocations)
        {
            subnet.IpamPoolPrefixAllocations = allocations.Select(item => ToIpamAllocation(item, option)).ToList();
        }

        if (NetworkSubnetValues.NetworkPolicies(
            Flag("disable-private-endpoint-network-policies")) is { } privateEndpointPolicies)
        {
            subnet.PrivateEndpointNetworkPolicies = privateEndpointPolicies;
        }

        if (NetworkSubnetValues.NetworkPolicies(
            Flag("disable-private-link-service-network-policies")) is { } privateLinkServicePolicies)
        {
            subnet.PrivateLinkServiceNetworkPolicies = privateLinkServicePolicies;
        }

        return subnet;
    }

    private static List<Subnet>? FromNames(List<string> names, List<List<string>> addressPrefixes)
    {
        bool hasPrefixes = addressPrefixes.Any(prefixes => NetworkInput.Values(prefixes) is not null);
        if (NetworkInput.Values(names) is null && !hasPrefixes)
        {
            return null;
        }

        // Blank names are not removed: that would move the prefix lists to other subnets.
        if (names.Count == 0 || names.Any(string.IsNullOrWhiteSpace) || (hasPrefixes && addressPrefixes.Count > names.Count))
        {
            throw AzclipsErrorException.InvalidInput(
                "Each list of subnet address prefixes needs a subnet name, and a name cannot be empty. "
                + "Give one --subnet-names (-SubnetNames) value for each --subnet-address-prefixes (-SubnetAddressPrefixes) list.");
        }

        return names
            .Select((name, index) =>
            {
                Subnet subnet = new() { Name = name };
                SetAddressPrefixes(subnet, null, NetworkInput.Values(addressPrefixes.ElementAtOrDefault(index)));
                return subnet;
            })
            .ToList();
    }

    // A prefix list without a single prefix also sets the single prefix, as the released command does.
    private static void SetAddressPrefixes(Subnet subnet, string? addressPrefix, List<string>? addressPrefixes)
    {
        if ((addressPrefix ?? addressPrefixes?[0]) is { } singlePrefix)
        {
            subnet.AddressPrefix = singlePrefix;
        }

        if (addressPrefixes is not null)
        {
            subnet.AddressPrefixes = addressPrefixes;
        }
    }

    private static string ToSupportedKey(string key, string option)
    {
        string normalized = NetworkInput.NormalizeKey(key);
        return s_keyAliases.TryGetValue(normalized, out string? supportedKey)
            ? supportedKey
            : s_supportedKeys.FirstOrDefault(supported => NetworkInput.NormalizeKey(supported) == normalized)
                ?? throw NetworkInput.UnknownKey(key, option, s_supportedKeys);
    }

    private static IpamPoolPrefixAllocation ToIpamAllocation(string item, string option)
    {
        string[] parts = item.Split('|', StringSplitOptions.TrimEntries);
        if (parts.Length > 2 || parts.Any(string.IsNullOrEmpty))
        {
            throw AzclipsErrorException.InvalidInput(
                $"Invalid IPAM pool '{item}' in {option}. Expected POOL_ID or POOL_ID|NUMBER.");
        }

        return new IpamPoolPrefixAllocation
        {
            PoolId = NetworkResourceId.RequireId(parts[0], NetworkInput.IpamPool),
            NumberOfIpAddresses = parts.ElementAtOrDefault(1)
        };
    }
}

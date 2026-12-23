// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.Azure.Azclips.Extensions.Network.Models;

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>
/// Builds the subnet fields that have the same rule in virtual network create and subnet create.
/// The address prefix rule is not here, because the two commands have different rules.
/// Each list method returns null when no value is given.
/// </summary>
internal static class NetworkSubnetValues
{
    internal static List<ServiceEndpointPropertiesFormat>? ServiceEndpoints(IEnumerable<string>? services)
        => NetworkInput.Values(services)?
            .Select(service => new ServiceEndpointPropertiesFormat { Service = service })
            .ToList();

    internal static List<ServiceEndpointPolicy>? ServiceEndpointPolicies(
        IEnumerable<string>? namesOrIds, string subscriptionId, string resourceGroupName)
        => NetworkInput.Values(namesOrIds)?
            .Select(nameOrId => new ServiceEndpointPolicy
            {
                Id = NetworkResourceId.Resolve(
                    nameOrId, NetworkResourceId.ServiceEndpointPolicies, subscriptionId, resourceGroupName)
            })
            .ToList();

    /// <summary>Each delegation gets the given service text as its name.</summary>
    internal static List<Delegation>? Delegations(IEnumerable<string>? serviceNames)
        => NetworkInput.Values(serviceNames)?
            .Select(serviceName => new Delegation
            {
                Name = serviceName,
                ServiceName = ToServiceName(serviceName)
            })
            .ToList();

    /// <summary>
    /// Changes a <c>disable-*-network-policies</c> flag to the API value: true gives <c>Disabled</c>,
    /// false gives <c>Enabled</c>, and null (not given) gives null.
    /// </summary>
    internal static string? NetworkPolicies(bool? disable) => disable switch
    {
        true => "Disabled",
        false => "Enabled",
        null => null
    };

    // As in Azure CLI, Microsoft.Web.serverFarms becomes Microsoft.Web/serverFarms,
    // and the first part always becomes Microsoft.
    private static string ToServiceName(string serviceName)
    {
        string[] parts = serviceName.Split('.');
        return !serviceName.Contains('/') && parts.Length == 3
            ? $"Microsoft.{parts[1]}/{parts[2]}"
            : serviceName;
    }
}

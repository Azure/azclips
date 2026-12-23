// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>Changes names of Microsoft.Network resources to resource IDs. It sends no requests.</summary>
internal static class NetworkResourceId
{
    internal const string NetworkSecurityGroups = "networkSecurityGroups";
    internal const string RouteTables = "routeTables";
    internal const string NatGateways = "natGateways";
    internal const string ServiceEndpointPolicies = "serviceEndpointPolicies";
    internal const string DdosProtectionPlans = "ddosProtectionPlans";
    internal const string DdosCustomPolicies = "ddosCustomPolicies";
    internal const string PublicIPPrefixes = "publicIPPrefixes";
    internal const string PublicIPAddresses = "publicIPAddresses";

    /// <summary>The resource type for the subnets of one virtual network.</summary>
    internal static string SubnetsOf(string virtualNetworkName) => $"virtualNetworks/{virtualNetworkName}/subnets";

    /// <summary>True when the value starts with <c>/</c>. The rest of the ID is not checked.</summary>
    internal static bool IsId(string value) => value.StartsWith('/');

    /// <summary>Returns the value when it is an ID.</summary>
    /// <param name="value">The value to check.</param>
    /// <param name="resource">The resource name for the error message.</param>
    /// <exception cref="InvalidInputException">The value is not an ID.</exception>
    internal static string RequireId(string value, string resource)
        => IsId(value)
            ? value
            : throw AzclipsErrorException.InvalidInput(
                $"Invalid {resource} '{value}'. Expected a resource ID that starts with '/'.");

    /// <summary>
    /// Returns an ID unchanged, and builds the ID for a name in the given subscription and resource
    /// group. Returns null when the value is null or blank.
    /// </summary>
    internal static string? Resolve(string? nameOrId, string resourceType, string subscriptionId, string resourceGroupName)
    {
        if (string.IsNullOrWhiteSpace(nameOrId))
        {
            return null;
        }

        return IsId(nameOrId)
            ? nameOrId
            : $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.Network/{resourceType}/{nameOrId}";
    }
}

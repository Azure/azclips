// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>
/// List behind <c>az network public-ip list</c> and <c>Get-AzPublicIpAddress_List</c>. It selects the
/// resource group list or the subscription list.
/// </summary>
public class ListAllPublicIPAddressesProcessor_Orchestrator : ListAllPublicIPAddressesProcessor
{
    /// <summary>The resource group to list. When null or empty, the whole subscription is listed.</summary>
    public string? ResourceGroupName { get; set; }

    public override Task ProcessAsync()
        => RunListAsync<ListPublicIPAddressesProcessor, ListAllPublicIPAddressesProcessor>(
            ResourceGroupName,
            byGroup =>
            {
                byGroup.SubscriptionId = SubscriptionId;
                byGroup.ResourceGroupName = ResourceGroupName!;
            },
            bySubscription => bySubscription.SubscriptionId = SubscriptionId);
}

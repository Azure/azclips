// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>
/// List behind <c>az network vnet list</c> and <c>Get-AzVirtualNetwork_List</c>. It selects the
/// resource group list or the subscription list.
/// </summary>
public class ListAllVirtualNetworksProcessor_Orchestrator : ListAllVirtualNetworksProcessor
{
    /// <summary>The resource group to list. When null or empty, the whole subscription is listed.</summary>
    public string? ResourceGroupName { get; set; }

    public override Task ProcessAsync()
        => RunListAsync<ListVirtualNetworksProcessor, ListAllVirtualNetworksProcessor>(
            ResourceGroupName,
            byGroup =>
            {
                byGroup.SubscriptionId = SubscriptionId;
                byGroup.ResourceGroupName = ResourceGroupName!;
            },
            bySubscription => bySubscription.SubscriptionId = SubscriptionId);
}

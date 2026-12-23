// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>
/// List behind <c>az network nic list</c> and <c>Get-AzNetworkInterface_List</c>. It selects the
/// resource group list, or the subscription list when <c>ResourceGroupName</c> is null or empty.
/// </summary>
public class ListNetworkInterfacesProcessor_Orchestrator : ListNetworkInterfacesProcessor
{
    public override Task ProcessAsync()
        => RunListAsync<ListNetworkInterfacesProcessor, ListAllNetworkInterfacesProcessor>(
            ResourceGroupName,
            byGroup =>
            {
                byGroup.SubscriptionId = SubscriptionId;
                byGroup.ResourceGroupName = ResourceGroupName;
            },
            bySubscription => bySubscription.SubscriptionId = SubscriptionId);
}

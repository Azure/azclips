// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>
/// Create behind <c>az network nsg create</c> and <c>New-AzNetworkSecurityGroup</c>. It sends only the
/// location and the tags. A PUT without rules on an existing group removes its custom rules.
/// </summary>
public class CreateOrUpdateNetworkSecurityGroupsProcessor_Customization : CreateOrUpdateNetworkSecurityGroupsProcessor
{
    /// <summary>Tags as <c>KEY[=VALUE]</c> texts.</summary>
    public List<string>? TagSpecs { get; set; }

    internal override async Task<HttpResponseMessage> SendAsync()
    {
        // Tags come first: a bad tag must also prevent the resource group read.
        Tags = NetworkInput.ParseTags(TagSpecs);
        Location = await ResolveLocationAsync(Location, SubscriptionId, ResourceGroupName);
        return await base.SendAsync();
    }
}

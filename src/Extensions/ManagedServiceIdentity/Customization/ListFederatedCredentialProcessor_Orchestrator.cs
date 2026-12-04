// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.ManagedServiceIdentity.Processors;

namespace Microsoft.Azure.Azclips.Extensions.ManagedServiceIdentity.Customization;

public class ListFederatedCredentialProcessor_Orchestrator : ListFederatedCredentialProcessor
{
    protected override Task BeforeProcessAsync()
    {
        if (string.IsNullOrWhiteSpace(ResourceGroup))
        {
            throw AzclipsErrorException.InvalidInput("Resource group is required.");
        }

        if (string.IsNullOrWhiteSpace(IdentityName))
        {
            throw AzclipsErrorException.InvalidInput("Identity name is required.");
        }

        return base.BeforeProcessAsync();
    }
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;

namespace Microsoft.Azure.Azclips.Extensions.Resources.Processors
{
    public class NewResourceGroupProcessor_Orchestrator : NewResourceGroupProcessor
    {
        protected override Task BeforeProcessAsync()
        {
            if (string.IsNullOrWhiteSpace(Name))
            {
                throw AzclipsErrorException.InvalidInput("Resource group name is required.");
            }

            if (string.IsNullOrWhiteSpace(Location))
            {
                throw AzclipsErrorException.InvalidInput("Location is required.");
            }

            return base.BeforeProcessAsync();
        }
    }
}

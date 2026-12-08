// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;

namespace Microsoft.Azure.Azclips.Extensions.MsGraph.Processors
{
    public class GetApplicationProcessor_Orchestrator : GetApplicationProcessor
    {
        protected override Task BeforeProcessAsync()
        {
            if (string.IsNullOrWhiteSpace(Id))
            {
                throw AzclipsErrorException.InvalidInput("Application id is required.");
            }

            return base.BeforeProcessAsync();
        }
    }
}

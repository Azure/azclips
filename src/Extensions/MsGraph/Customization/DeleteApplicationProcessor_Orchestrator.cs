// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;

namespace Microsoft.Azure.Azclips.Extensions.MsGraph.Processors
{
    public class DeleteApplicationProcessor_Orchestrator : DeleteApplicationProcessor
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

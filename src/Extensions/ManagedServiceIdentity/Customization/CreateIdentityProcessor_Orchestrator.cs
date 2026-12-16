// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.ManagedServiceIdentity.Models;
using Microsoft.Azure.Azclips.Extensions.ManagedServiceIdentity.Processors;

namespace Microsoft.Azure.Azclips.Extensions.ManagedServiceIdentity.Customization;

public class CreateIdentityProcessor_Orchestrator : CreateIdentityProcessor
{
    [ArgumentInfo(
    Required = false,
    Description = @"Resource tags.",
    SerializedName = @"TagsInput")]
    public string[]? TagsInput { get; set; }

    [ArgumentInfo(
    Required = false,
    Description = @"Restrictions on which resource providers this identity can be assigned to.",
    SerializedName = @"ResourceRestriction")]
    public string[]? ResourceRestriction { get; set; }

    protected override Task BeforeProcessAsync()
    {
        if (string.IsNullOrWhiteSpace(ResourceGroup))
        {
            throw AzclipsErrorException.InvalidInput("Resource group is required.");
        }

        if (string.IsNullOrWhiteSpace(ResourceName))
        {
            throw AzclipsErrorException.InvalidInput("Identity name is required.");
        }

        return base.BeforeProcessAsync();
    }

    protected override UserAssignedIdentity CreateRequestBody()
    {
        if (TagsInput is not null)
        {
            Tags = IdentityCliArgumentParser.ParseTags(TagsInput);
        }

        if (ResourceRestriction is not null)
        {
            ResourceRestrictionProviders = IdentityCliArgumentParser.ParseResourceRestrictionProviders(ResourceRestriction);
        }

        return base.CreateRequestBody();
    }
}

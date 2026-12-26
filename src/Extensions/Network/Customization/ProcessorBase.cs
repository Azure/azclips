// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net.Http.Json;
using System.Text.Json;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Microsoft.Azure.Azclips.Extensions.Network.Models;

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>
/// Helpers that need the processor's own services, such as <c>CreateExtendedProcessor</c>.
/// Helpers that only change values are in the static <c>Network...</c> classes.
/// </summary>
public abstract partial class ProcessorBase
{
    /// <summary>
    /// Returns <paramref name="location"/> unchanged when it has a value. Otherwise reads the resource
    /// group and returns its location. Call it after all input checks, just before the PUT.
    /// </summary>
    /// <exception cref="InvalidInputException">The resource group has no location.</exception>
    /// <exception cref="HttpRequestException">Azure rejects the resource group read. The error stays as it is.</exception>
    private protected async Task<string> ResolveLocationAsync(string? location, string subscriptionId, string resourceGroupName)
    {
        if (!string.IsNullOrWhiteSpace(location))
        {
            return location;
        }

        ResourceGroup? resourceGroup;
        try
        {
            using HttpResponseMessage response = await CreateExtendedProcessor<GetResourceGroupsProcessor>(p =>
            {
                p.SubscriptionId = subscriptionId;
                p.ResourceGroupName = resourceGroupName;
            }).SendAsync();
            resourceGroup = await response.Content.ReadFromJsonAsync<ResourceGroup>(JsonOptions);
        }
        catch (JsonException exception)
        {
            throw NoLocation(resourceGroupName, exception);
        }

        return string.IsNullOrWhiteSpace(resourceGroup?.Location)
            ? throw NoLocation(resourceGroupName)
            : resourceGroup.Location;
    }

    /// <summary>
    /// Runs the subscription list when the group is null or empty, and the resource group list otherwise.
    /// A group of only spaces is sent, so Azure rejects it and the command does not list too much.
    /// The selected processor does its full run: it reads all pages and writes one list.
    /// </summary>
    private protected Task RunListAsync<TByGroup, TBySubscription>(
        string? resourceGroupName,
        Action<TByGroup> configureByGroup,
        Action<TBySubscription> configureBySubscription)
        where TByGroup : ProcessorBase, new()
        where TBySubscription : ProcessorBase, new()
        => string.IsNullOrEmpty(resourceGroupName)
            ? CreateExtendedProcessor(configureBySubscription).ProcessAsync()
            : CreateExtendedProcessor(configureByGroup).ProcessAsync();

    /// <summary>Shows a warning. The command continues.</summary>
    private protected Task WarnAsync(string message)
        => Publisher.Publish(Events.Warning, new EventData { Message = message });

    private static InvalidInputException NoLocation(string resourceGroupName, Exception? innerException = null)
        => AzclipsErrorException.InvalidInput(
            $"Azure returned no location for resource group '{resourceGroupName}'. Specify --location.",
            innerException: innerException);
}

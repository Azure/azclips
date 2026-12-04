// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.RegularExpressions;
using Core.Abstractions;

namespace Microsoft.Azure.Azclips.Extensions.ManagedServiceIdentity.Customization;

internal static partial class ResourceRestrictionValidator
{
    internal const string ExpectedFormat =
        "Expected a resource provider namespace, such as 'Microsoft.Compute', or a resource type, such as 'Microsoft.Storage/storageAccounts'.";

    // A provider namespace is two or more dot-separated segments (Microsoft.Compute).
    // A resource type adds one or more '/'-separated type segments (Microsoft.Storage/storageAccounts).
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]*(\.[A-Za-z][A-Za-z0-9]*)+(/[A-Za-z][A-Za-z0-9]*)*$")]
    private static partial Regex ProviderOrResourceTypePattern();

    /// <summary>
    /// Checks the format of each resource restriction value before it is sent to Azure.
    /// This doesn't check that the provider is registered or exists.
    /// </summary>
    internal static void Validate(IEnumerable<string>? providers)
    {
        if (providers is null)
            return;

        foreach (string provider in providers)
        {
            if (provider.EndsWith("/*", StringComparison.Ordinal))
            {
                throw AzclipsErrorException.InvalidInput(
                    $"Invalid resource restriction '{provider}'. Use '{provider[..^2]}' without '/*' to restrict to the whole provider.");
            }

            if (!ProviderOrResourceTypePattern().IsMatch(provider))
            {
                throw AzclipsErrorException.InvalidInput($"Invalid resource restriction '{provider}'. {ExpectedFormat}");
            }
        }
    }
}

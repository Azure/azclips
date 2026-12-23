// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;

namespace Core.Telemetry.Routing;

/// <summary>
/// The key a data boundary is cached under, and the tenant the access token must belong to.
/// </summary>
/// <remarks>
/// Managed identity profiles store no tenant, so their boundary is cached under the managed identity
/// instead. Their token comes from that same identity, so there is no tenant for it to match.
/// </remarks>
/// <param name="CacheKey">The boundary cache key: the tenant ID, or the managed identity.</param>
/// <param name="TenantId">The tenant the token must match, or null for a managed identity.</param>
internal readonly record struct DataBoundaryKey(string CacheKey, string? TenantId)
{
    /// <summary>Prefix that keeps managed identity keys apart from tenant IDs in the shared cache file.</summary>
    internal const string ManagedIdentityPrefix = "managed-identity:";

    /// <summary>Returns the key for a tenant, or null when there is no tenant.</summary>
    internal static DataBoundaryKey? ForTenant(string? tenantId) =>
        string.IsNullOrWhiteSpace(tenantId) ? null : new DataBoundaryKey(tenantId, tenantId);

    /// <summary>
    /// Returns the profile's tenant key, or for a managed identity profile without a tenant, its identity key.
    /// Returns null when the profile has neither.
    /// </summary>
    internal static DataBoundaryKey? ForProfile(Profile? profile)
    {
        if (profile is null)
            return null;

        if (ForTenant(profile.TenantId) is { } tenantKey)
            return tenantKey;

        if (profile.AuthMethod != AuthMethod.ManagedIdentity)
            return null;

        try
        {
            // Parse then Format so a missing ID and "MSI@" both mean the system-assigned identity.
            var (idType, idValue) = ManagedIdentityIdCodec.Parse(profile.ManagedIdentityId);
            var identity = ManagedIdentityIdCodec.Format(idType, idValue).ToLowerInvariant();
            return new DataBoundaryKey(ManagedIdentityPrefix + identity, null);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

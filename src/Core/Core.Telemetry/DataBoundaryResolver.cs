// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Text.Json;
using Core.Abstractions;

namespace Core.Telemetry;

/// <summary>
/// Resolves confirmed tenant boundaries or unavailable lookup outcomes, using the cache first.
/// </summary>
public sealed class DataBoundaryResolver(
    IPersistenceStore persistence,
    IProfileService profileService,
    ILoggingService? loggingService = null,
    TimeProvider? timeProvider = null)
{
    private readonly DataBoundaryCache _cache = new(persistence, timeProvider);

    // Keys whose boundary this process confirmed with ARM; they cannot have come from a copied cache.
    private readonly ConcurrentDictionary<string, byte> _confirmedByThisProcess = new();

    /// <summary>
    /// Drops the cached system-assigned identity boundary before a login, unless this process confirmed it.
    /// </summary>
    /// <remarks>
    /// The system-assigned key names no machine, so a cache copied into a VM image would hand the original
    /// tenant's boundary to a VM whose identity may sit in another tenant. Every login, including
    /// <c>login --identity</c> and <c>login --profile</c>, therefore makes the next lookup ask ARM again.
    /// An entry this process confirmed is kept, so the CLI's startup lookup and the command's own lookup
    /// for the same login share one ARM call.
    /// </remarks>
    public async Task ForgetSystemAssignedIdentityAsync(CancellationToken cancellationToken = default)
    {
        if (_confirmedByThisProcess.ContainsKey(DataBoundaryKey.SystemAssignedCacheKey))
            return;

        // Best effort like the rest of routing: a cache problem must never fail the login itself.
        try
        {
            await _cache.RemoveAsync(DataBoundaryKey.SystemAssignedCacheKey, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            loggingService?.Verbose($"[{nameof(DataBoundaryResolver)}] Could not clear the system-assigned boundary: {ex.GetType().Name}.");
        }
    }

    /// <summary>
    /// Boundary-only compatibility API for callers such as Agent model routing.
    /// Returns null for unavailable outcomes; telemetry callers use <see cref="ResolveUploadRegionAsync"/>.
    /// </summary>
    public async Task<string?> ResolveAndCacheAsync(
        string? tenantId,
        Func<CancellationToken, Task<string?>> accessTokenProvider,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var resolution = await ResolveAsync(
            tenantId, accessTokenProvider, timeout, cancellationToken).ConfigureAwait(false);
        return resolution.Boundary;
    }

    public Task<UploadRegion> ResolveUploadRegionAsync(
        string? tenantId,
        Func<CancellationToken, Task<string?>> accessTokenProvider,
        TimeSpan timeout,
        CancellationToken cancellationToken = default) =>
        ResolveUploadRegionAsync(tenantId, accessTokenProvider, DataBoundaryService.GetDataBoundaryAsync,
            timeout, cancellationToken);

    internal async Task<UploadRegion> ResolveUploadRegionAsync(
        string? tenantId,
        Func<CancellationToken, Task<string?>> accessTokenProvider,
        Func<string, CancellationToken, Task<string?>> dataBoundaryProvider,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var result = await ResolveAsync(tenantId, accessTokenProvider, dataBoundaryProvider,
            timeout, cancellationToken).ConfigureAwait(false);
        return DataBoundaryRoutingPolicy.Default.Resolve(result.Boundary, result.Outcome);
    }

    /// <summary>
    /// Selects the upload region for a profile. Unlike the tenant overload, this also resolves managed
    /// identity profiles, which store no tenant, by caching their boundary under the managed identity.
    /// </summary>
    public Task<UploadRegion> ResolveUploadRegionAsync(
        Profile? profile,
        Func<CancellationToken, Task<string?>> accessTokenProvider,
        TimeSpan timeout,
        CancellationToken cancellationToken = default) =>
        ResolveUploadRegionAsync(profile, accessTokenProvider, DataBoundaryService.GetDataBoundaryAsync,
            timeout, cancellationToken);

    internal async Task<UploadRegion> ResolveUploadRegionAsync(
        Profile? profile,
        Func<CancellationToken, Task<string?>> accessTokenProvider,
        Func<string, CancellationToken, Task<string?>> dataBoundaryProvider,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var result = await ResolveAsync(DataBoundaryKey.ForProfile(profile), accessTokenProvider,
            dataBoundaryProvider, timeout, cancellationToken).ConfigureAwait(false);
        return DataBoundaryRoutingPolicy.Default.Resolve(result.Boundary, result.Outcome);
    }

    internal Task<DataBoundaryResolution> ResolveAsync(
        string? tenantId,
        Func<CancellationToken, Task<string?>> accessTokenProvider,
        TimeSpan timeout,
        CancellationToken cancellationToken = default) =>
        ResolveAsync(tenantId, accessTokenProvider, DataBoundaryService.GetDataBoundaryAsync, timeout, cancellationToken);

    internal Task<DataBoundaryResolution> ResolveAsync(
        string? tenantId,
        Func<CancellationToken, Task<string?>> accessTokenProvider,
        Func<string, CancellationToken, Task<string?>> dataBoundaryProvider,
        TimeSpan timeout,
        CancellationToken cancellationToken = default) =>
        ResolveAsync(DataBoundaryKey.ForTenant(tenantId), accessTokenProvider, dataBoundaryProvider,
            timeout, cancellationToken);

    internal Task<DataBoundaryResolution> ResolveAsync(
        Profile? profile,
        Func<CancellationToken, Task<string?>> accessTokenProvider,
        TimeSpan timeout,
        CancellationToken cancellationToken = default) =>
        ResolveAsync(profile, accessTokenProvider, DataBoundaryService.GetDataBoundaryAsync, timeout, cancellationToken);

    internal Task<DataBoundaryResolution> ResolveAsync(
        Profile? profile,
        Func<CancellationToken, Task<string?>> accessTokenProvider,
        Func<string, CancellationToken, Task<string?>> dataBoundaryProvider,
        TimeSpan timeout,
        CancellationToken cancellationToken = default) =>
        ResolveAsync(DataBoundaryKey.ForProfile(profile), accessTokenProvider, dataBoundaryProvider,
            timeout, cancellationToken);

    private async Task<DataBoundaryResolution> ResolveAsync(
        DataBoundaryKey? key,
        Func<CancellationToken, Task<string?>> accessTokenProvider,
        Func<string, CancellationToken, Task<string?>> dataBoundaryProvider,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (key is not { } boundaryKey)
            return new(null, DataBoundaryOutcome.TenantUnavailable);

        var cacheKey = boundaryKey.CacheKey;
        var cached = await _cache.GetAsync(cacheKey, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (DataBoundaryRouting.IsConfirmed(cached))
            return new(DataBoundaryRouting.Normalize(cached), DataBoundaryOutcome.Confirmed);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        string? token;
        try
        {
            token = await accessTokenProvider(timeoutCts.Token).ConfigureAwait(false);
            timeoutCts.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            ReportFailure(DataBoundaryOutcome.AuthenticationUnavailable, ex.GetType().Name);
            return new(null, DataBoundaryOutcome.AuthenticationUnavailable);
        }

        // A managed identity token comes from the identity the key names, so it has no tenant to match.
        if (string.IsNullOrEmpty(token) ||
            (boundaryKey.TenantId is { } tenantId && !TokenMatchesTenant(token, tenantId)))
        {
            ReportFailure(DataBoundaryOutcome.AuthenticationUnavailable, "Missing or non-matching token");
            return new(null, DataBoundaryOutcome.AuthenticationUnavailable);
        }

        try
        {
            var boundary = await dataBoundaryProvider(token, timeoutCts.Token).ConfigureAwait(false);
            timeoutCts.Token.ThrowIfCancellationRequested();
            if (!DataBoundaryRouting.IsConfirmed(boundary))
            {
                ReportFailure(DataBoundaryOutcome.BoundaryUnavailable, "No confirmed boundary");
                return new(null, DataBoundaryOutcome.BoundaryUnavailable);
            }

            var normalized = DataBoundaryRouting.Normalize(boundary);
            await _cache.SetAsync(cacheKey, normalized, boundaryKey.Lifetime, cancellationToken).ConfigureAwait(false);
            _confirmedByThisProcess[cacheKey] = 0;
            return new(normalized, DataBoundaryOutcome.Confirmed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            ReportFailure(DataBoundaryOutcome.BoundaryUnavailable, ex.GetType().Name);
            return new(null, DataBoundaryOutcome.BoundaryUnavailable);
        }
    }

    private void ReportFailure(DataBoundaryOutcome outcome, string reason) =>
        loggingService?.Verbose($"[{nameof(DataBoundaryResolver)}] {outcome}: {reason}.");

    internal async Task<(string? TenantId, UploadRegion UploadRegion)> ResolveCachedUploadRegionAsync()
    {
        Profile? profile;
        try
        {
            profile = await profileService.GetActiveProfileAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            loggingService?.Verbose($"[{nameof(DataBoundaryResolver)}] Profile read failed: {ex.GetType().Name}.");
            profile = null;
        }
        var key = DataBoundaryKey.ForProfile(profile);
        var boundary = key is { } boundaryKey ? await _cache.GetAsync(boundaryKey.CacheKey).ConfigureAwait(false) : null;
        var confirmed = DataBoundaryRouting.IsConfirmed(boundary);
        var outcome = confirmed ? DataBoundaryOutcome.Confirmed :
            key is null ? DataBoundaryOutcome.TenantUnavailable :
            DataBoundaryOutcome.BoundaryUnavailable;
        return (profile?.TenantId, DataBoundaryRoutingPolicy.Default.Resolve(confirmed ? boundary : null, outcome));
    }

    private static bool TokenMatchesTenant(string token, string tenantId)
    {
        try
        {
            var parts = token.Split('.');
            if (parts.Length < 2)
                return false;

            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            switch (payload.Length % 4)
            {
                case 2: payload += "=="; break;
                case 3: payload += "="; break;
            }

            var json = Convert.FromBase64String(payload);
            using var doc = JsonDocument.Parse(json);

            return doc.RootElement.TryGetProperty("tid", out var tidElement) &&
                   string.Equals(tidElement.GetString(), tenantId, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

}

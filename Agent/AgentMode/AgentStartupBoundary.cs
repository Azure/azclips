using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Core.Abstractions;
using Core.Agent.Providers;
using Core.Telemetry.Routing;

namespace Core.Agent.AgentMode;

/// <summary>What recovery startup learned before the agent was created.</summary>
/// <param name="DataBoundary">The tenant's ARM data boundary, or null when it is not known.</param>
/// <param name="Auth">
/// The Azure token the builtin provider authenticates with, or null when none was acquired —
/// either because the provider needs none or because acquiring it failed.
/// </param>
/// <param name="Failure">
/// The exception the caller must re-raise once it has recorded the outcome, captured with its
/// original stack, or null when startup succeeded.
/// </param>
internal readonly record struct StartupBoundary(
    string? DataBoundary,
    AuthResult? Auth,
    ExceptionDispatchInfo? Failure);

/// <summary>Resolves the boundary lookup.</summary>
/// <param name="tenantId">The tenant to look up.</param>
/// <param name="accessToken">The token already acquired for the builtin provider.</param>
internal delegate Task<string?> DataBoundaryLookup(string tenantId, string accessToken, CancellationToken ct);

/// <summary>Coordinates token acquisition and the data boundary lookup before Agent creation.</summary>
internal static class AgentStartupBoundary
{
    /// <summary>Ceiling for the boundary lookup on the recovery startup path.</summary>
    internal static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Acquires a builtin token and resolves the same profile's tenant boundary.</summary>
    /// <remarks>
    /// Uses a model boundary already resolved by the host when present. Otherwise asks Core, which reads
    /// its cache and calls ARM only on a miss. Non-builtin providers skip both.
    /// </remarks>
    internal static async Task<StartupBoundary> ResolveAsync(
        AgentOptions options,
        IAuthService authService,
        IProfileService profileService,
        string? handedOverBoundary,
        DataBoundaryLookup lookup,
        Activity? session,
        CancellationToken ct,
        string? modelProfileName = null)
    {
        // GitHub uses Copilot credentials; do not require Azure login or call ARM here.
        if (!options.IsBuiltinProvider)
        {
            return new StartupBoundary(Known(handedOverBoundary), null, null);
        }

        var tokenWatch = Stopwatch.StartNew();
        AuthResult auth;
        Profile? profile;
        try
        {
            ct.ThrowIfCancellationRequested();
            profile = string.IsNullOrWhiteSpace(modelProfileName)
                ? await profileService.GetActiveProfileAsync(ct).ConfigureAwait(false)
                : await profileService.GetProfileAsync(modelProfileName, ct).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"Recovery profile '{modelProfileName}' was not found.");
            auth = await BuiltinProviderConfig.AcquireAsync(options.Builtin, authService, ct, profile).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new StartupBoundary(Known(handedOverBoundary), null, ExceptionDispatchInfo.Capture(ex));
        }
        finally
        {
            // Includes selecting the profile used for acquisition.
            tokenWatch.Stop();
            session?.SetTag(TelemetryTags.AgentTokenElapsedMs, tokenWatch.ElapsedMilliseconds);
        }

        if (Known(handedOverBoundary) is { } known)
        {
            return new StartupBoundary(known, auth, null);
        }

        // Preserve the acquired token even if the lookup fails.
        try
        {
            if (string.IsNullOrWhiteSpace(profile?.TenantId))
            {
                return new StartupBoundary(null, auth, null);
            }

            var boundary = await lookup(profile.TenantId, auth.AccessToken, ct).ConfigureAwait(false);
            // Also honor cancellation when an injected lookup returns normally.
            ct.ThrowIfCancellationRequested();
            return new StartupBoundary(Known(boundary), auth, null);
        }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested)
        {
            return new StartupBoundary(null, auth, ExceptionDispatchInfo.Capture(ex));
        }
        catch (Exception)
        {
            // A failed lookup must not block recovery or discard the token.
            return new StartupBoundary(null, auth, null);
        }
    }

    /// <summary>Default lookup: Core reads its per-tenant cache first and calls ARM only on a miss.</summary>
    internal static Task<string?> LookupDataBoundary(
        DataBoundaryResolver resolver, string tenantId, string accessToken, CancellationToken ct) =>
        resolver.ResolveAndCacheAsync(
            tenantId, _ => Task.FromResult<string?>(accessToken), LookupTimeout, ct);

    /// <summary>Chooses the builtin endpoint, acquiring the Azure token at most once.</summary>
    /// <remarks>
    /// A host token skips the lookup. Otherwise one token serves both the
    /// boundary lookup and the provider; the returned token must be reused for the provider.
    /// </remarks>
    internal static async Task<(BuiltinEndpoint Endpoint, AuthResult? Auth)> ResolveBuiltinEndpointAsync(
        AgentOptions options,
        IAuthService authService,
        IProfileService profileService,
        AuthResult? preAcquiredAuth,
        string? dataBoundary,
        DataBoundaryLookup lookup,
        CancellationToken ct,
        Action<string>? reportWarning = null)
    {
        if (preAcquiredAuth is not null)
        {
            return (BuiltinEndpointResolver.Choose(dataBoundary, options.Builtin, reportWarning), preAcquiredAuth);
        }

        var startup = await ResolveAsync(
            options, authService, profileService, dataBoundary, lookup, session: null, ct).ConfigureAwait(false);
        startup.Failure?.Throw();
        return (BuiltinEndpointResolver.Choose(startup.DataBoundary, options.Builtin, reportWarning), startup.Auth);
    }

    /// <summary>Returns the value, or null when it carries no answer.</summary>
    private static string? Known(string? boundary) =>
        string.IsNullOrWhiteSpace(boundary) ||
        string.Equals(boundary, "Unknown", StringComparison.OrdinalIgnoreCase)
            ? null
            : boundary;
}

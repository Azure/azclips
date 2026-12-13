// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Diagnostics;
using Core.Abstractions;
using Core.DependencyInjection;
using Core.Telemetry;

namespace Microsoft.Azure.Azclips.Cmdlets.Accounts.Telemetry;

/// <summary>
/// Emits the module import trace.
///
/// Import cannot be instrumented directly: emitting a span requires ITelemetryService,
/// whose construction costs more than twice the import it would be measuring, so doing
/// it inline would roughly quadruple import time and report a figure inflated by its own
/// instrumentation. Instead OnImport records timestamps — effectively free — and hands
/// the emit to a background thread, which also pre-warms the telemetry stack so the
/// first cmdlet no longer pays for it.
/// </summary>
internal static class ImportTelemetry
{
    internal const string PerformanceSpanName = "PowerShell.Startup";
    internal const string ContainerSpanName = "PowerShell.Startup.Container";

    internal const string Cold = "cold";
    internal const string Warm = "warm";

    // Bounds how long exit or module removal waits for the background emit.
    internal static readonly TimeSpan PendingEmitTimeout = TimeSpan.FromSeconds(2);

    private static int _importCount;
    private static Task _pendingEmit = Task.CompletedTask;
    private static int _exitHookRegistered;

    /// <summary>
    /// Maps a one-based import count to its kind. Separated from <see cref="NextImportKind"/>
    /// so the mapping can be asserted directly: the counter behind it is process-wide and
    /// cannot be reset, which would otherwise make any test of it order-dependent.
    /// </summary>
    internal static string ImportKindFor(int importCount) => importCount == 1 ? Cold : Warm;

    /// <summary>
    /// Returns <see cref="Cold"/> for the first import in this process and
    /// <see cref="Warm"/> thereafter. PowerShell does not unload the module assembly on
    /// Remove-Module, so this static survives a remove/re-import cycle — which is exactly
    /// what makes the distinction meaningful.
    /// </summary>
    internal static string NextImportKind() => ImportKindFor(Interlocked.Increment(ref _importCount));

    /// <summary>
    /// Materialises the recorded timeline as its own trace. Synchronous and free of
    /// ambient state so it can be tested directly.
    /// </summary>
    /// <param name="importEnd">
    /// When import actually finished. Required because this runs after the fact: letting
    /// the root close on dispose would stretch its duration to emit time.
    /// </param>
    /// <param name="tagRoot">
    /// Applies identity and routing tags before replayed phase spans export on disposal.
    /// </param>
    internal static void Emit(
        ITelemetryService telemetry,
        PerformanceTimeline timeline,
        string importKind,
        DateTime importEnd,
        Action<Activity?>? tagRoot = null)
    {
        // Its own trace, not a child of any cmdlet: import precedes every cmdlet, so
        // attaching backdated phases to a cmdlet root would put a child before its parent.
        using var root = telemetry.StartRootActivity(timeline.StartedAt);
        root?.SetTag(TelemetryTags.ImportKind, importKind);
        tagRoot?.Invoke(root);
        timeline.Replay(telemetry);
        root?.SetEndTime(importEnd);
    }

    /// <summary>
    /// Runs <see cref="Emit"/> off the import path. Best effort: nothing is emitted if the
    /// process exits before the thread is scheduled, which is accepted because such a
    /// session runs no cmdlets and so produces no telemetry either way.
    /// </summary>
    internal static void EmitInBackground(PerformanceTimeline timeline, string importKind, DateTime importEnd)
    {
        TrackPending(Task.Run(async () =>
        {
            try
            {
                // Check the opt-out before resolving ITelemetryService: resolving it builds
                // the exporter, which a user who disabled telemetry should never get.
                var configuration = AzclipsServiceProvider.GetRequiredService<IConfigurationService>();
                if (!configuration.GetConfiguration<TelemetryOptions>().Enabled)
                {
                    return;
                }

                // Best-effort: resolves the CURRENTLY ACTIVE profile (module import precedes
                // any command, so there is no --profile override to bind against yet). Runs
                // BEFORE Emit so the tag is on the root before Replay creates the phase spans.
                var (tenantId, uploadRegion, subscriptionId, authType) = await TelemetryRoutingResolver.ResolveRoutingAsync(
                    AzclipsServiceProvider.GetRequiredService<DataBoundaryResolver>(),
                    AzclipsServiceProvider.GetRequiredService<IProfileService>(),
                    AzclipsServiceProvider.GetRequiredService<IAuthService>(),
                    profileNameOverride: null,
                    CancellationToken.None);

                Emit(
                    AzclipsServiceProvider.GetRequiredService<ITelemetryService>(),
                    timeline,
                    importKind,
                    importEnd,
                    root =>
                    {
                        if (tenantId is not null) root?.SetTag(TelemetryTags.TenantId, tenantId);
                        root?.SetTag(TelemetryTags.DataBoundary, uploadRegion.ToDataBoundary());
                        if (subscriptionId is not null) root?.SetTag(TelemetryTags.SubscriptionId, subscriptionId);
                        if (authType is not null) root?.SetTag(TelemetryTags.AuthType, authType);
                    });
            }
            catch
            {
                // Best effort. Telemetry must never break module import.
            }
        }));
    }

    /// <summary>
    /// Records the in-flight emit and makes sure process exit waits for it. Emit builds the
    /// exporter and TLS stack; letting the process tear down while that native initialisation
    /// is still running aborts the process on musl (Alpine) with a bogus missing-libssl error.
    /// </summary>
    internal static void TrackPending(Task emit)
    {
        var previous = Volatile.Read(ref _pendingEmit);
        // Imports can overlap (Remove-Module then Import-Module), so wait on all of them.
        Volatile.Write(ref _pendingEmit, previous.IsCompleted ? emit : Task.WhenAll(previous, emit));

        if (Interlocked.Exchange(ref _exitHookRegistered, 1) == 0)
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => WaitForPendingEmit(PendingEmitTimeout);
        }
    }

    /// <summary>
    /// Waits up to <paramref name="timeout"/> for the background emit. Returns false if it was
    /// still running, in which case that import's trace is dropped.
    /// </summary>
    internal static bool WaitForPendingEmit(TimeSpan timeout)
    {
        try
        {
            return Volatile.Read(ref _pendingEmit).Wait(timeout);
        }
        catch
        {
            return true; // A faulted emit has already finished; telemetry is best effort.
        }
    }
}

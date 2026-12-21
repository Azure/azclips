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

    private static int _importCount;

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
    /// Resolves routing and replays the import trace off the import path, as best-effort telemetry.
    /// </summary>
    internal static void EmitInBackground(
        PendingEmits pendingEmits, PerformanceTimeline timeline, string importKind, DateTime importEnd)
    {
        pendingEmits.Schedule<(string? TenantId, UploadRegion UploadRegion, string? SubscriptionId, string? AuthType)?>(
            async cancellationToken =>
            {
                // Check the opt-out before resolving ITelemetryService: resolving it builds
                // the exporter, which a user who disabled telemetry should never get.
                var configuration = AzclipsServiceProvider.GetRequiredService<IConfigurationService>();
                if (!configuration.GetConfiguration<TelemetryOptions>().Enabled)
                {
                    return null;
                }

                // Import precedes commands, so use the active profile and resolve routing before
                // Replay creates and exports the phase spans.
                return await TelemetryRoutingResolver.ResolveRoutingAsync(
                    AzclipsServiceProvider.GetRequiredService<DataBoundaryResolver>(),
                    AzclipsServiceProvider.GetRequiredService<IProfileService>(),
                    AzclipsServiceProvider.GetRequiredService<IAuthService>(),
                    profileNameOverride: null,
                    cancellationToken).ConfigureAwait(false);
            },
            routing =>
            {
                if (routing is not { } route)
                {
                    return;
                }

                Emit(
                    AzclipsServiceProvider.GetRequiredService<ITelemetryService>(),
                    timeline,
                    importKind,
                    importEnd,
                    root =>
                    {
                        if (route.TenantId is not null) root?.SetTag(TelemetryTags.TenantId, route.TenantId);
                        root?.SetTag(TelemetryTags.DataBoundary, route.UploadRegion.ToDataBoundary());
                        if (route.SubscriptionId is not null) root?.SetTag(TelemetryTags.SubscriptionId, route.SubscriptionId);
                        if (route.AuthType is not null) root?.SetTag(TelemetryTags.AuthType, route.AuthType);
                    });
            });
    }

    internal sealed class PendingEmits
    {
        private readonly object _gate = new();
        private readonly CancellationTokenSource _abandon = new();
        private Task _pending = Task.CompletedTask;
        private bool _closed;

        internal void Schedule<T>(Func<CancellationToken, Task<T>> prepare, Action<T> emit)
        {
            lock (_gate)
            {
                if (_closed)
                {
                    return;
                }

                var cancellationToken = _abandon.Token;
                var work = Task.Run(async () =>
                {
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var prepared = await prepare(cancellationToken).ConfigureAwait(false);
                        // A routing operation that ignores cancellation must not start an export
                        // after the grace period. Work already admitted here is drained below.
                        cancellationToken.ThrowIfCancellationRequested();
                        emit(prepared);
                    }
                    catch
                    {
                        // Telemetry is best effort and must not break module import or teardown.
                    }
                });
                _pending = _pending.IsCompleted ? work : Task.WhenAll(_pending, work);
            }
        }

        internal void Drain(TimeSpan gracePeriod)
        {
            Task pending;
            lock (_gate)
            {
                if (_closed)
                {
                    return;
                }

                _closed = true;
                pending = _pending;
            }

            try
            {
                if (!pending.Wait(gracePeriod))
                {
                    // Cancel routing, but never detach a worker using the provider. In particular,
                    // tearing down during native TLS initialization can abort the process on musl.
                    Task.WhenAll(pending, _abandon.CancelAsync()).GetAwaiter().GetResult();
                }
            }
            catch
            {
                // Cancellation callbacks can fault; WhenAll still drains the workers.
            }
            finally
            {
                _abandon.Dispose();
            }
        }
    }
}

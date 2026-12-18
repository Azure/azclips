// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Diagnostics;
using Core.Abstractions;
using Core.Telemetry;
using Microsoft.Azure.Azclips.Cmdlets.Accounts.Telemetry;
using Microsoft.Extensions.Time.Testing;

namespace Cmdlets.Accounts.Tests;

/// <summary>
/// ImportTelemetry turns timestamps recorded during module import into a trace, once the
/// telemetry stack exists. These tests pin the two things that make the number
/// trustworthy: the import is labelled cold or warm correctly, and the root span reports
/// the recorded import window rather than the moment it happened to be emitted.
/// </summary>
public class ImportTelemetryTests
{
    [Fact]
    public async Task Drain_TracksAllConcurrentlyScheduledEmits()
    {
        var pending = new ImportTelemetry.PendingEmits();
        var timeout = TimeSpan.FromSeconds(10);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var emitted = 0;
        const int importCount = 16;
        var allStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;

        await Task.WhenAll(Enumerable.Range(0, importCount).Select(_ => Task.Run(() =>
            pending.Schedule(_ =>
            {
                if (Interlocked.Increment(ref started) == importCount)
                {
                    allStarted.SetResult();
                }

                return release.Task.WaitAsync(timeout);
            }, _ => Interlocked.Increment(ref emitted))))).WaitAsync(timeout);
        await allStarted.Task.WaitAsync(timeout);

        var drain = Task.Run(() =>
        {
            pending.Drain(timeout);
            return Volatile.Read(ref emitted);
        });
        release.SetResult(0);

        Assert.Equal(importCount, await drain.WaitAsync(timeout));
    }

    [Fact]
    public async Task Drain_CancelsRoutingAndWaitsForAnExportAlreadyInProgress()
    {
        var pending = new ImportTelemetry.PendingEmits();
        var timeout = TimeSpan.FromSeconds(10);
        var routingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var routingCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRouting = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var exportStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseExport = new ManualResetEventSlim();
        var staleExports = 0;
        var exportFinished = false;

        pending.Schedule(async cancellationToken =>
        {
            using var registration = cancellationToken.Register(() => routingCancelled.SetResult());
            routingStarted.SetResult();
            // Model routing that returns successfully despite a cancellation request.
            return await releaseRouting.Task.WaitAsync(timeout);
        }, _ => Interlocked.Increment(ref staleExports));
        pending.Schedule(_ => Task.FromResult(0), _ =>
        {
            exportStarted.SetResult();
            exportFinished = releaseExport.Wait(timeout);
        });

        Task<bool>? drain = null;
        try
        {
            await Task.WhenAll(routingStarted.Task, exportStarted.Task).WaitAsync(timeout);
            drain = Task.Run(DrainAndCheckExport);
            await routingCancelled.Task.WaitAsync(timeout);
            pending.Schedule(_ => Task.FromResult(0), _ => Interlocked.Increment(ref staleExports));
            releaseRouting.SetResult(0);

            Assert.False(drain.IsCompleted);
        }
        finally
        {
            releaseRouting.TrySetResult(0);
            releaseExport.Set();
            drain ??= Task.Run(DrainAndCheckExport);
            await drain.WaitAsync(timeout);
        }

        Assert.True(await drain);
        Assert.Equal(0, Volatile.Read(ref staleExports));

        bool DrainAndCheckExport()
        {
            pending.Drain(TimeSpan.Zero);
            return exportFinished;
        }
    }

    [Fact]
    public void Emit_TagsTheRootWithTheImportKind()
    {
        using var telemetry = new RecordingTelemetryService();
        var timeline = new PerformanceTimeline(ImportTelemetry.PerformanceSpanName, TimeProvider.System);
        using (timeline.Measure(ImportTelemetry.ContainerSpanName))
        {
        }

        ImportTelemetry.Emit(telemetry, timeline, ImportTelemetry.Cold, DateTime.UtcNow);

        var root = Assert.Single(telemetry.Stopped, a => a.OperationName == "Test.Activity.Root");
        Assert.Equal(ImportTelemetry.Cold, root.GetTagItem(TelemetryTags.ImportKind));
    }

    [Fact]
    public void Emit_NestsTheContainerPhaseUnderThePerformanceSpan()
    {
        using var telemetry = new RecordingTelemetryService();
        // A fake clock keeps the recorded duration exact; a real one would also count however
        // long a loaded CI runner takes to reschedule this thread, which has exceeded 5 s.
        var clock = new FakeTimeProvider();
        var timeline = new PerformanceTimeline(ImportTelemetry.PerformanceSpanName, clock);
        using (timeline.Measure(ImportTelemetry.ContainerSpanName))
        {
            clock.Advance(TimeSpan.FromMilliseconds(20));
        }

        ImportTelemetry.Emit(telemetry, timeline, ImportTelemetry.Cold, clock.GetUtcNow().UtcDateTime);

        var container = Assert.Single(telemetry.Stopped, a => a.OperationName == ImportTelemetry.ContainerSpanName);
        Assert.Equal(ImportTelemetry.PerformanceSpanName, container.Parent?.OperationName);
        Assert.Equal(TimeSpan.FromMilliseconds(20), container.Duration);
    }

    [Fact]
    public void Emit_ClosesTheRootAtTheRecordedImportEnd_NotAtEmitTime()
    {
        // The root is created on a background thread after import finished. Disposing it
        // normally would report a duration stretching to emit time, inflated by thread
        // scheduling and by the telemetry construction being measured against it.
        using var telemetry = new RecordingTelemetryService();
        var clock = new FakeTimeProvider();
        var timeline = new PerformanceTimeline(ImportTelemetry.PerformanceSpanName, clock);
        using (timeline.Measure(ImportTelemetry.ContainerSpanName))
        {
            clock.Advance(TimeSpan.FromMilliseconds(20));
        }

        var importEnd = clock.GetUtcNow().UtcDateTime;
        clock.Advance(TimeSpan.FromMilliseconds(150)); // stands in for the background scheduling + telemetry construction

        ImportTelemetry.Emit(telemetry, timeline, ImportTelemetry.Cold, importEnd);

        var root = Assert.Single(telemetry.Stopped, a => a.OperationName == "Test.Activity.Root");
        Assert.Equal(TimeSpan.FromMilliseconds(20), root.Duration);
    }

    [Fact]
    public void Emit_WhenTelemetryIsDisabled_DoesNotThrow()
    {
        var timeline = new PerformanceTimeline(ImportTelemetry.PerformanceSpanName, TimeProvider.System);
        using (timeline.Measure(ImportTelemetry.ContainerSpanName))
        {
        }

        Assert.Null(Record.Exception(() =>
            ImportTelemetry.Emit(new NullTelemetryService(), timeline, ImportTelemetry.Cold, DateTime.UtcNow)));
    }

    [Fact]
    public void Emit_InvokesTagRoot_BeforeReplayingPhaseSpans()
    {
        // tagRoot must run before Replay: RecordingTelemetryService's activities are stopped
        // (and, in production, exported) as soon as each phase span is disposed inside Replay.
        // A tag applied only after Replay returns would never reach those already-exported
        // phase spans — this is exactly the bug class EmitInBackground's TenantId/DataBoundary
        // tagging depends on not having.
        using var telemetry = new RecordingTelemetryService();
        var timeline = new PerformanceTimeline(ImportTelemetry.PerformanceSpanName, TimeProvider.System);
        using (timeline.Measure(ImportTelemetry.ContainerSpanName))
        {
        }

        ImportTelemetry.Emit(
            telemetry,
            timeline,
            ImportTelemetry.Cold,
            DateTime.UtcNow,
            root => root?.SetTag(TelemetryTags.DataBoundary, "EU"));

        var container = Assert.Single(telemetry.Stopped, a => a.OperationName == ImportTelemetry.ContainerSpanName);
        // container's direct parent is the "enclosing" span Replay creates (named after the
        // timeline itself); the DataBoundary tag lives one level further up, on the root.
        Assert.Equal("EU", container.Parent?.Parent?.GetTagItem(TelemetryTags.DataBoundary));
    }

    [Theory]
    [InlineData(1, ImportTelemetry.Cold)]
    [InlineData(2, ImportTelemetry.Warm)]
    [InlineData(3, ImportTelemetry.Warm)]
    [InlineData(99, ImportTelemetry.Warm)]
    public void ImportKindFor_IsColdOnlyForTheFirstImport(int importCount, string expected)
    {
        Assert.Equal(expected, ImportTelemetry.ImportKindFor(importCount));
    }

    [Fact]
    public void NextImportKind_ReturnsAKnownKind()
    {
        // The counter behind this is process-wide and cannot be reset, so the exact value
        // depends on what ran before. ImportKindFor covers the mapping; this only pins that
        // NextImportKind is wired to it.
        Assert.Contains(ImportTelemetry.NextImportKind(), new[] { ImportTelemetry.Cold, ImportTelemetry.Warm });
    }

    /// <summary>ITelemetryService backed by a real ActivitySource plus a listener, so
    /// spans are actually created and their stop events can be inspected.</summary>
    private sealed class RecordingTelemetryService : ITelemetryService
    {
        private readonly ActivitySource _source;
        private readonly ActivityListener _listener;

        public RecordingTelemetryService()
        {
            _source = new ActivitySource("import-telemetry-test-" + Guid.NewGuid().ToString("N"));
            _listener = new ActivityListener
            {
                ShouldListenTo = src => src == _source,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
                ActivityStopped = Stopped.Add,
            };
            ActivitySource.AddActivityListener(_listener);
        }

        public List<Activity> Stopped { get; } = new();

        public Activity? StartActivity(string name, ActivityKind kind = ActivityKind.Internal, DateTimeOffset startTime = default) =>
            _source.StartActivity(name, kind, parentContext: default, tags: null, links: null, startTime: startTime);

        public Activity? StartRootActivity(DateTimeOffset startTime = default, string? name = null) =>
            StartActivity(name ?? "Test.Activity.Root", ActivityKind.Server, startTime);

        public TelemetryActivityScope? StartActivityWithParent(string name, ActivityContext parentContext,
            ActivityKind kind = ActivityKind.Internal, DateTimeOffset startTime = default) =>
            parentContext == default
                ? StartIndependentRootActivity(name, kind, startTime)
                : (_source.StartActivity(name, kind, parentContext, startTime: startTime) is { } started ? new TelemetryActivityScope(started) : null);

        public TelemetryActivityScope? StartIndependentRootActivity(string name, ActivityKind kind = ActivityKind.Server,
            DateTimeOffset startTime = default, bool activate = true)
        {
            var previous = Activity.Current;
            Activity.Current = null;
            var activity = _source.CreateActivity(name, kind, parentId: string.Empty, idFormat: ActivityIdFormat.W3C);
            if (startTime != default)
                activity?.SetStartTime(startTime.UtcDateTime);
            activity?.Start();
            if (!activate || activity is null)
                Activity.Current = previous;
            return activity is null ? null :
                new TelemetryActivityScope(activity, previous, restoreAmbient: true, activated: activate);
        }

        public Activity? TagInvocation(CommandInvocation commandInvocation) => Activity.Current;

        public Activity? AddTag(string propertyName, object? value, Activity? activity = null) => activity;

        public void Dispose()
        {
            _listener.Dispose();
            _source.Dispose();
        }
    }

    /// <summary>Stands in for a telemetry service with telemetry.enabled=false.</summary>
    private sealed class NullTelemetryService : ITelemetryService
    {
        public Activity? StartActivity(string name, ActivityKind kind = ActivityKind.Internal, DateTimeOffset startTime = default) => null;
        public Activity? StartRootActivity(DateTimeOffset startTime = default, string? name = null) => null;
        public TelemetryActivityScope? StartActivityWithParent(string name, ActivityContext parentContext,
            ActivityKind kind = ActivityKind.Internal, DateTimeOffset startTime = default) => null;
        public TelemetryActivityScope? StartIndependentRootActivity(string name, ActivityKind kind = ActivityKind.Server,
            DateTimeOffset startTime = default, bool activate = true) => null;
        public Activity? TagInvocation(CommandInvocation commandInvocation) => null;
        public Activity? AddTag(string propertyName, object? value, Activity? activity = null) => null;
        public void Dispose() { }
    }
}

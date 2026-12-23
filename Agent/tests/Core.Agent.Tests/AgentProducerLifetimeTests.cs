// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Diagnostics;
using Core.Abstractions;
using Core.Agent.Telemetry;
using Core.Telemetry.Buffering;
using Microsoft.Extensions.Time.Testing;
using Tests.Common.Utilities;

namespace Core.Agent.Tests;

[Collection("AgentTelemetry")]
public sealed class AgentProducerLifetimeTests
{

    [Fact]
    public async Task CallbackWithoutActivity_KeepsCoreRunningUntilItsBodyFinishes()
    {
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(), async harness =>
        {
            var scope = harness.CreateScope();
            var lifetime = new AgentRuntimeLifetime(scope, harness.Clock);
            using var root = scope.Telemetry.StartIndependentRootActivity("Agent.Session");
            var callback = lifetime.TryEnterProducer();
            Assert.NotNull(callback);

            var completion = lifetime.CompleteAsync(root?.Activity);
            Assert.Null(lifetime.TryEnterProducer());
            Assert.False(completion.IsCompleted);
            Assert.Equal(TelemetryLayerState.Running, scope.State);
            Assert.Null(scope.FileSession.PublishedPath);
            callback.Dispose();

            Assert.Equal(TelemetryLayerCompletion.Published, await completion.WaitAsync(AgentTestTimeouts.HangGuard));
            Assert.Single(harness.ReadEntries());
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProducerDeadline_PreventsPublicationAndNeverStopsTheActiveCallback(bool enabled)
    {
        var clock = new FakeTimeProvider();
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(enabled, timeProvider: clock), async harness =>
        {
            var scope = harness.CreateScope();
            var lifetime = new AgentRuntimeLifetime(scope, clock);
            using var root = scope.Telemetry.StartIndependentRootActivity("Agent.Session");
            using var callback = lifetime.TryEnterProducer();
            using var child = scope.Telemetry.StartActivityWithParent("Agent.Send", root?.Activity.Context ?? default);
            Assert.NotNull(callback);

            var completion = lifetime.CompleteAsync(root?.Activity);
            Assert.Equal(TelemetryLayerState.Running, scope.State);
            clock.Advance(AgentRuntimeLifetime.ProducerDrainBudget);
            Assert.Equal(enabled ? TelemetryLayerCompletion.NotPublished : TelemetryLayerCompletion.Disabled,
                await completion.WaitAsync(AgentTestTimeouts.HangGuard));
            Assert.Null(scope.FileSession.PublishedPath);
            if (enabled)
                Assert.False(child!.Activity.IsStopped);
            Assert.Null(lifetime.TryEnterProducer(teardown: true));

            child?.Dispose();
            callback.Dispose();
            Assert.Null(scope.FileSession.PublishedPath);
            Assert.Same(completion, lifetime.CompleteAsync());
        });
    }

    [Fact]
    public async Task ShutdownDrainBudget_IsTwoSecondsOnTheInjectedClock()
    {
        var clock = new FakeTimeProvider();
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(timeProvider: clock), async harness =>
        {
            var scope = harness.CreateScope();
            var lifetime = new AgentRuntimeLifetime(scope, clock);
            using var root = scope.Telemetry.StartIndependentRootActivity("Agent.Session");
            using var callback = lifetime.TryEnterProducer();
            var completion = lifetime.CompleteAsync(root?.Activity);
            clock.Advance(TimeSpan.FromMilliseconds(1999));
            Assert.False(completion.IsCompleted);
            clock.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Equal(TelemetryLayerCompletion.NotPublished, await completion.WaitAsync(AgentTestTimeouts.HangGuard));
        });
    }

    [Fact]
    public async Task BusinessDuration_DoesNotConsumeTheProducerDrainBudget()
    {
        var clock = new FakeTimeProvider();
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(timeProvider: clock), async harness =>
        {
            var scope = harness.CreateScope();
            var lifetime = new AgentRuntimeLifetime(scope, clock);
            using var root = scope.Telemetry.StartIndependentRootActivity("Agent.Session");
            using var callback = lifetime.TryEnterProducer();
            clock.Advance(TimeSpan.FromMinutes(20));
            Assert.Equal(AgentRuntimeLifetime.ProducerDrainBudget, lifetime.RemainingDrainTime);

            var completion = lifetime.CompleteAsync(root?.Activity);
            clock.Advance(AgentRuntimeLifetime.ProducerDrainBudget - TimeSpan.FromSeconds(1));
            Assert.Equal(TimeSpan.FromSeconds(1), lifetime.RemainingDrainTime);
            Assert.False(completion.IsCompleted);
            Assert.Equal(TelemetryLayerState.Running, scope.State);
            callback!.Dispose();
            Assert.Equal(TelemetryLayerCompletion.Published, await completion.WaitAsync(AgentTestTimeouts.HangGuard));
        });
    }

    [Fact]
    public async Task DisabledLifetime_BoundsSynchronousCleanupWithoutPublishingFiles()
    {
        var clock = new FakeTimeProvider();
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(false, timeProvider: clock), async harness =>
        {
            var scope = harness.CreateScope();
            var lifetime = new AgentRuntimeLifetime(scope, clock);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var release = new ManualResetEventSlim();
            var cleanup = lifetime.RunCleanupAsync(() =>
            {
                entered.TrySetResult();
                if (!release.Wait(AgentTestTimeouts.HangGuard))
                    throw new TimeoutException("Cleanup barrier was not released.");
                exited.TrySetResult();
                return Task.CompletedTask;
            });
            try
            {
                await entered.Task.WaitAsync(AgentTestTimeouts.HangGuard);
                var completion = lifetime.CompleteAsync();
                clock.Advance(AgentRuntimeLifetime.ProducerDrainBudget);
                Assert.False(await cleanup.WaitAsync(AgentTestTimeouts.HangGuard));
                Assert.Equal(TelemetryLayerCompletion.Disabled, await completion.WaitAsync(AgentTestTimeouts.HangGuard));
                Assert.Null(scope.FileSession.PublishedPath);
                Assert.False(Directory.Exists(harness.DirectoryPath));
            }
            finally
            {
                release.Set();
                await exited.Task.WaitAsync(AgentTestTimeouts.HangGuard);
            }
        });
    }

    [Fact]
    public async Task StopCallbacks_UseTheOriginalDeadlineBeforeCoreCompletion()
    {
        var clock = new FakeTimeProvider();
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(timeProvider: clock), async harness =>
        {
            var scope = harness.CreateScope();
            var lifetime = new AgentRuntimeLifetime(scope, clock);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var release = new ManualResetEventSlim();
            using var registration = lifetime.StoppingToken.Register(() =>
            {
                entered.TrySetResult();
                if (!release.Wait(AgentTestTimeouts.HangGuard))
                    throw new TimeoutException("Cancellation barrier was not released.");
                exited.TrySetResult();
            });
            lifetime.BeginDrain();
            try
            {
                await entered.Task.WaitAsync(AgentTestTimeouts.HangGuard);
                clock.Advance(AgentRuntimeLifetime.ProducerDrainBudget - TimeSpan.FromSeconds(1));
                Assert.Equal(TimeSpan.FromSeconds(1), lifetime.RemainingDrainTime);
                var completion = lifetime.CompleteAsync();
                Assert.Equal(TelemetryLayerState.Running, scope.State);
                clock.Advance(TimeSpan.FromSeconds(1));
                Assert.Equal(TelemetryLayerCompletion.NotPublished, await completion.WaitAsync(AgentTestTimeouts.HangGuard));
                Assert.Contains("producer_deadline", lifetime.Diagnostics);
            }
            finally
            {
                release.Set();
                await exited.Task.WaitAsync(AgentTestTimeouts.HangGuard);
            }
        });
    }

    [Fact]
    public async Task CancellationDuringDrain_IsTrackedAndClosedCancellationIsRejected()
    {
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(), async harness =>
        {
            var scope = harness.CreateScope();
            var lifetime = new AgentRuntimeLifetime(scope, harness.Clock);
            using var root = scope.Telemetry.StartIndependentRootActivity("Agent.Session");
            using var cancellation = new CancellationTokenSource();
            using var release = new ManualResetEventSlim();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellation.Token.Register(() =>
            {
                entered.TrySetResult();
                if (!release.Wait(AgentTestTimeouts.HangGuard))
                    throw new TimeoutException("Cancellation was not released.");
            });
            lifetime.BeginDrain();
            var cancelling = lifetime.CancelAsync(cancellation);
            try
            {
                await entered.Task.WaitAsync(AgentTestTimeouts.HangGuard);
                var completion = lifetime.CompleteAsync(root?.Activity);
                Assert.False(completion.IsCompleted);
                Assert.Equal(TelemetryLayerState.Running, scope.State);
                release.Set();
                await cancelling.WaitAsync(AgentTestTimeouts.HangGuard);
                Assert.Equal(TelemetryLayerCompletion.Published, await completion.WaitAsync(AgentTestTimeouts.HangGuard));
            }
            finally
            {
                release.Set();
                await cancelling.WaitAsync(AgentTestTimeouts.HangGuard);
            }

            using var late = new CancellationTokenSource();
            await lifetime.CancelAsync(late);
            Assert.False(late.IsCancellationRequested);
            Assert.Contains("cancellation_not_admitted", lifetime.Diagnostics);
        });
    }

    [Fact]
    public async Task CleanupFailure_StillRecordsTeardownAndPreservesTheFrozenBusinessResult()
    {
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(), async harness =>
        {
            var scope = harness.CreateScope();
            var lifetime = new AgentRuntimeLifetime(scope, harness.Clock);
            using var root = scope.Telemetry.StartIndependentRootActivity("Agent.Session");
            Assert.NotNull(root);
            root.Activity.SetStatus(ActivityStatusCode.Error);
            var terminal = new Dictionary<string, object?> { [TelemetryTags.RecoveryOutcome] = "error" };
            lifetime.RegisterCleanup(() =>
            {
                Assert.Equal(TelemetryLayerState.Running, scope.State);
                Assert.False(root.Activity.IsStopped);
                using var producer = lifetime.TryEnterProducer(teardown: true);
                Assert.NotNull(producer);
                using var child = scope.Telemetry.StartActivityWithParent("Agent.Send", root.Activity.Context);
                Assert.NotNull(child);
                root.Activity.SetStatus(ActivityStatusCode.Ok);
                root.Activity.SetTag(TelemetryTags.RecoveryOutcome, "wrong");
                terminal[TelemetryTags.RecoveryOutcome] = "changed after freeze";
                throw new InvalidOperationException("Sensitive details must not appear in diagnostics.");
            });

            Assert.Equal(TelemetryLayerCompletion.Published,
                await lifetime.CompleteAsync(root.Activity, terminal).WaitAsync(AgentTestTimeouts.HangGuard));
            Assert.Contains("cleanup_failed", lifetime.Diagnostics);
            Assert.DoesNotContain(lifetime.Diagnostics, code => code.Contains("Sensitive", StringComparison.Ordinal));
            Assert.False(scope.FileSession.Failed);
            var record = Assert.Single(harness.ReadEntries(),
                entry => entry.GetProperty("operationName").GetString() == "Agent.Session");
            Assert.Equal("Error", record.GetProperty("status").GetString());
            Assert.Equal("error", AgentLayerTestHarness.Tags(record)[TelemetryTags.RecoveryOutcome].GetString());
        });
    }
}

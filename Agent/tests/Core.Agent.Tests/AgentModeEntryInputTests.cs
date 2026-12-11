using System.Diagnostics;
using Core.Abstractions;
using Core.Agent.AgentMode;
using Core.Agent.Hosting;
using Core.Agent.Telemetry;
using Tests.Common.Utilities;
using Xunit;

namespace Core.Agent.Tests;

/// <summary>Chat turns driven by the test; each send runs the next scripted step.</summary>
internal sealed class ScriptedTurns : AgentModeEntry.IChatTurns
{
    private readonly Queue<Func<CancellationToken, Task>> _steps = new();
    private TaskCompletionSource _aborted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly List<string> Prompts = [];
    public int Aborts;

    public bool SessionClosed => false;
    public SessionErrored? LastError { get; set; }
    public bool LastSendCalledClosingTool { get; set; } = true;
    public Activity? StartActivity(string name) => null;

    public ScriptedTurns Then(Func<CancellationToken, Task> step)
    {
        _steps.Enqueue(step);
        return this;
    }

    public Task Aborted => _aborted.Task;

    public Task SendAsync(string prompt, CancellationToken ct)
    {
        Prompts.Add(prompt);
        LastError = null;
        _aborted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        return _steps.Count > 0 ? _steps.Dequeue()(ct) : Task.CompletedTask;
    }

    /// <summary>What AbortAsync returns; a pending task models an abort RPC with no reply.</summary>
    public Task AbortReply = Task.CompletedTask;

    public Task AbortAsync(CancellationToken ct)
    {
        Aborts++;
        _aborted.TrySetResult();
        return AbortReply;
    }

    /// <summary>A turn that runs until the host aborts it.</summary>
    public async Task UntilAborted()
    {
        await Aborted;
        throw new OperationCanceledException();
    }
}

/// <summary>Console writer that signals when the approval prompt has been written.</summary>
internal sealed class PromptSignalWriter : StringWriter
{
    public readonly TaskCompletionSource ApprovalShown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource PromptShown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource? _textShown;
    private string? _text;

    /// <summary>Completes when a later write contains <paramref name="text"/>.</summary>
    public Task WaitForText(string text)
    {
        lock (this)
        {
            _text = text;
            _textShown = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (ToString().Contains(text, StringComparison.Ordinal))
                _textShown.TrySetResult();
            return _textShown.Task;
        }
    }

    public override void Write(string? value)
    {
        base.Write(value);
        lock (this)
        {
            if (_text is not null && value?.Contains(_text, StringComparison.Ordinal) == true)
                _textShown?.TrySetResult();
        }
        if (value?.Contains("[y]es", StringComparison.Ordinal) == true)
            ApprovalShown.TrySetResult();
        if (value?.StartsWith("> ", StringComparison.Ordinal) == true)
            PromptShown.TrySetResult();
    }
}

[Collection("Console")]
public class AgentModeEntryInputTests
{
    private static async Task<string> RunLoopAsync(
        ScriptedTurns turns, FakeKeySource? source, ConsoleApprovalPrompt? approval = null,
        bool interactive = true, Func<PromptSignalWriter, Task>? whileRunning = null)
    {
        using var keys = source is null ? null : new ConsoleKeyReader(source, () => { });
        keys?.Start();
        approval ??= new ConsoleApprovalPrompt(keys: keys);
        var writer = new PromptSignalWriter();
        var prevOut = Console.Out;
        Console.SetOut(writer);
        try
        {
            var loop = AgentModeEntry.RunChatLoopAsync(turns, approval, keys, spinner: null,
                "first", interactive, CancellationToken.None);
            if (whileRunning is not null)
                await whileRunning(writer).WaitAsync(AgentTestTimeouts.HangGuard);
            await loop.WaitAsync(AgentTestTimeouts.HangGuard);
            return writer.ToString();
        }
        finally
        {
            Console.SetOut(prevOut);
        }
    }

    private static ConsoleApprovalPrompt NewApproval(FakeKeySource source, out ConsoleKeyReader keys)
    {
        keys = new ConsoleKeyReader(source, () => { });
        return new ConsoleApprovalPrompt(keys: keys);
    }

    /// <summary>
    /// Runs the interactive loop inside a session whose key reader cancels the session on
    /// Ctrl+C, as RunAsync wires it. Returns the session exit code.
    /// </summary>
    private static async Task<int> RunSessionWithKeysAsync(ScriptedTurns turns, FakeKeySource source,
        Func<ConsoleKeyReader, ConsoleApprovalPrompt>? approval = null,
        Func<PromptSignalWriter, Task>? whileRunning = null)
    {
        var code = -1;
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(), async harness =>
        {
            var scope = harness.CreateScope();
            using var session = new CancellationTokenSource();
            var keys = new ConsoleKeyReader(source, session.Cancel);
            keys.Start();
            code = await AgentModeEntry.RunSessionAsync(() => scope, async (_, _) =>
            {
                var writer = new PromptSignalWriter();
                var prevOut = Console.Out;
                Console.SetOut(writer);
                try
                {
                    var loop = AgentModeEntry.RunChatLoopAsync(turns,
                        approval?.Invoke(keys) ?? new ConsoleApprovalPrompt(keys: keys),
                        keys, null, "first", true, session.Token);
                    if (whileRunning is not null)
                        await whileRunning(writer).WaitAsync(AgentTestTimeouts.HangGuard);
                    await loop.WaitAsync(AgentTestTimeouts.HangGuard);
                }
                finally
                {
                    Console.SetOut(prevOut);
                }
                AgentModeEntry.ThrowForSessionEnd(true, turns.LastError, hasOutcome: false, session.Token);
            }, () => { }, harness.Clock, restoreTerminal: keys.Dispose).WaitAsync(AgentTestTimeouts.HangGuard);
            Assert.Equal(1, source.RestoreCount);
        });
        return code;
    }

    /// <summary>A turn that runs until the session token is cancelled.</summary>
    private static Func<CancellationToken, Task> UntilCancelled(TaskCompletionSource? started = null) =>
        async ct =>
        {
            started?.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        };

    [Theory]
    [InlineData("")]
    [InlineData("some draft")]
    public async Task CtrlC_AtThePrompt_ExitsWith130(string draft)
    {
        var source = new FakeKeySource();
        var turns = new ScriptedTurns();
        var code = await RunSessionWithKeysAsync(turns, source, whileRunning: async writer =>
        {
            await writer.PromptShown.Task;
            if (draft.Length > 0)
            {
                // Ctrl+C is pressed once the draft is on the screen.
                var drawn = writer.WaitForText(draft);
                source.Type(draft);
                await drawn;
            }
            source.Type(Keys.CtrlC);
        });
        Assert.Equal(130, code);
        Assert.Equal(["first"], turns.Prompts);
    }

    [Fact]
    public async Task CtrlC_WhileThinking_ExitsWith130()
    {
        var source = new FakeKeySource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var turns = new ScriptedTurns().Then(UntilCancelled(started));
        var code = await RunSessionWithKeysAsync(turns, source, whileRunning: async _ =>
        {
            await started.Task;
            source.Type(Keys.CtrlC);
        });
        Assert.Equal(130, code);
        Assert.Equal(0, turns.Aborts);
    }

    [Fact]
    public async Task CtrlC_AtApproval_NeverApproves_AndExitsWith130()
    {
        var source = new FakeKeySource();
        ConsoleApprovalPrompt? approval = null;
        Task<bool>? tool = null;
        var turns = new ScriptedTurns().Then(async ct =>
        {
            tool = approval!.RequestRewriteAsync("powershell", "az group delete", CancellationToken.None);
            await Task.Delay(Timeout.Infinite, ct);
        });
        var code = await RunSessionWithKeysAsync(turns, source,
            keys => approval = new ConsoleApprovalPrompt(keys: keys),
            async writer =>
            {
                await writer.ApprovalShown.Task;
                source.Type("y");
                source.Type(Keys.CtrlC);
            });
        Assert.Equal(130, code);
        Assert.False(await tool!.WaitAsync(AgentTestTimeouts.HangGuard));
    }

    [Fact]
    public async Task CtrlC_PressedRepeatedly_ExitsOnceWith130()
    {
        var source = new FakeKeySource();
        source.Type(Keys.CtrlC, Keys.CtrlC, Keys.CtrlC);
        Assert.Equal(130, await RunSessionWithKeysAsync(new ScriptedTurns(), source));
    }

    [Fact]
    public async Task CtrlC_AfterAnSdkError_ExitsWith130()
    {
        var source = new FakeKeySource();
        var errored = new ScriptedTurns();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        errored.Then(_ =>
        {
            errored.LastError = new SessionErrored("rate_limit", "offline failure", null, 429, null, DateTimeOffset.UtcNow);
            started.TrySetResult();
            return Task.FromException(new OperationCanceledException());
        });
        var code = await RunSessionWithKeysAsync(errored, source, whileRunning: async writer =>
        {
            await started.Task;
            while (!writer.ToString().Contains("offline failure", StringComparison.Ordinal))
                await Task.Yield();
            source.Type(Keys.CtrlC);
        });
        Assert.Equal(130, code);
    }

    [Fact]
    public async Task CtrlC_WhileTheAbortRpcHasNoReply_ExitsWith130()
    {
        var source = new FakeKeySource();
        var turns = new ScriptedTurns { AbortReply = new TaskCompletionSource().Task };
        turns.Then(_ => turns.UntilAborted());
        source.Type(Keys.Esc);
        var code = await RunSessionWithKeysAsync(turns, source, whileRunning: async _ =>
        {
            await turns.Aborted;
            source.Type(Keys.CtrlC);
        });
        Assert.Equal(130, code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingAtThePrompt_ExitsWith0_AfterAnErrorAndWithoutAPlan(bool endOfInput)
    {
        var source = new FakeKeySource();
        var turns = new ScriptedTurns();
        turns.Then(_ =>
        {
            turns.LastError = new SessionErrored("rate_limit", "offline failure", null, 429, null, DateTimeOffset.UtcNow);
            return Task.FromException(new OperationCanceledException());
        });
        if (endOfInput)
            source.Type(Keys.CtrlD);
        else
        {
            source.Type("exit");
            source.Type(Keys.Enter);
        }
        Assert.Equal(0, await RunSessionWithKeysAsync(turns, source));
    }

    [Fact]
    public async Task Esc_WhileThinking_InterruptsOnlyTheTurn_AndReturnsToPrompt()
    {
        var source = new FakeKeySource();
        var turns = new ScriptedTurns();
        turns.Then(_ => turns.UntilAborted());
        source.Type(Keys.Esc);
        source.Type("again");
        source.Type(Keys.Enter);
        source.Type("exit");
        source.Type(Keys.Enter);

        var output = await RunLoopAsync(turns, source);

        Assert.Equal(1, turns.Aborts);
        Assert.Equal(["first", "again"], turns.Prompts);
        Assert.Contains("aborted by user", output);
    }

    [Fact]
    public async Task SdkError_IsShown_AndTheSessionReturnsToPrompt()
    {
        var source = new FakeKeySource();
        var turns = new ScriptedTurns();
        turns.Then(_ =>
        {
            turns.LastError = new SessionErrored("rate_limit", "offline failure", null, 429, null, DateTimeOffset.UtcNow);
            return Task.FromException(new OperationCanceledException());
        });
        source.Type("retry");
        source.Type(Keys.Enter);
        source.Type("exit");
        source.Type(Keys.Enter);

        var output = await RunLoopAsync(turns, source);

        Assert.Equal(["first", "retry"], turns.Prompts);
        Assert.Contains("offline failure", output);
    }

    [Fact]
    public async Task ApprovalCancelledByAFinishedTurn_DoesNotOpen()
    {
        var turns = new ScriptedTurns();
        var approval = new ConsoleApprovalPrompt();
        using var turnCts = new CancellationTokenSource();
        Task<bool>? tool = null;
        turns.Then(_ =>
        {
            tool = approval.RequestRewriteAsync("powershell", "az group delete", turnCts.Token);
            turnCts.Cancel();
            turns.LastError = new SessionErrored("unknown", "offline failure", null, null, null, DateTimeOffset.UtcNow);
            return Task.FromException(new OperationCanceledException());
        });

        var output = await RunLoopAsync(turns, source: null, approval, interactive: false);

        Assert.DoesNotContain("[y]es", output);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tool!);
    }

    [Fact]
    public async Task ContinuousTyping_DoesNotKeepTheApprovalFromOpening()
    {
        var source = new FakeKeySource();
        var approval = NewApproval(source, out var keys);
        using var _ = keys;
        keys.Start();
        var turns = new ScriptedTurns();
        var requested = new TaskCompletionSource<Task<bool>>(TaskCreationOptions.RunContinuationsAsynchronously);
        turns.Then(async _ =>
        {
            // The typed keys are already queued; the thinking view is their only reader
            // until a request opens the approval, so an empty queue means it took them.
            await Task.Run(async () =>
            {
                while (keys.QueuedCount > 0)
                    await Task.Yield();
            }).WithAgentHangGuard();
            var request = approval.RequestRewriteAsync("powershell", "az group delete", CancellationToken.None);
            requested.SetResult(request);
            await request;
        });

        var prevOut = Console.Out;
        var writer = new PromptSignalWriter();
        Console.SetOut(writer);
        try
        {
            // All typed keys are queued before the turn starts, so the thinking view takes
            // them before it opens the approval.
            source.Type("zzzzzzzz");
            await Task.Run(async () =>
            {
                while (keys.QueuedCount < 8)
                    await Task.Yield();
            }).WithAgentHangGuard();
            var loop = AgentModeEntry.RunChatLoopAsync(turns, approval, keys, null, "first", true, CancellationToken.None);
            await writer.ApprovalShown.Task.WaitAsync(AgentTestTimeouts.HangGuard);
            // Text typed before the approval opened is discarded; "n" answers it.
            source.Type("n");
            source.Type(Keys.Enter);
            // The approval can be drawn before the turn has stored the request task.
            var tool = await requested.Task.WaitAsync(AgentTestTimeouts.HangGuard);
            Assert.False(await tool.WaitAsync(AgentTestTimeouts.HangGuard));
            Assert.Equal(0, turns.Aborts);
            // Keys typed while the turn is still ending are discarded, so type only at the prompt.
            await writer.PromptShown.Task.WaitAsync(AgentTestTimeouts.HangGuard);
            source.Type("exit");
            source.Type(Keys.Enter);
            await loop.WaitAsync(AgentTestTimeouts.HangGuard);
        }
        finally
        {
            Console.SetOut(prevOut);
        }
    }

    [Fact]
    public async Task Oneshot_ReadsNoKeys()
    {
        var turns = new ScriptedTurns();
        await RunLoopAsync(turns, source: null, interactive: false);
        Assert.Equal(0, turns.Aborts);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Interactive_WithRedirectedInputOrOutput_Throws(bool inputRedirected, bool outputRedirected)
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => AgentModeEntry.RequireTerminal(true, inputRedirected, outputRedirected));
        Assert.Equal("Interactive recovery requires a terminal. Use --style oneshot when input or output is redirected.", ex.Message);
    }

    [Fact]
    public void KeyReader_StartsOnlyForInteractiveOriginalConsoleInput()
    {
        var original = new StringReader("");
        Assert.True(AgentModeEntry.StartsKeyReader(true, false, original, original));
        Assert.False(AgentModeEntry.StartsKeyReader(false, false, original, original));
        Assert.False(AgentModeEntry.StartsKeyReader(true, false, new StringReader("y"), original));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    public void OneshotOrTerminal_DoesNotThrow(bool interactive, bool inputRedirected, bool outputRedirected) =>
        AgentModeEntry.RequireTerminal(interactive, inputRedirected, outputRedirected);

    [Fact]
    public async Task CtrlC_DuringStartup_ExitsWith130_AndRestoresTheTerminal()
    {
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(), async harness =>
        {
            var scope = harness.CreateScope();
            var source = new FakeKeySource();
            using var cts = new CancellationTokenSource();
            var keys = new ConsoleKeyReader(source, cts.Cancel);
            keys.Start();
            source.Type(Keys.CtrlC);
            var code = await AgentModeEntry.RunSessionAsync(() => scope, async (_, _) =>
            {
                // Startup steps observe the session token.
                await Task.Delay(Timeout.Infinite, cts.Token);
            }, () => { }, harness.Clock, restoreTerminal: keys.Dispose).WaitAsync(AgentTestTimeouts.HangGuard);
            Assert.Equal(130, code);
            Assert.Equal(1, source.RestoreCount);
        });
    }

    [Fact]
    public async Task TransportFailure_EndsTheSession_WithExit1()
    {
        var source = new FakeKeySource();
        source.Type("exit");
        source.Type(Keys.Enter);
        var turns = new ScriptedTurns();
        turns.Then(_ => Task.FromException(new IOException("connection dropped")));
        Assert.Equal(1, await RunSessionWithKeysAsync(turns, source));
        Assert.Equal(["first"], turns.Prompts);
    }

    [Fact]
    public async Task ExitAfterAnSdkError_ExitsWith0()
    {
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(), async harness =>
        {
            var scope = harness.CreateScope();
            var error = new SessionErrored("rate_limit", "failed", null, 429, null, DateTimeOffset.UtcNow);
            var code = await AgentModeEntry.RunSessionAsync(() => scope, (_, _) =>
            {
                AgentModeEntry.ThrowForSessionEnd(interactive: true, error,
                    hasOutcome: false, CancellationToken.None);
                return Task.CompletedTask;
            }, () => { }, harness.Clock);
            Assert.Equal(0, code);
        });
    }

    [Fact]
    public void SessionEnd_CancellationIs130_OneshotReportsItsError()
    {
        var error = new SessionErrored("rate_limit", "failed", null, 429, null, DateTimeOffset.UtcNow);
        Assert.Throws<OperationCanceledException>(() =>
            AgentModeEntry.ThrowForSessionEnd(true, error, false, new CancellationToken(canceled: true)));
        Assert.Throws<AgentSessionFailedException>(() =>
            AgentModeEntry.ThrowForSessionEnd(false, error, true, CancellationToken.None));
    }

    [Fact]
    public async Task RealRpcError_DoesNotSendCorrection()
    {
        var turns = new ScriptedTurns { LastSendCalledClosingTool = false };
        turns.Then(_ => Task.FromException(new IOException("rpc failed")));
        await Assert.ThrowsAsync<IOException>(() => RunLoopAsync(turns, new FakeKeySource()));
        Assert.Equal(["first"], turns.Prompts);
    }

    [Fact]
    public async Task OpenApproval_IsClosedWhenTheTurnEnds()
    {
        var source = new FakeKeySource();
        var approval = NewApproval(source, out var keys);
        using var _ = keys;
        keys.Start();
        var turns = new ScriptedTurns();
        var writer = new PromptSignalWriter();
        var requested = new TaskCompletionSource<Task<bool>>(TaskCreationOptions.RunContinuationsAsynchronously);
        turns.Then(async _ =>
        {
            requested.SetResult(approval.RequestRewriteAsync("powershell", "az group delete", CancellationToken.None));
            await writer.ApprovalShown.Task;
        });

        var prevOut = Console.Out;
        Console.SetOut(writer);
        try
        {
            var loop = AgentModeEntry.RunChatLoopAsync(turns, approval, keys, null, "first", true, CancellationToken.None);
            await writer.ApprovalShown.Task.WaitAsync(AgentTestTimeouts.HangGuard);
            var tool = await requested.Task.WaitAsync(AgentTestTimeouts.HangGuard);
            Assert.False(await tool.WaitAsync(AgentTestTimeouts.HangGuard));
            source.Type("exit");
            source.Type(Keys.Enter);
            await loop.WaitAsync(AgentTestTimeouts.HangGuard);
        }
        finally
        {
            Console.SetOut(prevOut);
        }
        Assert.Equal(["first"], turns.Prompts);
    }

    [Fact]
    public async Task SetIn_LineInput_DrivesThePromptLoop()
    {
        var turns = new ScriptedTurns();
        var prevIn = Console.In;
        Console.SetIn(new StringReader("second\nexit\n"));
        try
        {
            await RunLoopAsync(turns, source: null);
        }
        finally
        {
            Console.SetIn(prevIn);
        }
        Assert.Equal(["first", "second"], turns.Prompts);
    }

    [Fact]
    public async Task UncooperativeCleanup_IsBoundedByTheSharedDeadline_ThenTheTerminalIsRestored()
    {
        var clock = new SignalingFakeTimeProvider();
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(timeProvider: clock), async harness =>
        {
            var scope = harness.CreateScope();
            var source = new FakeKeySource();
            var keys = new ConsoleKeyReader(source, () => { });
            keys.Start();
            var cleanupEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var running = AgentModeEntry.RunSessionAsync(() => scope, (_, lifetime) =>
            {
                lifetime.RegisterCleanup(async () =>
                {
                    cleanupEntered.TrySetResult();
                    await release.Task;
                });
                return Task.CompletedTask;
            }, () => { }, clock, restoreTerminal: keys.Dispose);

            await cleanupEntered.Task.WaitAsync(AgentTestTimeouts.HangGuard);
            await clock.WaitForTimerAsync(due => due == TimeSpan.FromSeconds(2), AgentTestTimeouts.HangGuard);
            Assert.False(running.IsCompleted);
            Assert.Equal(0, source.RestoreCount);
            clock.Advance(TimeSpan.FromSeconds(2));

            Assert.Equal(0, await running.WaitAsync(AgentTestTimeouts.HangGuard));
            Assert.Equal(1, source.RestoreCount);
            release.SetResult();
        });
    }

    /// <summary>Scope whose disposal waits until the test releases it.</summary>
    private sealed class StallingDisposeScope(ITelemetryLayerScope inner, Task release, TaskCompletionSource entered)
        : ITelemetryLayerScope
    {
        public ITelemetryService Telemetry => inner.Telemetry;
        public TelemetryInvocationContext Context => inner.Context;

        public Task<TelemetryLayerCompletion> CompleteAsync(Activity? root = null,
            IReadOnlyDictionary<string, object?>? terminalTags = null, ActivityStatusCode? terminalStatus = null,
            bool allowPublication = true) =>
            inner.CompleteAsync(root, terminalTags, terminalStatus, allowPublication);

        public async ValueTask DisposeAsync()
        {
            entered.TrySetResult();
            await release;
            await inner.DisposeAsync();
        }
    }

    [Fact]
    public async Task StalledScopeDisposal_IsBoundedByTwoSeconds_ThenTheTerminalIsRestored()
    {
        var clock = new SignalingFakeTimeProvider();
        await AgentLayerTestHarness.RunAsync(new AgentLayerTestHarness(timeProvider: clock), async harness =>
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var scope = new StallingDisposeScope(harness.CreateScope(), release.Task, entered);
            var source = new FakeKeySource();
            var keys = new ConsoleKeyReader(source, () => { });
            keys.Start();
            var running = AgentModeEntry.RunSessionAsync(() => scope, (_, _) => Task.CompletedTask,
                () => { }, clock, restoreTerminal: keys.Dispose);

            await entered.Task.WaitAsync(AgentTestTimeouts.HangGuard);
            await clock.WaitForTimerAsync(due => due == TimeSpan.FromSeconds(2), AgentTestTimeouts.HangGuard);
            clock.Advance(TimeSpan.FromMilliseconds(1999));
            Assert.False(running.IsCompleted);
            Assert.Equal(0, source.RestoreCount);
            clock.Advance(TimeSpan.FromMilliseconds(1));

            Assert.Equal(0, await running.WaitAsync(AgentTestTimeouts.HangGuard));
            Assert.Equal(1, source.RestoreCount);
            release.SetResult();
        });
    }

    private sealed class CompletingReader(TaskCompletionSource send) : TextReader
    {
        public override string? ReadLine()
        {
            send.SetResult();
            return "y";
        }
    }

    [Fact]
    public async Task ActualTurnEndDuringSynchronousRead_CannotApprove()
    {
        var send = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var approval = new ConsoleApprovalPrompt();
        Task<bool>? tool = null;
        var turns = new ScriptedTurns().Then(_ =>
        {
            tool = approval.RequestRewriteAsync("powershell", "az group delete", CancellationToken.None);
            return send.Task;
        });
        var originalInput = Console.In;
        var originalOutput = Console.Out;
        Console.SetIn(new CompletingReader(send));
        Console.SetOut(TextWriter.Null);
        try
        {
            await AgentModeEntry.RunChatLoopAsync(turns, approval, null, null, "first", false, CancellationToken.None)
                .WaitAsync(AgentTestTimeouts.HangGuard);
            Assert.False(await tool!.WaitAsync(AgentTestTimeouts.HangGuard));
        }
        finally
        {
            Console.SetIn(originalInput);
            Console.SetOut(originalOutput);
        }
    }

    /// <summary>Renderer that signals when the spinner stops after it is armed.</summary>
    private sealed class SpinnerStopSignal : IAgentRenderer
    {
        public volatile bool Armed;
        public readonly TaskCompletionSource Stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void OnText(string chunk) { }
        public void OnEvent(AgentEvent ev) { }
        public void OnSpinnerFrame(string frame, string verb) { }
        public void OnSpinnerStop()
        {
            if (Armed) Stopped.TrySetResult();
        }
        public void RunExclusive(Action action) => action();
    }

    [Fact]
    public async Task SessionCancelled_WhileSendIsPending_StopsWaitingForApprovals_AndDeniesThemWhenTheSendEnds()
    {
        var approval = new ConsoleApprovalPrompt();
        var renderer = new SpinnerStopSignal();
        var spinner = new SpinnerService(renderer);
        var sendStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sendEnd = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var turns = new ScriptedTurns();
        turns.Then(_ =>
        {
            sendStarted.TrySetResult();
            return sendEnd.Task;
        });

        using var cts = new CancellationTokenSource();
        var writer = new PromptSignalWriter();
        var prevOut = Console.Out;
        Console.SetOut(writer);
        try
        {
            var loop = AgentModeEntry.RunChatLoopAsync(turns, approval, null, spinner, "first", false, cts.Token);
            await sendStarted.Task.WaitAsync(AgentTestTimeouts.HangGuard);
            renderer.Armed = true;
            _ = Task.Run(cts.Cancel);

            // The approval wait ends while the send is still pending.
            await renderer.Stopped.Task.WaitAsync(AgentTestTimeouts.HangGuard);
            var tool = approval.RequestRewriteAsync("powershell", "az group delete", CancellationToken.None);
            sendEnd.TrySetResult();

            await loop.WaitAsync(AgentTestTimeouts.HangGuard);
            Assert.False(await tool.WaitAsync(AgentTestTimeouts.HangGuard));
            Assert.DoesNotContain("[y]es", writer.ToString());
        }
        finally
        {
            sendEnd.TrySetResult();
            Console.SetOut(prevOut);
        }
    }

    [Fact]
    public async Task Oneshot_SendIOException_Propagates()
    {
        var turns = new ScriptedTurns();
        turns.Then(_ => Task.FromException(new IOException("pipe closed")));

        await Assert.ThrowsAsync<IOException>(() => RunLoopAsync(turns, source: null, interactive: false));
    }

    [Fact]
    public async Task Interactive_SendIOException_Propagates()
    {
        var turns = new ScriptedTurns();
        turns.Then(_ => Task.FromException(new IOException("pipe closed")));
        await Assert.ThrowsAsync<IOException>(() => RunLoopAsync(turns, new FakeKeySource()));
    }
}

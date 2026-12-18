using System.Text.RegularExpressions;
using System.Threading.Channels;
using Core.Agent.Hooks;
using GitHub.Copilot;

namespace Core.Agent.Hosting;

/// <summary>
/// SDK <c>OnPermissionRequest</c> callback runs on a background dispatch thread
/// owned by the daemon. Calling <see cref="Console.ReadLine"/> there races
/// against any other reader the host loop might run, and on Windows the global
/// stdin reader can return EOF instead of blocking when two threads contend.
///
/// This sink decouples the producer (SDK callback) from the consumer (host's
/// main thread): callbacks post a request + <see cref="TaskCompletionSource{TResult}"/>
/// onto an unbounded channel and await the answer. The host pumps the channel
/// on its own thread via <see cref="PumpOneAsync"/>, where it can safely write
/// the prompt and read the answer. Only the pump thread ever touches stdin,
/// so the stdin race goes away by construction.
///
/// Pattern:    background producer → channel → single-threaded consumer.
/// Avoid:      ❌ calling <see cref="Console.ReadLine"/> from the SDK callback
///                directly (the bug we're fixing);
///             ❌ blocking the SDK callback synchronously waiting on the host —
///                a single Channel + TaskCompletionSource lets the callback
///                await without occupying a daemon thread.
/// </summary>
public sealed class ConsoleApprovalPrompt
{
    private readonly SpinnerService? _spinner;
    private readonly IAgentRenderer? _renderer;
    private readonly ConsoleKeyReader? _keys;
    private readonly ConsoleAgentRenderer? _output;

    /// <param name="keys">
    /// Reads the answer key by key when set; otherwise the answer is one line from
    /// <see cref="Console.In"/>.
    /// </param>
    /// <param name="output">
    /// Console renderer that redraws the open approval line after its own output.
    /// </param>
    public ConsoleApprovalPrompt(
        SpinnerService? spinner = null,
        IAgentRenderer? renderer = null,
        ConsoleKeyReader? keys = null,
        ConsoleAgentRenderer? output = null)
    {
        _spinner = spinner;
        _renderer = renderer;
        _keys = keys;
        _output = output;
    }

    private readonly Channel<PendingApproval> _queue =
        Channel.CreateUnbounded<PendingApproval>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        });

    private record PendingApproval(
        string ToolName,
        string ArgsPreview,
        PlanContent? Plan,
        TaskCompletionSource<bool> Result,
        CancellationTokenRegistration Reg);

    // The structured content of a proposed plan, rendered as styled content blocks
    // (see the unified display system). Replaces the old free-form planMd string.
    public sealed record PlanContent(
        IReadOnlyList<string>? Issues,
        IReadOnlyList<PlanStep>? Steps,
        IReadOnlyList<UserInputNeed>? Placeholders,
        IReadOnlyList<ChosenDefault>? Defaults);

    // Minimal step view the host renders under the plan. Decoupled from the tool's
    // StepMeta so the hook owns the JSON parsing. Destructive drives the red marker.
    public sealed record PlanStep(int Id, string Label, string Cmd, bool Destructive = false);

    // A secret only the user can supply — Flag names the flag (e.g. --admin-password);
    // its value appears as a <placeholder> alongside the flag in the step command.
    public sealed record UserInputNeed(string Flag, string Description);

    // A flag the agent chose/derived for the user. Value is NOT stored — it's read
    // from the matching flag in the plan's step command at render time, so the
    // review line always matches what will actually run.
    public sealed record ChosenDefault(string Flag, string Note);

    // Outcome of one approval prompt. When Approved=false and FeedbackPrompt is
    // set, the user typed free-form text at the y/n prompt — the host treats it
    // as a rejection of the current tool plus the next chat-loop input.
    public sealed record ApprovalOutcome(bool Handled, bool Approved, string? FeedbackPrompt)
    {
        public static readonly ApprovalOutcome NotHandled = new(false, false, null);
        public static readonly ApprovalOutcome Yes = new(true, true, null);
        public static readonly ApprovalOutcome No = new(true, false, null);
        public static ApprovalOutcome Redirect(string feedback) => new(true, false, feedback);
    }

    /// <summary>
    /// Called from the SDK background callback. Returns a task that completes
    /// when the host pumps the next request and the user answers.
    /// </summary>
    public Task<bool> RequestAsync(PermissionRequest req, CancellationToken ct)
    {
        var (toolName, args) = Describe(req);

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reg = ct.Register(() => tcs.TrySetCanceled(ct));

        _queue.Writer.TryWrite(new PendingApproval(toolName, args, Plan: null, tcs, reg));
        return tcs.Task;
    }

    /// <summary>
    /// Approval path for OnPreToolUse rewrites. SDK semantics force the hook to
    /// own approval when it modifies args ("ask" discards modifiedArgs), so the
    /// hook routes through this method instead of OnPermissionRequest.
    /// </summary>
    public Task<bool> RequestRewriteAsync(string toolName, string rewrittenCommand, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reg = ct.Register(() => tcs.TrySetCanceled(ct));

        _queue.Writer.TryWrite(new PendingApproval(toolName, rewrittenCommand ?? string.Empty, Plan: null, tcs, reg));
        return tcs.Task;
    }

    /// <summary>
    /// Renders a plan without prompting for approval — used by one-shot mode,
    /// where the plan is the terminal output. Pauses the spinner and renders
    /// under the renderer lock (same protection PumpOneAsync uses) so the output
    /// doesn't race the spinner.
    /// </summary>
    public void ShowPlan(PlanContent plan)
    {
        _spinner?.Pause();
        try
        {
            Action body = () =>
            {
                Console.WriteLine();
                RenderPlan(plan);
            };
            if (_renderer is not null) _renderer.RunExclusive(body);
            else                       body();
        }
        finally
        {
            _spinner?.Resume();
        }
    }

    /// <summary>
    /// Renders the session's final outcome for submit_response — the single
    /// terminator under the unified-mind model. completed shows the plan content
    /// blocks + a disclaimer, rejected explains the out-of-scope reason, failed
    /// states the failure. Pauses the spinner and renders under the renderer lock.
    /// </summary>
    public void ShowFinalOutcome(
        string status,
        string? message,
        IReadOnlyList<string>? issues,
        IReadOnlyList<PlanStep>? planSteps,
        IReadOnlyList<UserInputNeed>? placeholders,
        IReadOnlyList<ChosenDefault>? defaults,
        bool isInteractive)
    {
        _spinner?.Pause();
        try
        {
            Action body = () =>
            {
                Console.WriteLine();
                RenderFinalOutcome(status, message,
                    new PlanContent(issues, planSteps, placeholders, defaults), isInteractive);
            };
            if (_renderer is not null) _renderer.RunExclusive(body);
            else                       body();
        }
        finally
        {
            _spinner?.Resume();
        }
    }

    private static void RenderFinalOutcome(string status, string? message, PlanContent plan, bool isInteractive)
    {
        if (string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase))
        {
            if (!isInteractive)
            {
                // one-shot: the plan IS the deliverable (the user runs it), so
                // render it as the summary. RenderPlan ends with the disclaimer.
                RenderPlan(plan);
            }
            else
            {
                // interactive: the agent already executed the commands and their
                // output (plus the plan + its disclaimer, shown before approval)
                // is on screen. Just a terse completion marker.
                WriteColor(ConsoleColor.Green, "✓ Done");
            }

            // A completed message carries info NOT already in the plan (e.g. "the
            // storage account was renamed to foo3a7 because the name was taken").
            // The tool description tells the model to leave it empty when it would
            // just repeat the plan.
            if (!string.IsNullOrWhiteSpace(message))
                Console.WriteLine(AgentEventStyle.MaskControlCharacters(message));
        }
        else if (string.Equals(status, "rejected", StringComparison.OrdinalIgnoreCase))
        {
            WriteColor(ConsoleColor.DarkYellow, "✗ Out of scope");
            Console.WriteLine($"  {AgentEventStyle.MaskControlCharacters(ExplainOutOfScope(message))}");
        }
        else
        {
            WriteColor(ConsoleColor.Red, "✗ Couldn't finish");
            if (!string.IsNullOrWhiteSpace(message))
                Console.WriteLine($"  {AgentEventStyle.MaskControlCharacters(message)}");
        }
    }

    internal const string Disclaimer = "AI-generated content may be incorrect";

    internal const string UndeclaredNote = "Added by AI. Please check before running.";

    private static void RenderReviewValues(
        IReadOnlyList<PlanStep>? steps,
        IReadOnlyList<ChosenDefault>? defaults,
        IReadOnlyList<UserInputNeed>? placeholders)
    {
        var lines = BuildReviewLines(steps, defaults, placeholders);
        if (lines.Count == 0) return;

        Console.WriteLine();
        WriteColor(ConsoleColor.DarkYellow, "⚠ Values to review before running:");
        foreach (var line in lines)
            Console.WriteLine($"• {line}");
    }

    // The lines of the "⚠ Values to review before running" block (plan.review), from
    // the least settled value to the most:
    //   1. Placeholders the plan describes. Each line is a placeholder found in a step
    //      command, shown as the command has it, without its flag; the full command is
    //      shown above. A placeholders entry describes the first placeholder not yet
    //      shown that the entry names, or that follows the entry's flag in a step
    //      command ("--flag <x>" or "--flag=<x>"). An entry that matches no placeholder
    //      shows its flag as the command has it.
    //   2. The values the agent chose or derived (defaults), read from the command.
    //   3. Every other placeholder in the commands, with UndeclaredNote.
    // A placeholder counts as shown when it, or a placeholder nested in it, is in the
    // value part of an earlier line; the description or note after it does not count.
    // Placeholders are found with PlaceholderDetector, the same rules that stop a
    // command that still has one. internal for unit testing.
    internal static List<string> BuildReviewLines(
        IReadOnlyList<PlanStep>? steps,
        IReadOnlyList<ChosenDefault>? defaults,
        IReadOnlyList<UserInputNeed>? placeholders)
    {
        var commands = steps?.Select(s => s.Cmd).Where(c => !string.IsNullOrEmpty(c)).ToList() ?? [];
        var tokens = commands.SelectMany(c => PlaceholderDetector.FindAll(c)).Select(m => m.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var lines = new List<string>();
        var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (placeholders is not null)
            foreach (var p in placeholders)
            {
                var name = p.Flag?.Trim() ?? string.Empty;
                if (name.Length == 0) continue;
                var flag = name.StartsWith('-') ? name : "--" + name;
                var token = tokens.FirstOrDefault(t => !IsShown(t)
                    && (string.Equals(t, name, StringComparison.OrdinalIgnoreCase) || Follows(flag, t)));
                string display;
                if (token is not null)
                {
                    display = token;
                }
                else
                {
                    // No placeholder in the commands fits the entry: show its flag as it
                    // appears in the step command, or the bare flag with a <flag-derived>
                    // placeholder when the commands do not have it.
                    var found = FindFlagToken(steps, p.Flag!);
                    display = found.Contains(' ') || found.Contains('<')
                        ? found
                        : $"{found} <{OneLine(found.TrimStart('-'))}>";
                }
                MarkShown(display);
                lines.Add($"{OneLine(display)}: {OneLine(p.Description)}");
            }
        if (defaults is not null)
            foreach (var d in defaults)
            {
                // Show the flag exactly as it appears in the step command — with its
                // real value if it takes one, bare if it's a switch — so the review
                // line matches what runs. The value is never stored on ChosenDefault;
                // it's read from the command here.
                var found = FindFlagToken(steps, d.Flag);
                MarkShown(found);
                var note = string.IsNullOrWhiteSpace(d.Note) ? "" : $": {OneLine(d.Note)}";
                lines.Add($"{OneLine(found)}{note}");
            }
        foreach (var t in tokens)
        {
            if (IsShown(t)) continue;
            MarkShown(t);
            lines.Add($"{OneLine(t)}: {UndeclaredNote}");
        }
        return lines;

        // The step commands have the flag directly followed by the placeholder.
        bool Follows(string flag, string token) =>
            commands.Any(c => c.Contains($"{flag} {token}", StringComparison.OrdinalIgnoreCase)
                || c.Contains($"{flag}={token}", StringComparison.OrdinalIgnoreCase));

        void MarkShown(string displayed)
        {
            foreach (var m in PlaceholderDetector.FindAll(OneLine(displayed)))
                shown.Add(m.Value);
        }

        bool IsShown(string token) =>
            shown.Contains(token) || PlaceholderDetector.FindAll(token).Any(m => shown.Contains(m.Value));
    }

    // Locate a flag in the plan's step commands and return the flag with its value
    // if any: "--location eastus2", "--admin-password <pw>", or a bare "--active"
    // for a switch. The flag is normalized to a leading "--" for matching (a model
    // may list it without dashes), and "--flag=value" is rendered as "--flag value".
    // Falls back to the flag alone if not found. internal for unit testing.
    internal static string FindFlagToken(IReadOnlyList<PlanStep>? steps, string flag)
    {
        if (string.IsNullOrWhiteSpace(flag)) return flag;
        // Normalize to a leading "--" form; this normalized value is used both for
        // matching and for the fallback display when the flag isn't found.
        var needle = flag.StartsWith('-') ? flag : "--" + flag;
        if (steps is not null)
        {
            foreach (var s in steps)
            {
                if (string.IsNullOrEmpty(s.Cmd)) continue;
                // Match the flag as a WHOLE token — the trailing (?![\w-]) stops
                // "--resource" from matching inside "--resource-group". Then an
                // optional value that isn't itself a flag ((?!-) rejects both
                // "--x" and short "-x"). A quoted value ("..." or '...') is taken
                // whole so a value with spaces (e.g. --query "[?a].b c") isn't cut
                // at the first space; otherwise a bare non-space token. Group "val"
                // is absent for a switch.
                var m = Regex.Match(s.Cmd,
                    $@"(?<![^\s]){Regex.Escape(needle)}(?![\w-])(?:[=\s]+(?<val>(?!-)(?:""[^""]*""|'[^']*'|\S+)))?",
                    RegexOptions.IgnoreCase);
                if (m.Success)
                    return m.Groups["val"].Success ? $"{needle} {m.Groups["val"].Value}" : needle;
            }
        }
        return needle; // not found in any step — show the flag alone
    }

    // Collapse newlines/tabs/runs of whitespace to single spaces so a stray
    // multi-line name or description can't break the single-line layout, then
    // show the remaining control characters in caret notation.
    private static string OneLine(string? s) =>
        string.IsNullOrEmpty(s) ? string.Empty : AgentEventStyle.MaskControlCharacters(WhitespaceRun.Replace(s, " ").Trim());

    private static readonly Regex WhitespaceRun = new(@"\s+", RegexOptions.Compiled);

    // Turns an OUT_OF_SCOPE_<code> marker into a human sentence. Unknown codes
    // keep the raw code so the user still sees why the request was declined.
    internal static string ExplainOutOfScope(string? message)
    {
        var code = message;
        if (!string.IsNullOrEmpty(code) &&
            code.StartsWith("OUT_OF_SCOPE_", StringComparison.OrdinalIgnoreCase))
            code = code["OUT_OF_SCOPE_".Length..];

        return code?.ToLowerInvariant() switch
        {
            "harm"     => "This request looks harmful or unsafe, so I won't act on it.",
            "other"    => "This isn't an Azure or terminal task I can help with.",
            null or "" => "This request is outside what I can help with.",
            _          => $"This request is outside what I can help with ({code}).",
        };
    }

    /// <summary>
    /// Stage-1 plan approval. The hook intercepts propose_plan and routes here to
    /// render the plan content blocks and read y/n — same channel + pump +
    /// three-outcome machinery, only the rendered body differs.
    /// </summary>
    public Task<bool> RequestPlanAsync(
        IReadOnlyList<string>? issues,
        IReadOnlyList<PlanStep>? steps,
        IReadOnlyList<UserInputNeed>? placeholders,
        IReadOnlyList<ChosenDefault>? defaults,
        CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reg = ct.Register(() => tcs.TrySetCanceled(ct));

        _queue.Writer.TryWrite(new PendingApproval("propose_plan", string.Empty,
            new PlanContent(issues, steps, placeholders, defaults), tcs, reg));
        return tcs.Task;
    }

    /// <summary>
    /// Maps each <see cref="PermissionRequest"/> subtype to a (label, args)
    /// pair the user can read. The fallback returns <see cref="PermissionRequest.Kind"/>
    /// so when the SDK adds a new subtype we still see a recognizable tool name
    /// in the approval prompt — and know exactly which case to add here.
    /// </summary>
    private static (string ToolName, string Args) Describe(PermissionRequest req) => req switch
    {
        PermissionRequestCustomTool c => (c.ToolName,                              c.Args?.ToString() ?? string.Empty),
        PermissionRequestShell s      => ("shell",                                 s.FullCommandText ?? string.Empty),
        PermissionRequestRead r       => ("read",                                  r.Path ?? string.Empty),
        PermissionRequestWrite w      => ("write",                                 w.FileName ?? string.Empty),
        PermissionRequestUrl u        => ("web",                                   u.Url ?? string.Empty),
        PermissionRequestMcp m        => ($"mcp:{m.ServerName}/{m.ToolName}",      m.Args?.ToString() ?? string.Empty),
        PermissionRequestMemory mem   => ($"memory:{mem.Action}",                  $"{mem.Subject}: {mem.Fact}"),
        PermissionRequestHook h       => ($"hook:{h.ToolName}",                    h.ToolArgs?.ToString() ?? string.Empty),
        _                              => (req.Kind ?? "tool",                     string.Empty),
    };

    /// <summary>Completes with true when a request is waiting to be pumped.</summary>
    public Task<bool> WaitForRequestAsync(CancellationToken ct) =>
        _queue.Reader.WaitToReadAsync(ct).AsTask();

    /// <summary>Denies every queued request without prompting.</summary>
    public void DenyPending()
    {
        while (_queue.Reader.TryRead(out var pending))
        {
            pending.Reg.Dispose();
            pending.Result.TrySetResult(false);
        }
    }

    /// <summary>
    /// Consumes one pending request on the calling thread, writes the prompt and
    /// reads the answer. Only the host loop calls this, so the answer is read by the
    /// single stdin owner.
    /// </summary>
    /// <returns>
    /// <see cref="ApprovalOutcome.NotHandled"/> on cancellation or when the request
    /// was already cancelled; otherwise Yes / No / Redirect. The SDK tool call is
    /// settled (true only for Yes) before this method returns.
    /// </returns>
    /// <param name="turnEnded">A task that completes when the turn ends; an answer read after that is denied.</param>
    public async Task<ApprovalOutcome> PumpOneAsync(CancellationToken ct, Task? turnEnded = null)
    {
        PendingApproval pending;
        try
        {
            pending = await _queue.Reader.ReadAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ApprovalOutcome.NotHandled;
        }

        if (pending.Result.Task.IsCompleted)
        {
            pending.Reg.Dispose();
            return ApprovalOutcome.NotHandled;
        }

        var prompt = pending.Plan is not null
            ? "   approve plan? [y]es / [n]o, tell me what to do differently: "
            : "   [y]es / [n]o, tell me what to do differently: ";

        _spinner?.Pause();
        LineRead answer;
        try
        {
            var opened = false;
            Action body = () =>
            {
                // A request cancelled while waiting for the renderer is not shown.
                if (pending.Result.Task.IsCompleted || ct.IsCancellationRequested)
                    return;
                opened = true;
                Console.WriteLine();
                if (pending.Plan is not null)
                {
                    RenderPlan(pending.Plan);
                }
                else
                {
                    WriteColor(ConsoleColor.DarkYellow, $"⚠ Approve '{pending.ToolName}'?");
                    WriteArgs(pending.ArgsPreview);
                }
                if (_keys is null)
                    Console.Write(prompt);
            };
            if (_renderer is not null) _renderer.RunExclusive(body);
            else                       body();

            // The request may also end while the header renders; then no read opens.
            if (!opened || pending.Result.Task.IsCompleted || ct.IsCancellationRequested)
            {
                pending.Result.TrySetResult(false);
                return ApprovalOutcome.NotHandled;
            }

            answer = await ReadAnswerAsync(prompt, pending.Result.Task, ct).ConfigureAwait(false);
            // A read that completes after the request ended or the turn ended answers nothing.
            if (pending.Result.Task.IsCompleted || ct.IsCancellationRequested || turnEnded?.IsCompleted == true)
            {
                pending.Result.TrySetResult(false);
                return ApprovalOutcome.NotHandled;
            }
        }
        catch (OperationCanceledException)
        {
            pending.Result.TrySetResult(false);
            return ApprovalOutcome.NotHandled;
        }
        finally
        {
            _spinner?.Resume();
            pending.Reg.Dispose();
        }

        return Settle(pending.Result, answer);
    }

    private async Task<LineRead> ReadAnswerAsync(string prompt, Task requestDone, CancellationToken ct)
    {
        if (_keys is null)
        {
            var line = Console.ReadLine();
            return line is null
                ? new LineRead(LineReadKind.EndOfInput)
                : new LineRead(LineReadKind.Submitted, line);
        }

        var editor = new LineEditor();
        var output = Console.Out;
        Action<Action> exclusive = _renderer is null ? draw => draw() : _renderer.RunExclusive;
        _output?.SetInputLine(() => editor.Erase(output), () =>
        {
            editor.Detach();
            editor.Render(output, prompt);
        });
        // Ends the line and unregisters the redraw in one renderer lock, so renderer
        // output never redraws a closed approval.
        Action finish = () =>
        {
            editor.Finish(output, prompt);
            _output?.SetInputLine(null, null);
        };
        // The read stops when the request ends (the turn finished) or ct fires.
        // readCts is cancelled only here, before it is disposed.
        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            var read = ReadKeysAsync(editor, prompt, output, exclusive, finish, readCts.Token);
            await Task.WhenAny(read, requestDone).ConfigureAwait(false);
            if (!read.IsCompleted)
                readCts.Cancel();
            LineRead answer;
            try
            {
                answer = await read.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The turn ended while the approval was open: close its line.
                exclusive(finish);
                throw;
            }
            return answer;
        }
        finally
        {
            _output?.SetInputLine(null, null);
        }
    }

    // Reads one line key by key. Each batch of queued keys is taken, applied and
    // redrawn under the renderer lock, so a renderer redraw never sees a half-applied
    // edit.
    private async Task<LineRead> ReadKeysAsync(
        LineEditor editor, string prompt, TextWriter output, Action<Action> exclusive, Action finish,
        CancellationToken ct)
    {
        var keys = _keys!;
        exclusive(() => editor.Render(output, prompt));
        while (true)
        {
            if (!await keys.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                exclusive(finish);
                return new LineRead(LineReadKind.EndOfInput);
            }

            LineRead? done = null;
            exclusive(() =>
            {
                while (keys.TryRead(out var key))
                {
                    // A long paste arrives as one batch; stop at the next key once ct is cancelled.
                    if (ct.IsCancellationRequested)
                        return;
                    switch (editor.Apply(key))
                    {
                        case LineEditResult.Submit:
                            finish();
                            done = new LineRead(LineReadKind.Submitted, editor.Text);
                            return;
                        case LineEditResult.EndOfInput:
                            finish();
                            done = new LineRead(LineReadKind.EndOfInput);
                            return;
                    }
                }
                editor.Render(output, prompt);
            });
            if (done is { } result)
                return result;
            ct.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// Maps an answer to an outcome: y/yes approves; n/no/empty and end of input
    /// deny; any other text denies and is returned as feedback for the next turn.
    /// </summary>
    internal static ApprovalOutcome Settle(TaskCompletionSource<bool> result, LineRead answer)
    {
        if (answer.Kind == LineReadKind.EndOfInput)
        {
            result.TrySetResult(false);
            return ApprovalOutcome.No;
        }

        var trimmed = answer.Text.Trim();
        if (trimmed.Equals("y", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("yes", StringComparison.OrdinalIgnoreCase))
        {
            result.TrySetResult(true);
            return ApprovalOutcome.Yes;
        }

        result.TrySetResult(false);
        if (trimmed.Length == 0 ||
            trimmed.Equals("n", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("no", StringComparison.OrdinalIgnoreCase))
            return ApprovalOutcome.No;

        return ApprovalOutcome.Redirect(trimmed);
    }

    // Stage-1 plan rendering: the markdown narrative, then the structured steps
    // as a labeled command list (decision 8 — "Options to fix" style). The
    // numbered [N] select / [esc] cancel affordance is v2; PP approval is the
    // binary y/n prompted by the caller after this renders.
    // REVIEW: raw markdown in a non-UTF-8 PowerShell host may show mojibake for
    // any non-ASCII the model emits — verify in e2e; prompts steer toward ASCII.
    // Stage-1 plan rendering for the inline console. The model writes planMd as
    // markdown, but the inline console can't render it — so we strip markdown to
    // readable plain text (headings become spaced lines, **bold**/`code` lose
    // their markers). A TUI front-end would render the markdown directly instead.
    // Renders the plan as styled content blocks (the unified display system).
    // Color is minimal & theme-safe: only Red (danger) and DarkYellow (warning)
    // are explicit; everything else uses the terminal's default foreground so it
    // stays readable on light AND dark themes (white-family colors would vanish on
    // a light background). Headings are distinguished by structure, not color.
    private static void RenderPlan(PlanContent plan)
    {
        Console.WriteLine("AI help");
        Console.WriteLine("───────");

        if (plan.Issues is { Count: > 0 })
        {
            // No blank line between the "AI help" header and "What went wrong:" (wzl).
            Console.WriteLine("What went wrong:");
            foreach (var issue in plan.Issues)
                Console.WriteLine($"• {OneLine(issue)}");
        }

        if (plan.Steps is { Count: > 0 })
        {
            Console.WriteLine();
            // Singular when there's one step, plural for two or more (wzl).
            Console.WriteLine(plan.Steps.Count == 1 ? "Next action:" : "Next actions:");
            var first = true;
            foreach (var step in plan.Steps)
            {
                if (!first) Console.WriteLine();   // blank line between actions
                first = false;
                if (step.Destructive)
                    WriteColor(ConsoleColor.Red, $"⚠ {step.Id}. {OneLine(step.Label)}");
                else
                    Console.WriteLine($"{step.Id}. {OneLine(step.Label)}");
                if (!string.IsNullOrWhiteSpace(step.Cmd))
                    Console.WriteLine($"└─ {OneLine(step.Cmd)}");
            }
        }

        RenderReviewValues(plan.Steps, plan.Defaults, plan.Placeholders);
        // Blank line between the review-values block and the disclaimer, then the
        // disclaimer as the last line of every rendered plan — so it travels with
        // the plan wherever it's shown (one-shot at submit, interactive before
        // approval) via this single path.
        Console.WriteLine();
        Console.WriteLine(Disclaimer);
        Console.WriteLine();
    }

    // Soft-wrap long args across terminal width. Never truncates — the user
    // needs to see the FULL command (passwords, unusual flags hide at the
    // tail). Wraps at whitespace so a whitespace-delimited token isn't cut
    // mid-word; a single token longer than the line is hard-split as a last
    // resort. Note: this is not shell-quote-aware — spaces inside a quoted
    // value (e.g. --query "foo bar") are still treated as wrap points, since
    // faithfully parsing quotes/escapes across bash+powershell isn't worth it
    // for a display-only wrap. Continuation lines align under the first arg.
    private const string ArgsLabel    = "   args: ";
    private const string ArgsContinue = "         ";
    private static void WriteArgs(string args)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            Console.WriteLine(ArgsLabel);
            return;
        }
        int width = TryGetWindowWidth();
        int budget = Math.Max(20, width - ArgsLabel.Length);
        bool first = true;
        foreach (var line in WrapAtWhitespace(AgentEventStyle.MaskControlCharacters(args), budget))
        {
            Console.Write(first ? ArgsLabel : ArgsContinue);
            Console.WriteLine(line);
            first = false;
        }
    }

    // Greedy word-wrap: packs whitespace-delimited tokens onto lines up to
    // budget, breaking a token across lines only when it alone exceeds budget.
    private static IEnumerable<string> WrapAtWhitespace(string text, int budget)
    {
        var line = new System.Text.StringBuilder();
        foreach (var token in SplitKeepingWidth(text, budget))
        {
            if (line.Length == 0)
            {
                line.Append(token);
            }
            else if (line.Length + 1 + token.Length <= budget)
            {
                line.Append(' ').Append(token);
            }
            else
            {
                yield return line.ToString();
                line.Clear();
                line.Append(token);
            }
        }
        if (line.Length > 0)
            yield return line.ToString();
    }

    // Splits on whitespace; any token longer than budget is chunked so the
    // greedy packer above never receives a token it can't place.
    private static IEnumerable<string> SplitKeepingWidth(string text, int budget)
    {
        foreach (var token in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length <= budget)
            {
                yield return token;
                continue;
            }
            for (int i = 0; i < token.Length; i += budget)
                yield return token.Substring(i, Math.Min(budget, token.Length - i));
        }
    }

    private static int TryGetWindowWidth()
    {
        try
        {
            int w = Console.WindowWidth;
            return w > 0 ? w : 120;
        }
        catch
        {
            return 120; // redirected stdout / non-TTY
        }
    }

    // Color is for interactive terminals only. In CI / a pipe / redirected I/O we
    // emit plain text so escape codes don't pollute logs.
    private static readonly bool s_useColor = ConsoleEnvironment.IsInteractive;

    private static void WriteColor(ConsoleColor color, string text)
    {
        if (!s_useColor) { Console.WriteLine(text); return; }
        var prev = Console.ForegroundColor;
        try
        {
            Console.ForegroundColor = color;
            Console.WriteLine(text);
        }
        finally
        {
            Console.ForegroundColor = prev;
        }
    }

    private static void WriteColorInline(ConsoleColor color, string text)
    {
        if (!s_useColor) { Console.Write(text); return; }
        var prev = Console.ForegroundColor;
        try
        {
            Console.ForegroundColor = color;
            Console.Write(text);
        }
        finally
        {
            Console.ForegroundColor = prev;
        }
    }
}

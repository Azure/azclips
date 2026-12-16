using System.Threading.Channels;

namespace Core.Agent.Hosting;

/// <summary>Source of raw key presses for <see cref="ConsoleKeyReader"/>.</summary>
public interface IConsoleKeySource
{
    /// <summary>Puts the terminal into key mode (Ctrl+C delivered as a key).</summary>
    void EnterKeyMode();

    /// <summary>Blocks until the next key; null when input has ended.</summary>
    ConsoleKeyInfo? ReadKey();

    /// <summary>Restores the terminal mode saved by <see cref="EnterKeyMode"/>.</summary>
    void RestoreMode();
}

/// <summary>How a line read ended.</summary>
public enum LineReadKind
{
    Submitted,
    EndOfInput,
}

public readonly record struct LineRead(LineReadKind Kind, string Text = "");

/// <summary>
/// The only reader of stdin on a real console. A dedicated thread reads keys. Ctrl+C
/// calls the quit callback at once and is not queued; every other key is queued, and
/// the host loop dispatches it to the active view (thinking, <c>&gt; </c> input, or
/// approval). Waiting for a key never removes it from the queue.
/// </summary>
public sealed class ConsoleKeyReader : IDisposable
{
    private readonly IConsoleKeySource _source;
    private readonly Action _onCtrlC;
    private readonly Channel<ConsoleKeyInfo> _keys =
        Channel.CreateUnbounded<ConsoleKeyInfo>(new UnboundedChannelOptions { SingleWriter = true });
    private int _started;
    private int _disposed;

    public ConsoleKeyReader(IConsoleKeySource source, Action onCtrlC)
    {
        _source = source;
        _onCtrlC = onCtrlC;
    }

    /// <summary>
    /// True when keys can be read from the terminal: stdin is not redirected and
    /// <see cref="Console.SetIn"/> has not replaced the reader captured at startup.
    /// Otherwise input is read line by line from <see cref="Console.In"/>.
    /// </summary>
    public static bool UsesKeyInput(bool inputRedirected, TextReader current, TextReader standardIn) =>
        !inputRedirected && ReferenceEquals(current, standardIn);

    /// <summary>Ctrl+C, but not Ctrl+Alt+C: Ctrl+Alt is AltGr and types text.</summary>
    public static bool IsCtrlC(ConsoleKeyInfo key) =>
        (key.Key == ConsoleKey.C
            && (key.Modifiers & (ConsoleModifiers.Control | ConsoleModifiers.Alt)) == ConsoleModifiers.Control)
        || (key.KeyChar == '\x03' && (key.Modifiers & ConsoleModifiers.Alt) == 0);

    public static bool IsEscape(ConsoleKeyInfo key) => key.Key == ConsoleKey.Escape;

    /// <summary>Enters key mode and starts the reading thread.</summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0) return;
        _source.EnterKeyMode();
        var thread = new Thread(ReadLoop) { IsBackground = true, Name = "ConsoleKeyReader" };
        thread.Start();
    }

    private void ReadLoop()
    {
        try
        {
            while (Volatile.Read(ref _disposed) == 0)
            {
                var key = _source.ReadKey();
                if (key is null) break;
                if (IsCtrlC(key.Value))
                    _onCtrlC();
                else
                    _keys.Writer.TryWrite(key.Value);
            }
        }
        catch (InvalidOperationException) { }
        catch (IOException) { }
        _keys.Writer.TryComplete();
    }

    /// <summary>Completes when a key is queued; false when input has ended.</summary>
    public ValueTask<bool> WaitToReadAsync(CancellationToken ct) => _keys.Reader.WaitToReadAsync(ct);

    public bool TryRead(out ConsoleKeyInfo key) => _keys.Reader.TryRead(out key);

    /// <summary>Number of keys queued now.</summary>
    public int QueuedCount => _keys.Reader.Count;

    /// <summary>
    /// Reads one line through <paramref name="editor"/>. Every queued key is applied
    /// before the line is redrawn, so a paste redraws once.
    /// </summary>
    public async Task<LineRead> ReadLineAsync(
        LineEditor editor, string prompt, TextWriter output, CancellationToken ct,
        Action<Action>? exclusive = null)
    {
        void Draw(Action draw)
        {
            if (exclusive is null) draw();
            else exclusive(draw);
        }

        Draw(() => editor.Render(output, prompt));
        try
        {
            return await ReadKeysAsync(editor, prompt, output, Draw, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Ctrl+C: end the line so later output starts on its own row.
            try { Draw(() => editor.Finish(output, prompt)); }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            throw;
        }
    }

    private async Task<LineRead> ReadKeysAsync(
        LineEditor editor, string prompt, TextWriter output, Action<Action> draw, CancellationToken ct)
    {
        while (true)
        {
            if (!await _keys.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                draw(() => editor.Finish(output, prompt));
                return new LineRead(LineReadKind.EndOfInput);
            }

            while (_keys.Reader.TryRead(out var key))
            {
                // A long paste arrives as one batch; Ctrl+C cancels ct and ends it at the next key.
                ct.ThrowIfCancellationRequested();
                switch (editor.Apply(key))
                {
                    case LineEditResult.Submit:
                        draw(() => editor.Finish(output, prompt));
                        return new LineRead(LineReadKind.Submitted, editor.Text);
                    case LineEditResult.EndOfInput:
                        draw(() => editor.Finish(output, prompt));
                        return new LineRead(LineReadKind.EndOfInput);
                }
            }

            draw(() => editor.Render(output, prompt));
        }
    }

    /// <summary>Restores the terminal mode. The reading thread is a background thread.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (Volatile.Read(ref _started) != 0)
            _source.RestoreMode();
    }
}

/// <summary>Reads keys from the real console with Ctrl+C delivered as a key.</summary>
public sealed class SystemConsoleKeySource : IConsoleKeySource
{
    private readonly Func<bool> _getTreatControlC;
    private readonly Action<bool> _setTreatControlC;
    private bool _previousTreatControlCAsInput;

    public SystemConsoleKeySource()
        : this(() => Console.TreatControlCAsInput, value => Console.TreatControlCAsInput = value)
    {
    }

    internal SystemConsoleKeySource(Func<bool> getTreatControlC, Action<bool> setTreatControlC)
    {
        _getTreatControlC = getTreatControlC;
        _setTreatControlC = setTreatControlC;
    }

    public void EnterKeyMode()
    {
        _previousTreatControlCAsInput = _getTreatControlC();
        _setTreatControlC(true);
    }

    public ConsoleKeyInfo? ReadKey() => Console.ReadKey(intercept: true);

    public void RestoreMode()
    {
        try { _setTreatControlC(_previousTreatControlCAsInput); } catch (IOException) { }
        try { Console.CursorVisible = true; } catch (IOException) { } catch (PlatformNotSupportedException) { }
    }
}

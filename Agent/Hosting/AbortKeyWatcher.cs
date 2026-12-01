namespace Core.Agent.Hosting;

/// <summary>
/// Key handling for the thinking view: while a turn runs, Esc interrupts the turn and
/// every other key is discarded so it does not land in the next prompt. Ctrl+C never
/// reaches this view; <see cref="ConsoleKeyReader"/> quits on it directly.
/// Keys come from <see cref="ConsoleKeyReader"/>; this type never reads stdin.
/// </summary>
public static class AbortKeyWatcher
{
    /// <summary>
    /// Takes the keys queued now. Returns true at the first Esc; keys queued after it
    /// stay for the next view.
    /// </summary>
    public static bool TakeTurnKeys(ConsoleKeyReader keys)
    {
        for (var remaining = keys.QueuedCount; remaining > 0 && keys.TryRead(out var key); remaining--)
        {
            if (ConsoleKeyReader.IsEscape(key))
                return true;
        }
        return false;
    }

}

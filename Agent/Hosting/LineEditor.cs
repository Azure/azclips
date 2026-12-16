namespace Core.Agent.Hosting;

/// <summary>Result of applying one key to a <see cref="LineEditor"/>.</summary>
public enum LineEditResult
{
    /// <summary>The key edited the line or was ignored; keep reading.</summary>
    Continue,
    /// <summary>Enter: the line is complete.</summary>
    Submit,
    /// <summary>Ctrl+D on an empty line, or Enter on a line holding only ^Z (Windows): end of input.</summary>
    EndOfInput,
}

/// <summary>
/// Single-line editor shared by the <c>&gt; </c> prompt and the approval prompt.
/// It accepts printable ASCII characters, one terminal column each, and moves with
/// Left, Right, Home and End. The redraw lays the line out over as many rows as the
/// terminal width needs. Rendering uses carriage return and ANSI escapes only; it
/// never reads the cursor position.
/// </summary>
public sealed class LineEditor
{
    private const int DefaultWidth = 80;
    private const string CtrlZMark = "^Z";
    private readonly System.Text.StringBuilder _text = new();
    private readonly Func<int> _terminalWidth;
    private readonly bool _ctrlZEndsInput;
    private int _cursor;
    // Row of the terminal cursor, relative to the first row of the last render.
    private int _cursorRow;

    /// <param name="terminalWidth">Columns per terminal row; defaults to the console buffer width.</param>
    /// <param name="ctrlZEndsInput">Whether Ctrl+Z then Enter ends input; defaults to true on Windows.</param>
    public LineEditor(Func<int>? terminalWidth = null, bool? ctrlZEndsInput = null)
    {
        _terminalWidth = terminalWidth ?? ConsoleWidth;
        _ctrlZEndsInput = ctrlZEndsInput ?? OperatingSystem.IsWindows();
    }

    public string Text => _text.ToString();
    public int Cursor => _cursor;
    public bool IsEmpty => _text.Length == 0;

    /// <summary>Empties the line. The next render redraws over the rows already drawn.</summary>
    public void Clear()
    {
        _text.Clear();
        _cursor = 0;
    }

    public LineEditResult Apply(ConsoleKeyInfo key)
    {
        var alt = (key.Modifiers & ConsoleModifiers.Alt) != 0;
        var ctrl = (key.Modifiers & ConsoleModifiers.Control) != 0;
        // Alt chords are shortcuts, not text. Ctrl+Alt is AltGr and types characters.
        if (alt && !ctrl)
            return LineEditResult.Continue;
        var control = ctrl && !alt;
        // Ctrl+D on an empty line ends input.
        if ((control && key.Key == ConsoleKey.D) || (!alt && key.KeyChar == '\x04'))
            return IsEmpty ? LineEditResult.EndOfInput : LineEditResult.Continue;
        if ((control && key.Key == ConsoleKey.Z) || (!alt && key.KeyChar == '\x1a'))
        {
            // On Windows, as in cmd and .NET Console.ReadLine, Ctrl+Z shows ^Z and a line
            // that starts with it ends input on Enter. Elsewhere Ctrl+Z does nothing.
            if (_ctrlZEndsInput && IsEmpty)
            {
                _text.Append(CtrlZMark);
                _cursor = _text.Length;
            }
            return LineEditResult.Continue;
        }

        switch (key.Key)
        {
            case ConsoleKey.Enter:
                return _text.ToString() == CtrlZMark ? LineEditResult.EndOfInput : LineEditResult.Submit;
            case ConsoleKey.Backspace:
                if (_cursor > 0)
                    _text.Remove(--_cursor, 1);
                return LineEditResult.Continue;
            case ConsoleKey.Delete:
                if (_cursor < _text.Length)
                    _text.Remove(_cursor, 1);
                return LineEditResult.Continue;
            case ConsoleKey.LeftArrow:
                if (_cursor > 0) _cursor--;
                return LineEditResult.Continue;
            case ConsoleKey.RightArrow:
                if (_cursor < _text.Length) _cursor++;
                return LineEditResult.Continue;
            case ConsoleKey.Home:
                _cursor = 0;
                return LineEditResult.Continue;
            case ConsoleKey.End:
                _cursor = _text.Length;
                return LineEditResult.Continue;
        }

        // Only printable ASCII is text; other characters are ignored.
        var ch = key.KeyChar;
        if (ch is < ' ' or > '~')
            return LineEditResult.Continue;
        _text.Insert(_cursor++, ch);
        return LineEditResult.Continue;
    }

    /// <summary>
    /// Redraws <paramref name="prompt"/> and the line from the first row of the
    /// previous render, clears whatever that render left below, and moves the
    /// cursor to the edit position.
    /// </summary>
    public void Render(TextWriter output, string prompt)
    {
        Erase(output);
        var width = Math.Max(1, _terminalWidth());
        var text = Text;
        output.Write(prompt);
        output.Write(text);
        var (endRow, endCol) = Layout(prompt.Length + text.Length, width);
        if (endCol == 0 && endRow > 0)
            // The last row is full; move to the next row so the position is known.
            output.Write("\r\n");
        var (row, col) = Layout(prompt.Length + _cursor, width);
        if (endRow > row)
            output.Write($"\x1b[{endRow - row}A");
        output.Write('\r');
        if (col > 0)
            output.Write($"\x1b[{col}C");
        _cursorRow = row;
        output.Flush();
    }

    /// <summary>Moves to the first row of the previous render and clears it and every row below.</summary>
    public void Erase(TextWriter output)
    {
        if (_cursorRow > 0)
            output.Write($"\x1b[{_cursorRow}A");
        output.Write("\r\x1b[J");
        _cursorRow = 0;
    }

    /// <summary>
    /// Redraws with the cursor at the end of the line and ends the row. The next
    /// render starts on a new row.
    /// </summary>
    public void Finish(TextWriter output, string prompt)
    {
        _cursor = _text.Length;
        Render(output, prompt);
        output.WriteLine();
        _cursorRow = 0;
        output.Flush();
    }

    /// <summary>Forgets the rows of the previous render, so the next render starts on the current row.</summary>
    public void Detach() => _cursorRow = 0;

    // Row and column after writing that many one-column characters from column 0 of row 0.
    private static (int Row, int Col) Layout(int columns, int width) => (columns / width, columns % width);

    private static int ConsoleWidth()
    {
        try
        {
            var width = Console.BufferWidth;
            return width > 0 ? width : DefaultWidth;
        }
        catch (IOException) { return DefaultWidth; }
        catch (PlatformNotSupportedException) { return DefaultWidth; }
    }
}

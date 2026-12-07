using Core.Agent.Hosting;
using Xunit;

namespace Core.Agent.Tests;

public class LineEditorTests
{
    private static LineEditor Typed(string text)
    {
        var editor = new LineEditor();
        foreach (var ch in text) editor.Apply(Keys.Char(ch));
        return editor;
    }

    [Fact]
    public void Backspace_RemovesTheCharacterBeforeTheCursor()
    {
        var editor = Typed("abc");
        editor.Apply(Keys.Left);
        editor.Apply(Keys.Backspace);
        Assert.Equal("ac", editor.Text);
        Assert.Equal(1, editor.Cursor);
    }

    [Fact]
    public void Delete_RemovesTheCharacterAtTheCursor()
    {
        var editor = Typed("abc");
        editor.Apply(Keys.Home);
        editor.Apply(new ConsoleKeyInfo('\0', ConsoleKey.Delete, false, false, false));
        Assert.Equal("bc", editor.Text);
        Assert.Equal(0, editor.Cursor);
    }

    [Theory]
    [InlineData('中')]
    [InlineData('é')]
    [InlineData('	')]
    [InlineData('')]
    public void NonAsciiOrControlCharacters_AreIgnored(char ch)
    {
        var editor = Typed("a");
        Assert.Equal(LineEditResult.Continue, editor.Apply(new ConsoleKeyInfo(ch, default, false, false, false)));
        Assert.Equal("a", editor.Text);
    }

    [Fact]
    public void Backspace_RedrawsTheLineWithoutTheRemovedChar()
    {
        var editor = Typed("abc");
        editor.Apply(Keys.Backspace);
        var output = new StringWriter();
        editor.Render(output, "> ");
        Assert.Equal("\r\x1b[J> ab\r\x1b[4C", output.ToString());
    }

    [Fact]
    public void LeftRight_MoveTheInsertionPoint()
    {
        var editor = Typed("ac");
        editor.Apply(Keys.Left);
        editor.Apply(Keys.Char('b'));
        Assert.Equal("abc", editor.Text);
        editor.Apply(Keys.Left);
        editor.Apply(Keys.Right);
        editor.Apply(Keys.Char('X'));
        Assert.Equal("abXc", editor.Text);
    }

    [Fact]
    public void HomeEnd_JumpToTheEdges()
    {
        var editor = Typed("bc");
        editor.Apply(Keys.Home);
        editor.Apply(Keys.Char('a'));
        editor.Apply(Keys.End);
        editor.Apply(Keys.Char('d'));
        Assert.Equal("abcd", editor.Text);
    }

    [Fact]
    public void CtrlD_OnEmptyLine_IsEndOfInput_OtherwiseIgnored()
    {
        Assert.Equal(LineEditResult.EndOfInput, new LineEditor().Apply(Keys.CtrlD));
        var editor = Typed("a");
        Assert.Equal(LineEditResult.Continue, editor.Apply(Keys.CtrlD));
        Assert.Equal("a", editor.Text);
    }

    [Fact]
    public void CtrlZ_WhereItEndsInput_ShowsCaretZ_AndEnterEndsInput()
    {
        var editor = new LineEditor(() => 80, ctrlZEndsInput: true);
        Assert.Equal(LineEditResult.Continue, editor.Apply(Keys.CtrlZ));
        Assert.Equal("^Z", editor.Text);
        Assert.Equal(LineEditResult.EndOfInput, editor.Apply(Keys.Enter));
    }

    [Fact]
    public void CtrlZ_FollowedByText_IsSubmittedAsText()
    {
        var editor = new LineEditor(() => 80, ctrlZEndsInput: true);
        editor.Apply(Keys.CtrlZ);
        editor.Apply(Keys.Char('x'));
        Assert.Equal(LineEditResult.Submit, editor.Apply(Keys.Enter));
        Assert.Equal("^Zx", editor.Text);
    }

    [Fact]
    public void CtrlZ_RemovedWithBackspace_LeavesAnEmptyLine()
    {
        var editor = new LineEditor(() => 80, ctrlZEndsInput: true);
        editor.Apply(Keys.CtrlZ);
        editor.Apply(Keys.Backspace);
        editor.Apply(Keys.Backspace);
        Assert.True(editor.IsEmpty);
        Assert.Equal(LineEditResult.Continue, editor.Apply(Keys.CtrlZ));
        Assert.Equal("^Z", editor.Text);
    }

    [Fact]
    public void CtrlZ_OnANonEmptyLine_IsIgnored()
    {
        var editor = new LineEditor(() => 80, ctrlZEndsInput: true);
        editor.Apply(Keys.Char('a'));
        Assert.Equal(LineEditResult.Continue, editor.Apply(Keys.CtrlZ));
        Assert.Equal("a", editor.Text);
    }

    [Fact]
    public void CtrlZ_WhereItDoesNotEndInput_IsIgnored()
    {
        var editor = new LineEditor(() => 80, ctrlZEndsInput: false);
        Assert.Equal(LineEditResult.Continue, editor.Apply(Keys.CtrlZ));
        Assert.True(editor.IsEmpty);
        Assert.Equal(LineEditResult.Submit, editor.Apply(Keys.Enter));
    }

    [Fact]
    public void Enter_Submits()
    {
        Assert.Equal(LineEditResult.Submit, Typed("y").Apply(Keys.Enter));
    }

    private static void TypeChars(LineEditor editor, string text)
    {
        foreach (var ch in text) editor.Apply(Keys.Char(ch));
    }

    [Fact]
    public void AltChords_AreIgnored()
    {
        var editor = Typed("a");
        Assert.Equal(LineEditResult.Continue, editor.Apply(new ConsoleKeyInfo('b', ConsoleKey.B, false, true, false)));
        editor.Apply(new ConsoleKeyInfo('f', ConsoleKey.F, false, true, false));
        Assert.Equal("a", editor.Text);
        // Ctrl+Alt (AltGr) still types.
        editor.Apply(new ConsoleKeyInfo('@', ConsoleKey.Q, false, true, true));
        Assert.Equal("a@", editor.Text);
    }

    [Fact]
    public void WrappedDraft_RedrawMovesUpToTheFirstRowAndClearsBelow()
    {
        var editor = new LineEditor(() => 10);
        TypeChars(editor, "abcdefghijkl");
        var first = new StringWriter();
        editor.Render(first, "> ");
        // "> abcdefghijkl" is 14 columns: two rows, cursor on row 1 column 4.
        Assert.Equal("\r\x1b[J> abcdefghijkl\r\x1b[4C", first.ToString());

        editor.Apply(Keys.Backspace);
        var second = new StringWriter();
        editor.Render(second, "> ");
        Assert.StartsWith("\x1b[1A\r\x1b[J> ", second.ToString());
    }

    [Fact]
    public void WrappedDraft_CursorBeforeTheWrap_MovesUpFromTheEnd()
    {
        var editor = new LineEditor(() => 10);
        TypeChars(editor, "abcdefghijkl");
        editor.Apply(Keys.Home);
        var output = new StringWriter();
        editor.Render(output, "> ");
        Assert.EndsWith("\x1b[1A\r\x1b[2C", output.ToString());
        var next = new StringWriter();
        editor.Render(next, "> ");
        Assert.StartsWith("\r\x1b[J", next.ToString());
    }

    [Fact]
    public void ClearedWrappedDraft_IsErasedFromItsFirstRow()
    {
        var editor = new LineEditor(() => 10);
        TypeChars(editor, "abcdefghijklmnopqrst");
        editor.Render(new StringWriter(), "> ");
        editor.Clear();
        var output = new StringWriter();
        editor.Render(output, "> ");
        Assert.Equal("\x1b[2A\r\x1b[J> \r\x1b[2C", output.ToString());
    }

    [Theory]
    [InlineData('\x04', ConsoleKey.D)]
    [InlineData('\x1a', ConsoleKey.Z)]
    public void AltGrControlEof_IsNotEof(char ch, ConsoleKey key)
    {
        Assert.Equal(LineEditResult.Continue, new LineEditor().Apply(new ConsoleKeyInfo(ch, key, false, true, true)));
    }
}

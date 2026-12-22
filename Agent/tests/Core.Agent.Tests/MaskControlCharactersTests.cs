using Core.Agent.Hosting;
using Xunit;

namespace Core.Agent.Tests;

/// <summary>
/// Unit tests for <see cref="AgentEventStyle.MaskControlCharacters"/>, which shows
/// control characters in caret notation before model or tool text reaches the terminal.
/// </summary>
public class MaskControlCharactersTests
{
    [Theory]
    [InlineData("a\u007fb", "a^?b")]
    [InlineData("a\u009bb", "aM-^[b")]
    [InlineData("a\rb", "a^Mb")]
    [InlineData("a\tb\nc", "a\tb\nc")]
    public void Shows_control_characters_in_caret_notation_except_tab_and_newline(string text, string expected) =>
        Assert.Equal(expected, AgentEventStyle.MaskControlCharacters(text));
}

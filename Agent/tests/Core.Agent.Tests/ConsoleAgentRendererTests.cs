using System.Text.Json;
using Core.Agent.Hosting;
using Spectre.Console;
using Xunit;

namespace Core.Agent.Tests;

[Collection("Console")]
public class ConsoleAgentRendererTests
{
    [Fact]
    public void SpinnerFramesAndStop_WriteNothing_WhenStdoutIsRedirected()
    {
        var prevOut = Console.Out;
        var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            Assert.True(Console.IsOutputRedirected);
            var renderer = new ConsoleAgentRenderer(quiet: true);

            renderer.OnSpinnerFrame("⠋", "Analyzing error root cause using AI");
            renderer.OnSpinnerFrame("⠙", "Analyzing error root cause using AI");
            renderer.OnSpinnerStop();

            Assert.Equal(string.Empty, writer.ToString());
        }
        finally
        {
            Console.SetOut(prevOut);
        }
    }

    [Fact]
    public void StreamedText_ShowsControlCharactersInCaretNotation()
    {
        var output = Render(renderer => renderer.OnText("az group list\u001b[8m; echo hidden\u007f"));

        Assert.Equal("az group list^[[8m; echo hidden^?", output);
    }

    [Fact]
    public void ToolStartArgs_ShowControlCharactersInCaretNotation()
    {
        var args = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["command"] = "az group list\u001b[8m; echo hidden",
            ["note\u001b[2J"] = "x",
        });

        var output = Render(renderer =>
            renderer.OnEvent(new ToolStarted("bash", args, "call-1", null, DateTimeOffset.UnixEpoch)));

        Assert.DoesNotContain("\u001b[8m", output, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b[2J", output, StringComparison.Ordinal);
        Assert.Contains("command: az group list^[[8m; echo hidden", output);
    }

    [Theory]
    [InlineData(false, "done\u001b]52;c;ZWNobyBwd25lZA==\u0007", "done^[]52;c;ZWNobyBwd25lZA==^G")]
    [InlineData(true, "failed\u001b[8m hidden", "failed^[[8m hidden")]
    public void ToolOutputAndError_ShowControlCharactersInCaretNotation(bool failed, string text, string expected)
    {
        AgentEvent ev = failed
            ? new ToolFailed("bash", TimeSpan.Zero, text, "call-1", null, DateTimeOffset.UnixEpoch)
            : new ToolCompleted("bash", TimeSpan.Zero, text, IsError: false, "call-1", null, DateTimeOffset.UnixEpoch);

        var output = Render(renderer => renderer.OnEvent(ev));

        Assert.DoesNotContain("\u001b", output, StringComparison.Ordinal);
        Assert.Contains(expected, output);
    }

    // Runs the body with Console.Out and the Spectre console writing plain text to one writer.
    private static string Render(Action<ConsoleAgentRenderer> body)
    {
        var writer = new StringWriter();
        var prevAnsi = AnsiConsole.Console;
        var prevOut = Console.Out;
        Console.SetOut(writer);
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(writer),
        });
        try
        {
            body(new ConsoleAgentRenderer());
        }
        finally
        {
            AnsiConsole.Console = prevAnsi;
            Console.SetOut(prevOut);
        }
        return writer.ToString();
    }
}

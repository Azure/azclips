// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Cli.Output;

namespace Cli.Tests;

public class AnsiColorTests
{
    [Theory]
    [InlineData(ConsoleColor.Black, 30)]
    [InlineData(ConsoleColor.DarkBlue, 34)]
    [InlineData(ConsoleColor.DarkGreen, 32)]
    [InlineData(ConsoleColor.DarkCyan, 36)]
    [InlineData(ConsoleColor.DarkRed, 31)]
    [InlineData(ConsoleColor.DarkMagenta, 35)]
    [InlineData(ConsoleColor.DarkYellow, 33)]
    [InlineData(ConsoleColor.Gray, 37)]
    [InlineData(ConsoleColor.DarkGray, 90)]
    [InlineData(ConsoleColor.Blue, 94)]
    [InlineData(ConsoleColor.Green, 92)]
    [InlineData(ConsoleColor.Cyan, 96)]
    [InlineData(ConsoleColor.Red, 91)]
    [InlineData(ConsoleColor.Magenta, 95)]
    [InlineData(ConsoleColor.Yellow, 93)]
    [InlineData(ConsoleColor.White, 97)]
    public void Foreground_MapsConsoleColorToSgrCode(ConsoleColor color, int code)
    {
        Assert.Equal($"\u001b[{code}m", AnsiColor.Foreground(color));
    }

    [Fact]
    public void Foreground_RejectsUndefinedValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AnsiColor.Foreground((ConsoleColor)16));
    }
}

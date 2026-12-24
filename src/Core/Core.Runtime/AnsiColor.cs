// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Runtime;

/// <summary>
/// ANSI escape sequences for colouring parts of a line. Choose colours in <see cref="CliColors"/>.
/// </summary>
public static class AnsiColor
{
    /// <summary>Returns the terminal to its default text colour without clearing other styles such as bold.</summary>
    public const string DefaultForeground = "\u001b[39m";

    /// <summary>Switches on bold text.</summary>
    public const string Bold = "\u001b[1m";

    /// <summary>Clears all colours and styles, including bold.</summary>
    public const string Reset = "\u001b[0m";

    /// <summary>Returns the escape sequence that switches text to the <paramref name="color"/> palette slot.</summary>
    public static string Foreground(ConsoleColor color) => color switch
    {
        ConsoleColor.Black => "\u001b[30m",
        ConsoleColor.DarkRed => "\u001b[31m",
        ConsoleColor.DarkGreen => "\u001b[32m",
        ConsoleColor.DarkYellow => "\u001b[33m",
        ConsoleColor.DarkBlue => "\u001b[34m",
        ConsoleColor.DarkMagenta => "\u001b[35m",
        ConsoleColor.DarkCyan => "\u001b[36m",
        ConsoleColor.Gray => "\u001b[37m",
        ConsoleColor.DarkGray => "\u001b[90m",
        ConsoleColor.Red => "\u001b[91m",
        ConsoleColor.Green => "\u001b[92m",
        ConsoleColor.Yellow => "\u001b[93m",
        ConsoleColor.Blue => "\u001b[94m",
        ConsoleColor.Magenta => "\u001b[95m",
        ConsoleColor.Cyan => "\u001b[96m",
        ConsoleColor.White => "\u001b[97m",
        _ => throw new ArgumentOutOfRangeException(nameof(color), color, null),
    };
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Cli.Output;

/// <summary>
/// Converts <see cref="ConsoleColor"/> values to 16-colour ANSI escape sequences, for output that
/// embeds several coloured spans in one string rather than setting <see cref="Console.ForegroundColor"/>.
/// </summary>
internal static class AnsiColor
{
    internal const string DefaultForeground = "\u001b[39m";

    /// <summary>Returns the SGR sequence that sets <paramref name="color"/> as the foreground.</summary>
    internal static string Foreground(ConsoleColor color)
    {
        if (color is < ConsoleColor.Black or > ConsoleColor.White)
        {
            throw new ArgumentOutOfRangeException(nameof(color), color, null);
        }

        // ConsoleColor uses Windows bit order (1 = blue, 2 = green, 4 = red, 8 = bright);
        // ANSI uses the reverse (1 = red, 2 = green, 4 = blue), with 30-37 normal and 90-97 bright.
        var value = (int)color;
        var index = ((value & 4) >> 2) | (value & 2) | ((value & 1) << 2);
        var code = ((value & 8) != 0 ? 90 : 30) + index;
        return $"\u001b[{code}m";
    }
}

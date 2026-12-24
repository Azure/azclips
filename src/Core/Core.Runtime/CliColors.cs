// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Runtime;

/// <summary>
/// The single place CLI colours are chosen, named by purpose rather than appearance.
/// </summary>
/// <remarks>
/// Values are <see cref="ConsoleColor"/> terminal palette slots, so the user's terminal theme
/// decides the actual RGB. Whole-line writers pass them to <see cref="Console.ForegroundColor"/>;
/// writers that colour parts of a line convert them with <see cref="AnsiColor.Foreground"/>.
/// Whether colour is emitted at all is decided separately by <see cref="ColorPolicy"/>.
/// In <see cref="ConsoleColor"/>, plain names (Green, Yellow, ...) are the bright slots and
/// Dark* names are the normal slots.
/// </remarks>
public static class CliColors
{
    /// <summary>Error diagnostics.</summary>
    public static ConsoleColor Error { get; } = ConsoleColor.Red;

    /// <summary>Warning diagnostics.</summary>
    public static ConsoleColor Warning { get; } = ConsoleColor.Yellow;

    /// <summary>Low-priority diagnostics such as verbose and debug output.</summary>
    public static ConsoleColor Muted { get; } = ConsoleColor.DarkGray;

    /// <summary>Help text the user can type: commands, parameters, allowed values and examples.</summary>
    public static ConsoleColor HelpTypeable { get; } = ConsoleColor.DarkGreen;

    /// <summary>Object keys in coloured JSON/YAML results.</summary>
    public static ConsoleColor OutputKey { get; } = ConsoleColor.DarkCyan;

    /// <summary>String values in coloured JSON/YAML results.</summary>
    public static ConsoleColor OutputString { get; } = ConsoleColor.DarkGreen;

    /// <summary>Numeric values in coloured JSON/YAML results.</summary>
    public static ConsoleColor OutputNumber { get; } = ConsoleColor.DarkYellow;

    /// <summary><c>true</c>, <c>false</c> and <c>null</c> in coloured JSON/YAML results.</summary>
    public static ConsoleColor OutputLiteral { get; } = ConsoleColor.DarkMagenta;
}

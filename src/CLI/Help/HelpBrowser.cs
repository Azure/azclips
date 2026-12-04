// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Diagnostics;

namespace Core.Cli.Help;

internal static class HelpBrowser
{
    internal static ProcessStartInfo CreateStartInfo(Uri uri) => new(uri.AbsoluteUri)
    {
        UseShellExecute = true,
    };

    internal static void Open(Uri uri)
        => Open(uri, Process.Start);

    internal static void Open(Uri uri, Func<ProcessStartInfo, Process?> start)
    {
        using var process = start(CreateStartInfo(uri))
            ?? throw new InvalidOperationException("The operating system did not start a URL handler.");
    }
}

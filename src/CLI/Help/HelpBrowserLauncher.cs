// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Diagnostics;

namespace Core.Cli.Help;

internal interface IHelpBrowserLauncher
{
    IDisposable? Open(Uri destination);
}

internal sealed class HelpBrowserLauncher : IHelpBrowserLauncher
{
    public IDisposable? Open(Uri destination) =>
        Process.Start(new ProcessStartInfo(destination.AbsoluteUri) { UseShellExecute = true });
}

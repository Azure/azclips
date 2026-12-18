// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Diagnostics;

namespace Core.Cli.Help;

internal interface IHelpBrowserLauncher
{
    void Open(Uri destination);
}

internal sealed class HelpBrowserLauncher : IHelpBrowserLauncher
{
    private readonly Func<ProcessStartInfo, Process?> _start;

    public HelpBrowserLauncher() : this(Process.Start)
    {
    }

    internal HelpBrowserLauncher(Func<ProcessStartInfo, Process?> start)
    {
        _start = start;
    }

    public void Open(Uri destination)
    {
        var useShellExecute = OperatingSystem.IsWindows();
        var startInfo = useShellExecute
            ? new ProcessStartInfo(destination.OriginalString) { UseShellExecute = true }
            : CreateUnixStartInfo(destination);

        using var process = _start(startInfo);
        if (useShellExecute)
        {
            // Windows can reuse an existing browser without returning a process handle.
            return;
        }

        if (process is null)
        {
            throw new InvalidOperationException("The online help opener returned no process.");
        }
        if (process.WaitForExit(500) && process.ExitCode != 0)
        {
            throw new InvalidOperationException($"The online help opener exited with code {process.ExitCode}.");
        }
    }

    private static ProcessStartInfo CreateUnixStartInfo(Uri destination)
    {
        var startInfo = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        startInfo.ArgumentList.Add("-c");
        // Redirect in the child before exec so neither the opener nor its browser
        // descendants retain the CLI's input/output pipes.
        startInfo.ArgumentList.Add(OperatingSystem.IsMacOS()
            ? """exec /usr/bin/open "$1" </dev/null >/dev/null 2>&1"""
            : """
              exec </dev/null >/dev/null 2>&1
              if command -v xdg-open >/dev/null 2>&1; then exec xdg-open "$1"; fi
              if command -v gnome-open >/dev/null 2>&1; then exec gnome-open "$1"; fi
              if command -v kfmclient >/dev/null 2>&1; then exec kfmclient openURL "$1"; fi
              exit 127
              """.Replace("\r\n", "\n"));
        startInfo.ArgumentList.Add("azclips-help");
        startInfo.ArgumentList.Add(destination.OriginalString);
        return startInfo;
    }
}

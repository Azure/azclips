// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using System.Diagnostics;
using Core.Cli.Help;

namespace Cli.Tests;

public class HelpBrowserLauncherTests
{
    [WindowsBrowserTheory]
    [InlineData("https://example.test")]
    [InlineData("https://EXAMPLE.test/%7ehelp?name=a%26b#examples")]
    public void WindowsHandoff_WithoutAProcessHandle_SucceedsAndPreservesAuthoredUrl(string url)
    {
        var launches = 0;
        var launcher = new HelpBrowserLauncher(start =>
        {
            Assert.True(start.UseShellExecute);
            Assert.Equal(url, start.FileName);
            launches++;
            return null;
        });

        launcher.Open(new Uri(url));

        Assert.Equal(1, launches);
    }

    [WindowsBrowserTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void WindowsHandoff_DisposesReturnedHandle_AndPropagatesLaunchErrors(bool fail)
    {
        using var handle = Process.GetCurrentProcess();
        var failure = new Win32Exception("No browser is registered.");
        var launcher = new HelpBrowserLauncher(_ => fail ? throw failure : handle);

        if (fail)
        {
            Assert.Same(failure, Assert.Throws<Win32Exception>(() => launcher.Open(new Uri("https://example.test"))));
        }
        else
        {
            launcher.Open(new Uri("https://example.test"));
            Assert.Throws<InvalidOperationException>(() => handle.HasExited);
        }
    }

    private sealed class WindowsBrowserTheoryAttribute : TheoryAttribute
    {
        public WindowsBrowserTheoryAttribute()
        {
            if (!OperatingSystem.IsWindows())
            {
                Skip = "Requires the Windows shell-handoff path; no real browser is launched.";
            }
        }
    }
}

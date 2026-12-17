// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using System.Diagnostics;
using Core.Abstractions;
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

    [UnixBrowserTheory]
    [InlineData(0)]
    [InlineData(23)]
    public async Task UnixHandoff_AlreadyExitedOpener_DeterministicallyReportsItsExitCode(int exitCode)
    {
        var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add($"exit {exitCode}");
        using var opener = Process.Start(start)!;
        var handedToLauncher = false;
        try
        {
            await opener.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            var launcher = new HelpBrowserLauncher(_ =>
            {
                handedToLauncher = true;
                return opener;
            });
            var renderer = new OnlineHelpRenderer(new RuntimeHelpRenderer(), launcher, false);
            var command = new RuntimeHelpCommand("vm create", "", "", [], [], [])
            {
                OnlineVersion = "https://example.test",
            };

            if (exitCode == 0)
            {
                Assert.Equal(
                    ["A web browser has been opened for 'az vm create' at https://example.test."],
                    renderer.RenderCommand(command, null));
            }
            else
            {
                var error = Assert.Throws<AzclipsErrorException>(() => renderer.RenderCommand(command, null));
                Assert.Equal("OnlineHelpLaunchFailed", error.Code);
                Assert.Equal(1, error.ExitCode);
                Assert.Contains("exited with code 23", error.Message);
                Assert.Contains("--help output=terminal", error.Message);
            }
            Assert.Throws<InvalidOperationException>(() => opener.HasExited);
        }
        finally
        {
            if (!handedToLauncher && !opener.HasExited)
            {
                opener.Kill();
                await opener.WaitForExitAsync();
            }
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

    private sealed class UnixBrowserTheoryAttribute : TheoryAttribute
    {
        public UnixBrowserTheoryAttribute()
        {
            if (OperatingSystem.IsWindows())
            {
                Skip = "Requires a Unix child process; the browser opener itself is injected.";
            }
        }
    }
}

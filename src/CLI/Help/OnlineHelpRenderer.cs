// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.ComponentModel;
using Core.Abstractions;

namespace Core.Cli.Help;

internal sealed class OnlineHelpRenderer(
    RuntimeHelpRenderer terminal,
    IHelpBrowserLauncher browser,
    bool hasSections) : IHelpRenderer
{
    public string[] RenderRoot(IEnumerable<RuntimeHelpGroup> groups, uint? terminalWidth)
    {
        terminal.ValidateRootSelection();
        return Render(null, () => terminal.RenderRoot(groups, terminalWidth));
    }

    public string[] RenderGroup(RuntimeHelpGroup group, uint? terminalWidth)
    {
        terminal.ValidateGroupSelection();
        return Render(group.OnlineVersion, () => terminal.RenderGroup(group, terminalWidth));
    }

    public string[] RenderCommand(RuntimeHelpCommand command, uint? terminalWidth)
    {
        terminal.ValidateCommandSelection();
        return Render(command.OnlineVersion, () => terminal.RenderCommand(command, terminalWidth));
    }

    private string[] Render(string? onlineVersion, Func<string[]> renderTerminal)
    {
        if (string.IsNullOrWhiteSpace(onlineVersion))
        {
            return ["Online help is unavailable for this topic; showing terminal help instead.", .. renderTerminal()];
        }
        if (!Uri.TryCreate(onlineVersion, UriKind.Absolute, out var destination) ||
            destination.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(destination.Host))
        {
            throw AzclipsErrorException.InvalidInput(
                $"Invalid online help URL '{onlineVersion}'. Expected an absolute HTTPS URL. " +
                "Use '--help output=terminal' to view terminal help.");
        }

        try
        {
            using var process = browser.Open(destination);
            if (process is null)
            {
                throw new InvalidOperationException("The OS URL handler returned no process.");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or
                                   NotSupportedException or IOException or UnauthorizedAccessException)
        {
            throw new AzclipsErrorException(
                code: "OnlineHelpLaunchFailed",
                exitCode: 1,
                message: $"Could not open online help at '{onlineVersion}': {ex.Message} " +
                         "Open the URL manually or use '--help output=terminal'.",
                innerException: ex);
        }

        return hasSections
            ? ["Section selection isn't supported for online help; opening the full topic.",
               $"Sent online help to the OS URL handler: {onlineVersion}"]
            : [$"Sent online help to the OS URL handler: {onlineVersion}"];
    }
}

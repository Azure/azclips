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
        return Render(null, "az", () => terminal.RenderRoot(groups, terminalWidth));
    }

    public string[] RenderGroup(RuntimeHelpGroup group, uint? terminalWidth)
    {
        terminal.ValidateGroupSelection(group);
        return Render(group.OnlineVersion, $"az {group.GroupPath}", () => terminal.RenderGroup(group, terminalWidth));
    }

    public string[] RenderCommand(RuntimeHelpCommand command, uint? terminalWidth)
    {
        terminal.ValidateCommandSelection(command);
        return Render(command.OnlineVersion, $"az {command.CommandPath}", () => terminal.RenderCommand(command, terminalWidth));
    }

    private string[] Render(string? onlineVersion, string invocation, Func<string[]> renderTerminal)
    {
        if (string.IsNullOrWhiteSpace(onlineVersion))
        {
            return [$"Online help is not available for '{invocation}'. Showing terminal help.", .. renderTerminal()];
        }
        if (!Uri.TryCreate(onlineVersion, UriKind.Absolute, out var destination) ||
            !destination.IsWellFormedOriginalString() ||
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
            ? ["Section filtering is not supported for online help.",
               $"A web browser has been opened for '{invocation}' at {onlineVersion}."]
            : [$"A web browser has been opened for '{invocation}' at {onlineVersion}."];
    }
}

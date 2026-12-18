// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Cli.Parser;

namespace Core.Cli.Help;

internal static class HelpOutputPolicy
{
    internal static HelpOutput Resolve(HelpRequest request, Func<string?> readPreference)
    {
        if (request.Origin != HelpRequestOrigin.Explicit)
        {
            return HelpOutput.Terminal;
        }
        if (request.Output is { } output)
        {
            return output;
        }

        var preference = readPreference();
        if (string.Equals(preference, "terminal", StringComparison.OrdinalIgnoreCase))
        {
            return HelpOutput.Terminal;
        }
        if (string.Equals(preference, "online", StringComparison.OrdinalIgnoreCase))
        {
            return HelpOutput.Online;
        }

        throw AzclipsErrorException.InvalidInput(
            $"Invalid value '{preference}' for 'clients.cli.help.output'. Expected: terminal, online. " +
            "Use '--help output=terminal' to bypass this preference, or reset it with " +
            "'az config delete --key clients.cli.help.output'.");
    }
}

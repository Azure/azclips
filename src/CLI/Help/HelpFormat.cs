// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Cli.Parser;

namespace Core.Cli.Help;

public enum HelpFormat
{
    Terminal,
    Online,
}

internal static class HelpFormatPolicy
{
    internal static HelpFormat Parse(string? value)
        => value?.ToLowerInvariant() switch
        {
            "terminal" => HelpFormat.Terminal,
            "online" => HelpFormat.Online,
            _ => throw AzclipsErrorException.UsageError(
                $"Invalid help format '{value}'. Accepted values: terminal, online."),
        };

    internal static HelpFormat Resolve(HelpRequest request, Func<string> configuredFormat)
    {
        if (!request.IsExplicit)
        {
            return HelpFormat.Terminal;
        }

        return request.Format ?? (request.Path.Count == 0 || IsVersion(request.Path)
            ? HelpFormat.Terminal
            : Parse(configuredFormat()));
    }

    internal static bool IsVersion(IReadOnlyList<string> path)
        => path.Count == 1 && IntrinsicVerbs.TryResolve(path[0], out var verb)
            && verb == IntrinsicVerbs.Version;
}

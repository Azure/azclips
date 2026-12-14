// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Cli.Help;

public enum HelpSection
{
    Command,
    Group,
    Groups,
    Commands,
    Subgroups,
    Arguments,
    GlobalArguments,
    Examples,
}

internal static class HelpSections
{
    internal static readonly IReadOnlyDictionary<string, HelpSection> Names =
        new Dictionary<string, HelpSection>(StringComparer.OrdinalIgnoreCase)
        {
            ["command"] = HelpSection.Command,
            ["group"] = HelpSection.Group,
            ["groups"] = HelpSection.Groups,
            ["commands"] = HelpSection.Commands,
            ["subgroups"] = HelpSection.Subgroups,
            ["arguments"] = HelpSection.Arguments,
            ["global-arguments"] = HelpSection.GlobalArguments,
            ["examples"] = HelpSection.Examples,
        };

    internal static string Name(HelpSection section)
        => Names.First(pair => pair.Value == section).Key;
}

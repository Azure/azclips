// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;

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
        Enum.GetValues<HelpSection>().ToDictionary(Name, StringComparer.OrdinalIgnoreCase);

    internal static string Name(HelpSection section)
        => JsonNamingPolicy.KebabCaseLower.ConvertName(section.ToString());
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Cli.Output;
using Core.Cli.Parser;

namespace Core.Cli.Help;

public interface IHelpRenderer
{
    string[] RenderRoot(IEnumerable<RuntimeHelpGroup> groups, uint? terminalWidth);

    string[] RenderGroup(RuntimeHelpGroup group, uint? terminalWidth);

    string[] RenderCommand(RuntimeHelpCommand command, uint? terminalWidth);

}

public sealed class RuntimeHelpRenderer : IHelpRenderer
{
    private const string Bold = "\u001b[1m";
    private const string Reset = "\u001b[0m";
    // Text the user can type is coloured; everything else stays in the terminal's default
    // foreground. ConsoleColor maps to 16-colour SGR codes so the user's theme palette decides
    // the RGB, and spans end with SGR 39 (default foreground) so the header bold is never disturbed.
    private static readonly string TypeableColor = AnsiColor.Foreground(ConsoleColor.DarkGreen);
    private const string ExamplePrompt = "$ ";

    private sealed record SectionDefinition<T>(
        string Name, Func<RuntimeHelpRenderer, T, uint?, string[]> Render,
        Func<T, bool>? IsEmpty = null);

    private static readonly SectionDefinition<IEnumerable<RuntimeHelpGroup>>[] RootSections =
    [
        new("groups", static (renderer, groups, width) => renderer.RenderGroupsSection(groups, width),
            static groups => !groups.Any()),
    ];

    private static readonly SectionDefinition<RuntimeHelpGroup>[] GroupSections =
    [
        new("group", static (renderer, group, width) => renderer.RenderGroupIdentitySection(group, width)),
        new("subgroups", static (renderer, group, width) => renderer.RenderSubgroupsSection(group.Subgroups, width),
            static group => group.Subgroups.Count == 0),
        new("commands", static (renderer, group, width) => renderer.RenderCommandsSection(group.Commands, width),
            static group => group.Commands.Count == 0),
        new("global-arguments", static (renderer, _, width) => renderer.RenderGlobalArgumentsSection(width)),
    ];

    private static readonly SectionDefinition<RuntimeHelpCommand>[] CommandSections =
    [
        new("command", static (renderer, command, width) => renderer.RenderCommandIdentitySection(command, width)),
        new("arguments", static (renderer, command, width) => renderer.RenderParameterSections(command.Parameters, width),
            static command => command.Parameters.Count == 0),
        new("global-arguments", static (renderer, _, width) => renderer.RenderGlobalArgumentsSection(width)),
        new("examples", static (renderer, command, width) => renderer.RenderExamplesSection(command.Examples, width),
            static command => command.Examples.Count == 0),
    ];

    internal static IReadOnlyList<string> SectionNames { get; } = Array.AsReadOnly(
        CommandSections.Select(section => section.Name)
            .Concat(GroupSections.Select(section => section.Name))
            .Concat(RootSections.Select(section => section.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray());

    private readonly bool _useColor;
    private readonly IReadOnlyList<string>? _sections;

    public RuntimeHelpRenderer(bool useColor = false)
        : this(sections: null, useColor)
    {
    }

    public RuntimeHelpRenderer(IReadOnlyList<string>? sections, bool useColor = false)
    {
        _useColor = useColor;
        _sections = sections;
    }

    private string SectionHeader(string title)
    {
        var header = $"# {title.ToUpperInvariant()}";
        return _useColor ? $"{Bold}{header}{Reset}" : header;
    }

    private string Typeable(string text)
        => _useColor && text.Length > 0 ? $"{TypeableColor}{text}{AnsiColor.DefaultForeground}" : text;

    public string[] RenderRoot(IEnumerable<RuntimeHelpGroup> groups, uint? terminalWidth)
        => RenderSelected(groups, terminalWidth, RootSections, "az");

    public string[] RenderGroup(RuntimeHelpGroup group, uint? terminalWidth)
        => RenderSelected(group, terminalWidth, GroupSections, $"az {group.GroupPath}");

    public string[] RenderCommand(RuntimeHelpCommand command, uint? terminalWidth)
        => RenderSelected(command, terminalWidth, CommandSections, $"az {command.CommandPath}");

    internal void ValidateRootSelection() => ValidateSelection(RootSections, "az");

    internal void ValidateGroupSelection(RuntimeHelpGroup group) => ValidateSelection(GroupSections, $"az {group.GroupPath}");

    internal void ValidateCommandSelection(RuntimeHelpCommand command) => ValidateSelection(CommandSections, $"az {command.CommandPath}");

    private void ValidateSelection<T>(SectionDefinition<T>[] available, string invocation)
    {
        if (_sections is not null)
        {
            var inapplicable = _sections.Where(section => !available.Any(
                item => item.Name.Equals(section, StringComparison.OrdinalIgnoreCase))).ToArray();
            if (inapplicable.Length > 0)
            {
                throw AzclipsErrorException.UsageError(
                    $"Help {(inapplicable.Length == 1 ? "section" : "sections")} " +
                    $"{string.Join(", ", inapplicable.Select(section => $"'{section}'"))} " +
                    $"{(inapplicable.Length == 1 ? "is" : "are")} not available for '{invocation}'." +
                    Environment.NewLine +
                    $"Available sections: {string.Join(", ", available.Select(item => item.Name))}." +
                    Environment.NewLine + FullHelpHint(invocation));
            }
        }

    }

    private static string FullHelpHint(string invocation)
        => $"Run '{invocation} --help output=terminal' to view all help.";

    private string[] RenderSelected<T>(
        T topic, uint? terminalWidth, SectionDefinition<T>[] available, string invocation)
    {
        ValidateSelection(available, invocation);
        var sections = new List<string[]>();
        foreach (var section in available)
        {
            if (_sections is not null && !_sections.Contains(section.Name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var lines = _sections is not null && section.IsEmpty?.Invoke(topic) == true
                ? [$"No {section.Name.Replace('-', ' ')} are available for '{invocation}'.", FullHelpHint(invocation)]
                : section.Render(this, topic, terminalWidth);
            sections.Add(lines);
        }

        return ComposeSections([.. sections]);
    }

    internal string[] RenderGroupsSection(IEnumerable<RuntimeHelpGroup> groups, uint? terminalWidth)
    {
        var lines = new List<string>
        {
            SectionHeader("Groups"),
        };

        var ordered = groups.OrderBy(static group => group.GroupPath, StringComparer.OrdinalIgnoreCase).ToArray();
        for (var index = 0; index < ordered.Length; index++)
        {
            if (index > 0)
            {
                lines.Add(string.Empty);
            }

            var group = ordered[index];
            AppendNameAndSummary(lines, group.GroupPath, group.RootCommandTags, group.Summary);
        }

        return [.. lines];
    }

    internal string[] RenderGroupIdentitySection(RuntimeHelpGroup group, uint? terminalWidth)
    {
        var lines = new List<string> { SectionHeader("Group") };
        AppendNameAndSummary(lines, $"az {group.GroupPath}", [], group.Summary);
        return [.. lines];
    }

    internal string[] RenderSubgroupsSection(IReadOnlyList<RuntimeHelpGroupSummary> subgroups, uint? terminalWidth)
    {
        if (subgroups.Count == 0)
        {
            return [];
        }

        var lines = new List<string> { SectionHeader("Subgroups") };
        for (var index = 0; index < subgroups.Count; index++)
        {
            if (index > 0)
            {
                lines.Add(string.Empty);
            }

            AppendNameAndSummary(lines, subgroups[index].Name, [], subgroups[index].Summary);
        }

        return [.. lines];
    }

    internal string[] RenderCommandsSection(IReadOnlyList<RuntimeHelpCommandSummary> commands, uint? terminalWidth)
    {
        var lines = new List<string> { SectionHeader("Commands") };
        if (commands.Count == 0)
        {
            lines.Add("(none)");
            return [.. lines];
        }

        for (var index = 0; index < commands.Count; index++)
        {
            if (index > 0)
            {
                lines.Add(string.Empty);
            }

            var command = commands[index];
            AppendNameAndSummary(lines, command.Name, command.Tags, command.Summary);
        }

        return [.. lines];
    }

    internal string[] RenderCommandIdentitySection(RuntimeHelpCommand command, uint? terminalWidth)
    {
        var lines = new List<string> { SectionHeader("Command") };
        AppendNameAndSummary(lines, $"az {command.CommandPath}", [], command.Summary);
        return [.. lines];
    }

    private void AppendNameAndSummary(List<string> lines, string name, HelpTag[] tags, string summary)
    {
        var tagText = tags.Length == 0 ? string.Empty : $" [{string.Join(",", tags)}]";
        if (string.IsNullOrWhiteSpace(summary))
        {
            lines.Add(Typeable(name) + tagText);
            return;
        }

        lines.Add($"{Typeable(name)}{tagText}:");
        lines.Add(summary);
    }

    internal string[] RenderGlobalArgumentsSection(uint? terminalWidth)
    {
        var lines = new List<string> { SectionHeader("Global Arguments") };
        for (var i = 0; i < KnownGlobalFlags.All.Count; i++)
        {
            if (i > 0)
            {
                lines.Add(string.Empty);
            }
            var flag = KnownGlobalFlags.All[i];
            var aliases = flag.Aliases.Count == 0
                ? string.Empty
                : " " + string.Join(" ", flag.Aliases);
            lines.Add(Typeable($"{flag.Name}{aliases}") + ":");
            lines.Add(flag.Summary);
        }

        return [.. lines];
    }

    // Emits an "Arguments" section for ungrouped params, then a section per named GroupName in
    // alphabetical order. Sections with no params are skipped. When Parameters is empty, the
    // single "Arguments" header + "(none)" placeholder is emitted (preserves prior behavior for
    // no-param commands like `az logout`).
    internal string[] RenderParameterSections(IReadOnlyList<RuntimeHelpParameter> parameters, uint? terminalWidth)
    {
        if (parameters.Count == 0)
        {
            return [SectionHeader("Arguments"), "(none)"];
        }

        var defaultBucket = new List<RuntimeHelpParameter>();
        var groupedBuckets = new SortedDictionary<string, List<RuntimeHelpParameter>>(StringComparer.OrdinalIgnoreCase);

        foreach (var parameter in parameters)
        {
            if (string.IsNullOrEmpty(parameter.GroupName))
            {
                defaultBucket.Add(parameter);
                continue;
            }

            if (!groupedBuckets.TryGetValue(parameter.GroupName, out var bucket))
            {
                bucket = [];
                groupedBuckets[parameter.GroupName] = bucket;
            }
            bucket.Add(parameter);
        }

        var sections = new List<string[]>();
        if (defaultBucket.Count > 0)
        {
            sections.Add(RenderParameterGroupSection("Arguments", defaultBucket, terminalWidth));
        }

        foreach (var (groupName, bucket) in groupedBuckets)
        {
            sections.Add(RenderParameterGroupSection(groupName, bucket, terminalWidth));
        }

        return ComposeSections([.. sections]);
    }

    internal string[] RenderParameterGroupSection(
        string header,
        IReadOnlyList<RuntimeHelpParameter> parameters,
        uint? terminalWidth)
    {
        if (parameters.Count == 0)
        {
            return [];
        }

        var lines = new List<string> { SectionHeader(header) };
        for (var index = 0; index < parameters.Count; index++)
        {
            if (index > 0)
            {
                lines.Add(string.Empty);
            }

            var parameter = parameters[index];
            var aliases = parameter.Aliases.Length == 0
                ? string.Empty
                : $" -{string.Join(" -", parameter.Aliases)}";
            var valueType = parameter.ParameterType is { } type ? $" ({FormatParameterType(type)})" : string.Empty;
            var required = parameter.Required ? " [Required]" : string.Empty;
            lines.Add(Typeable($"--{parameter.Name}{aliases}") + $"{valueType}{required}:");
            lines.Add(parameter.Description);

            // Boolean metadata can contain legacy spellings that the CLI parser does not accept.
            if (parameter.AllowedValues.Length > 0
                && parameter.ParameterType != typeof(bool)
                && parameter.ParameterType != typeof(bool?))
            {
                lines.Add("Allowed values: "
                    + string.Join(", ", parameter.AllowedValues.Select(Typeable))
                    + ".");
            }

            if (!string.IsNullOrEmpty(parameter.ValueSources))
            {
                var suffix = parameter.ValueSources.EndsWith('.') ? string.Empty : ".";
                lines.Add($"Values from: {parameter.ValueSources}{suffix}");
            }
        }

        return [.. lines];
    }

    private static string FormatParameterType(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;

        if (type == typeof(string)) return "string";
        if (type == typeof(bool)) return "boolean";
        if (type == typeof(int) || type == typeof(long)) return "integer";
        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal)) return "number";

        return CLIArgumentParsingProvider.TryGetCollectionElementType(type, out var elementType)
            ? $"{FormatParameterType(elementType)}[]"
            : type.Name;
    }

    internal string[] RenderExamplesSection(IReadOnlyList<RuntimeHelpExample> examples, uint? terminalWidth)
    {
        if (examples.Count == 0)
        {
            return [];
        }

        var lines = new List<string> { SectionHeader("Examples") };
        for (var index = 0; index < examples.Count; index++)
        {
            if (index > 0)
            {
                lines.Add(string.Empty);
            }

            lines.Add($"{index + 1}. {examples[index].Title}");
            lines.Add(ExamplePrompt + Typeable(examples[index].Command));
        }

        return [.. lines];
    }

    private static string[] ComposeSections(params IEnumerable<string>[] sections)
    {
        var lines = new List<string>();
        foreach (var section in sections)
        {
            var sectionLines = section as IReadOnlyCollection<string> ?? section.ToArray();
            if (sectionLines.Count == 0)
            {
                continue;
            }

            if (lines.Count > 0)
            {
                lines.Add(string.Empty);
            }

            lines.AddRange(sectionLines);
        }

        return [.. lines];
    }
}
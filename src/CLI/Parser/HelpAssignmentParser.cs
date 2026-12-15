// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Cli.Help;

namespace Core.Cli.Parser;

internal static class HelpAssignmentParser
{
    internal static HelpRequest? Parse(
        ReadOnlySpan<string> args,
        IReadOnlyList<string> positional,
        IReadOnlyList<int> sourceIndices,
        IReadOnlyList<int> globalLengths)
    {
        var helpIndices = FindHelpTokenIndices(positional);
        HelpRequest? request = null;
        foreach (var helpIndex in helpIndices)
        {
            var token = positional[helpIndex];
            var sourceIndex = sourceIndices[helpIndex];
            if (!token.Equals("--help", StringComparison.OrdinalIgnoreCase))
            {
                ValidateBareAlias(args, positional, helpIndex, sourceIndex, globalLengths);
                continue;
            }

            var tail = args[(sourceIndex + 1)..];
            if (IsLegacyRootHelpTopic(helpIndex, tail))
            {
                continue;
            }
            if (!HasAssignments(tail))
            {
                ValidateRemainder(args, sourceIndex + 1, globalLengths, allowTopicPath: true);
                continue;
            }

            var assignments = FlatAssignmentReader.ReadBlock(tail, out var consumed);
            ValidateRemainder(args, sourceIndex + 1 + consumed, globalLengths);
            if (helpIndices.Count > 1)
            {
                throw AzclipsErrorException.UsageError(
                    "Specify only one help token when using help assignments.");
            }

            var (output, sections) = ParseAssignments(assignments);
            request = new HelpRequest(
                ResolveTopicPath(positional, helpIndex), HelpRequestOrigin.Explicit, output, sections);
        }

        return request;
    }

    private static IReadOnlyList<int> FindHelpTokenIndices(IReadOnlyList<string> positional)
    {
        var helpIndices = new List<int>();
        for (var i = 0; i < positional.Count; i++)
        {
            var token = positional[i];
            var separator = token.IndexOf('=');
            if (separator >= 0 && GlobalArgParser.IsHelpFlag(token[..separator]))
            {
                throw AzclipsErrorException.UsageError(
                    "Attached help values are not supported. Use '--help output=terminal' or '--help sections=<list>'.");
            }
            if (GlobalArgParser.IsHelpFlag(token) ||
                (i == 0 && token.Equals("help", StringComparison.OrdinalIgnoreCase)))
            {
                helpIndices.Add(i);
            }
        }

        return helpIndices;
    }

    private static void ValidateBareAlias(
        ReadOnlySpan<string> args,
        IReadOnlyList<string> positional,
        int helpIndex,
        int sourceIndex,
        IReadOnlyList<int> globalLengths)
    {
        // Bare help may contain topic words, but assignments require long --help.
        for (var i = helpIndex + 1; i < positional.Count && !positional[i].StartsWith('-'); i++)
        {
            if (positional[i].Contains('='))
            {
                throw AzclipsErrorException.UsageError(
                    "Help assignments require long '--help', for example 'az vm list --help sections=examples'.");
            }
        }
        if (!positional[helpIndex].Equals("help", StringComparison.OrdinalIgnoreCase))
        {
            ValidateRemainder(args, sourceIndex + 1, globalLengths, allowTopicPath: true);
        }
    }

    private static bool HasAssignments(ReadOnlySpan<string> tokens)
    {
        foreach (var token in tokens)
        {
            if (token.StartsWith('-'))
            {
                break;
            }
            if (token.Contains('='))
            {
                return true;
            }
        }
        return false;
    }

    // Preserve the existing `az --help <path>` fall-through, not a new topic syntax.
    private static bool IsLegacyRootHelpTopic(int helpIndex, ReadOnlySpan<string> tail)
        => helpIndex == 0 && tail.Length > 0 && !tail[0].StartsWith('-') && !tail[0].Contains('=');

    private static IReadOnlyList<string> ResolveTopicPath(IReadOnlyList<string> positional, int helpIndex)
    {
        var path = new List<string>();
        if (helpIndex > 0)
        {
            // Intrinsic topics such as --version may themselves start with a dash.
            path.Add(positional[0]);
            for (var i = 1; i < helpIndex && !positional[i].StartsWith('-'); i++)
            {
                path.Add(positional[i]);
            }
        }

        return path;
    }

    private static void ValidateRemainder(
        ReadOnlySpan<string> args, int start, IReadOnlyList<int> globalLengths, bool allowTopicPath = false)
    {
        var resourceOption = false;
        for (var i = start; i < args.Length; i++)
        {
            if (globalLengths[i] > 0)
            {
                resourceOption = false;
                i += globalLengths[i] - 1;
            }
            else if (args[i].StartsWith('-'))
            {
                resourceOption = true;
            }
            else if (!resourceOption && (!allowTopicPath || args[i].Contains('=')))
            {
                throw AzclipsErrorException.UsageError(
                    $"Unexpected token '{args[i]}'. Help assignments must form one contiguous key=value block immediately after '--help'.");
            }
            // Non-option tokens owned by a resource option are its data, not help assignments.
        }
    }

    private static (HelpOutput? Output, IReadOnlyList<string>? Sections) ParseAssignments(
        IReadOnlyList<KeyValuePair<string, string>> assignments)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HelpOutput? output = null;
        IReadOnlyList<string>? sections = null;
        foreach (var (key, value) in assignments)
        {
            if (!keys.Add(key))
            {
                throw AzclipsErrorException.UsageError($"Duplicate help key '{key}'. Specify each key only once.");
            }

            if (key.Equals("output", StringComparison.OrdinalIgnoreCase))
            {
                output = ParseOutput(value);
            }
            else if (key.Equals("sections", StringComparison.OrdinalIgnoreCase))
            {
                sections = ParseSections(value);
            }
            else
            {
                throw AzclipsErrorException.UsageError(
                    $"Unknown help key '{key}'. Expected: output, sections.");
            }
        }
        return (output, sections);
    }

    private static HelpOutput ParseOutput(string value)
    {
        if (!value.Equals("terminal", StringComparison.OrdinalIgnoreCase))
        {
            throw AzclipsErrorException.UsageError(
                $"Unknown help output '{value}'. Expected: terminal.");
        }

        return HelpOutput.Terminal;
    }

    private static IReadOnlyList<string> ParseSections(string value)
    {
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in value.Split(','))
        {
            var section = RuntimeHelpRenderer.SectionNames.FirstOrDefault(
                candidate => candidate.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (section is null)
            {
                throw AzclipsErrorException.UsageError(
                    $"Unknown help section '{name}'. Expected: {string.Join(", ", RuntimeHelpRenderer.SectionNames)}.");
            }
            if (!selected.Add(section))
            {
                throw AzclipsErrorException.UsageError($"Duplicate help section '{name}'.");
            }
        }

        return selected.ToArray();
    }
}

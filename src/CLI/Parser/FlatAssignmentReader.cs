// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;

namespace Core.Cli.Parser;

internal static class FlatAssignmentReader
{
    // The caller supplies the first assignment's position; an option ends the block.
    internal static IReadOnlyList<KeyValuePair<string, string>> ReadBlock(
        ReadOnlySpan<string> tokens, out int consumed)
    {
        var assignments = new List<KeyValuePair<string, string>>();
        consumed = 0;
        foreach (var token in tokens)
        {
            if (token.StartsWith('-'))
            {
                break;
            }

            var separator = token.IndexOf('=');
            if (separator <= 0 || token[..separator].Any(char.IsWhiteSpace))
            {
                throw AzclipsErrorException.UsageError(
                    $"Invalid assignment '{token}'. Expected a separate key=value token without spaces around '='.");
            }

            assignments.Add(new(token[..separator], token[(separator + 1)..]));
            consumed++;
        }

        return assignments;
    }
}

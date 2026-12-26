// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections;
using System.Globalization;
using System.Management.Automation;

namespace Microsoft.Azure.Azclips.Cmdlets.Network;

/// <summary>
/// Changes PowerShell values to the types that the Network commands bind. A null input stays null.
/// </summary>
internal static class NetworkCmdletArgumentConverter
{
    /// <summary>Changes a hashtable to <c>KEY=VALUE</c> texts.</summary>
    /// <exception cref="PSArgumentException">
    /// A key contains <c>=</c>. The command splits at the first <c>=</c>, so the key would be cut.
    /// </exception>
    internal static List<string>? ToKeyValueList(Hashtable? table, string parameterName)
    {
        if (table is null)
        {
            return null;
        }

        List<string> texts = [];
        foreach (DictionaryEntry entry in table)
        {
            string key = ToText(entry.Key);
            if (key.Contains('='))
            {
                throw new PSArgumentException($"The key '{key}' in -{parameterName} cannot contain '='.", parameterName);
            }

            texts.Add($"{key}={ToText(entry.Value)}");
        }

        return texts;
    }

    internal static List<string>? ToList(string[]? values) => values?.ToList();

    /// <summary>Changes the lists, one for each subnet. A null list stays in its position as an empty list.</summary>
    internal static List<List<string>>? ToNestedList(string[][]? values)
        => values?.Select(value => value?.ToList() ?? []).ToList();

    /// <summary>
    /// Removes the PowerShell wrapper from each subnet, because the extension does not know that type.
    /// </summary>
    internal static List<object>? ToSubnetList(object[]? subnets)
        => subnets?.Select(Unwrap).OfType<object>().Select(subnet => subnet switch
        {
            IDictionary table => UnwrapValues(table),
            object[] words => words.Select(Unwrap).ToList(),
            _ => subnet
        }).ToList();

    private static Hashtable UnwrapValues(IDictionary table)
    {
        Hashtable result = new();
        foreach (DictionaryEntry entry in table)
        {
            result[entry.Key] = Unwrap(entry.Value);
        }

        return result;
    }

    private static object? Unwrap(object? value) => value is PSObject wrapper ? wrapper.BaseObject : value;

    private static string ToText(object? value) => Unwrap(value) switch
    {
        string text => text,
        IEnumerable items => string.Join(",", items.Cast<object?>().Select(ToText)),
        var item => Convert.ToString(item, CultureInfo.InvariantCulture) ?? string.Empty
    };
}

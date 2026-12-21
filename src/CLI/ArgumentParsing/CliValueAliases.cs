// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Cli;

/// <summary>
/// CLI-wide value aliases applied to every extension parameter of a given type before typed
/// conversion, e.g. classic Azure CLI boolean spellings. CLI-only: the shared binder and
/// PowerShell never see these aliases, and extensions don't declare them in their index.
/// </summary>
internal static class CliValueAliases
{
    private static readonly Dictionary<Type, IReadOnlyDictionary<string, string>> s_aliasesByType = new()
    {
        [typeof(bool)] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["t"] = bool.TrueString, ["yes"] = bool.TrueString, ["y"] = bool.TrueString, ["1"] = bool.TrueString,
            ["f"] = bool.FalseString, ["no"] = bool.FalseString, ["n"] = bool.FalseString, ["0"] = bool.FalseString,
        },
    };

    /// <summary>Returns the canonical spelling for <paramref name="value"/>, or the value unchanged when no alias applies.</summary>
    public static string Normalize(string value, Type targetType)
    {
        var type = Nullable.GetUnderlyingType(targetType) ?? targetType;
        return s_aliasesByType.TryGetValue(type, out var aliases) && aliases.TryGetValue(value, out var canonical)
            ? canonical
            : value;
    }
}

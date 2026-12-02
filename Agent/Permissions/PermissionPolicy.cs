using Core.Agent.Hooks;
using GitHub.Copilot;

namespace Core.Agent.Permissions;

/// <summary>
/// Decides each SDK permission request from one table of rules. Rules are checked in
/// the order Deny, Ask, Allow, and the first rule that applies decides; a request no
/// rule applies to is Ask. When the session is not interactive, nobody can answer a
/// prompt, so Ask becomes Deny.
/// </summary>
internal static class PermissionPolicy
{
    internal static readonly IReadOnlyList<AgentPermissionRule> Rules =
    [
        new("memory", null, PermissionVerdict.Deny),
        new("extension-management", null, PermissionVerdict.Deny),
        new("extension-permission-access", null, PermissionVerdict.Deny),
        new("extension-env-access", null, PermissionVerdict.Deny),
        new("workflow", null, PermissionVerdict.Deny),
        new("custom-tool", IsReadOnlyCacheTool, PermissionVerdict.Allow),
        new("read", IsUnderCallerDirectory, PermissionVerdict.Allow),
        new("read", IsUnderToolOutputDirectory, PermissionVerdict.Allow),
        new("read", IsNamedByFailedCommand, PermissionVerdict.Allow),
        new("url", IsMicrosoftLearn, PermissionVerdict.Allow),
    ];

    private static readonly PermissionVerdict[] EvaluationOrder =
        [PermissionVerdict.Deny, PermissionVerdict.Ask, PermissionVerdict.Allow];

    public static PermissionVerdict Evaluate(PermissionRequest request, PermissionContext context) =>
        Evaluate(Rules, request, context);

    internal static PermissionVerdict Evaluate(
        IReadOnlyList<AgentPermissionRule> rules, PermissionRequest request, PermissionContext context)
    {
        var verdict = PermissionVerdict.Ask;
        foreach (var candidate in EvaluationOrder)
        {
            if (rules.Any(rule => rule.Verdict == candidate && rule.Applies(request, context)))
            {
                verdict = candidate;
                break;
            }
        }
        return verdict == PermissionVerdict.Ask && !context.IsInteractive ? PermissionVerdict.Deny : verdict;
    }

    private static bool IsReadOnlyCacheTool(PermissionRequest request, PermissionContext _) =>
        request is PermissionRequestCustomTool { ToolName: { } name } && PreToolUseHook.IsReadOnlyCacheTool(name);

    private static bool IsUnderCallerDirectory(PermissionRequest request, PermissionContext context) =>
        IsInDirectory(PathToCheck(request), context.CallerDirectory);

    private static bool IsUnderToolOutputDirectory(PermissionRequest request, PermissionContext context) =>
        IsInDirectory(PathToCheck(request), context.ToolOutputDirectory);

    private static bool IsNamedByFailedCommand(PermissionRequest request, PermissionContext context) =>
        context.FailedCommandFiles?.Allows(request) == true;

    // https only, on that exact host. A redirect is checked on both ends.
    private static bool IsMicrosoftLearn(PermissionRequest request, PermissionContext _) =>
        request is PermissionRequestUrl url
        && IsMicrosoftLearnUrl(url.Url)
        && (url.RedirectedFrom is null || IsMicrosoftLearnUrl(url.RedirectedFrom));

    private static bool IsMicrosoftLearnUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.Equals(uri.Host, "learn.microsoft.com", StringComparison.OrdinalIgnoreCase);

#pragma warning disable GHCP001 // Type is for evaluation purposes only and is subject to change or removal in future updates. Suppress this diagnostic to proceed.
    // The path of a read request to compare with the allowed directories: the path the runtime
    // resolved, else the requested path. Null when the request is not a read or asks to bypass
    // the sandbox, so no read rule applies to it.
    private static string? PathToCheck(PermissionRequest request) =>
        request is PermissionRequestRead { RequestSandboxBypass: not true } read
            ? read.ResolvedPath ?? read.Path
            : null;
#pragma warning restore GHCP001 // Type is for evaluation purposes only and is subject to change or removal in future updates. Suppress this diagnostic to proceed.

    private static bool IsInDirectory(string? path, string directory)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(directory) || !Path.IsPathFullyQualified(path))
            return false;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var full = Path.GetFullPath(path);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        // A drive or file system root keeps its trailing separator.
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return string.Equals(full, root, comparison) || full.StartsWith(prefix, comparison);
    }
}

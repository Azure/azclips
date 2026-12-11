using GitHub.Copilot;

namespace Core.Agent.Permissions;

/// <summary>What the host does with a permission request.</summary>
internal enum PermissionVerdict
{
    Allow,
    Ask,
    Deny,
}

/// <summary>
/// One row of the permission table. <see cref="Kind"/> is the SDK request kind
/// (<c>read</c>, <c>url</c>, <c>memory</c>, ...). <see cref="Match"/> narrows the
/// row to some requests of that kind; null matches every request of the kind.
/// <see cref="Styles"/> limits the row to those session styles; null applies it to
/// every style.
/// </summary>
internal sealed record AgentPermissionRule(
    string Kind,
    Func<PermissionRequest, PermissionContext, bool>? Match,
    PermissionVerdict Verdict,
    IReadOnlyList<string>? Styles = null)
{
    public bool Applies(PermissionRequest request, PermissionContext context) =>
        string.Equals(request.Kind, Kind, StringComparison.Ordinal)
        && (Styles is null || Styles.Contains(context.SessionStyle, StringComparer.OrdinalIgnoreCase))
        && (Match is null || Match(request, context));
}

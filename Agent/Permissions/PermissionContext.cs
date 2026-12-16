using Core.Agent.Hooks;

namespace Core.Agent.Permissions;

/// <summary>
/// The session facts that permission rules match against.
/// </summary>
/// <param name="SessionStyle">The recovery session style, <c>oneshot</c> or <c>interactive</c>.</param>
/// <param name="IsInteractive">True when a user can answer an approval prompt.</param>
/// <param name="CallerDirectory">The directory the user ran <c>az</c> from.</param>
/// <param name="ToolOutputDirectory">Where the runtime saves tool results above its size limit.</param>
/// <param name="FailedCommandFiles">The files that the failed command names.</param>
internal sealed record PermissionContext(
    string SessionStyle,
    bool IsInteractive,
    string CallerDirectory,
    string ToolOutputDirectory,
    FailedCommandFiles? FailedCommandFiles);

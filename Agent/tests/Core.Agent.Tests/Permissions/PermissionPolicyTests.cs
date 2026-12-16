using Core.Agent.Hooks;
using Core.Agent.Permissions;
using GitHub.Copilot;

namespace Core.Agent.Tests.Permissions;

/// <summary>
/// Unit tests for <see cref="PermissionPolicy"/>: each rule, the Deny, Ask, Allow order,
/// and Ask becoming Deny when the session is not interactive.
/// </summary>
public sealed class PermissionPolicyTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("azclips-permissions-").FullName;
    private string Caller => Path.Combine(_root, "work");
    private string ToolOutput => Path.Combine(_root, "home", "agent", "tool-output");

    public PermissionPolicyTests()
    {
        Directory.CreateDirectory(Caller);
        Directory.CreateDirectory(ToolOutput);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private PermissionContext Context(bool interactive, FailedCommandFiles? files = null) =>
        new(interactive ? "interactive" : "oneshot", interactive, Caller, ToolOutput, files);

    private static PermissionVerdict Evaluate(PermissionRequest request, PermissionContext context) =>
        PermissionPolicy.Evaluate(request, context);

#pragma warning disable GHCP001 // Type is for evaluation purposes only and is subject to change or removal in future updates. Suppress this diagnostic to proceed.
    private static PermissionRequestRead Read(string path, string? resolved = null, bool bypass = false) =>
        new() { Path = path, ResolvedPath = resolved, Intention = "read", RequestSandboxBypass = bypass };
#pragma warning restore GHCP001 // Type is for evaluation purposes only and is subject to change or removal in future updates. Suppress this diagnostic to proceed.

    private static PermissionRequestUrl Url(string url, string? redirectedFrom = null) =>
        new() { Url = url, RedirectedFrom = redirectedFrom, Intention = "fetch" };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Memory_extension_and_workflow_requests_are_denied_in_every_style(bool interactive)
    {
        var context = Context(interactive);
        Assert.Equal(PermissionVerdict.Deny, Evaluate(new PermissionRequestMemory { Subject = "s", Fact = "f" }, context));
        Assert.Equal(PermissionVerdict.Deny, Evaluate(new PermissionRequestExtensionManagement { ExtensionName = "e", Operation = "install" }, context));
        Assert.Equal(PermissionVerdict.Deny, Evaluate(new PermissionRequestExtensionPermissionAccess { ExtensionName = "e", Capabilities = [] }, context));
        Assert.Equal(PermissionVerdict.Deny, Evaluate(new PermissionRequestExtensionEnvAccess { ExtensionName = "e", EnvironmentVariables = [] }, context));
        Assert.Equal(PermissionVerdict.Deny, Evaluate(new PermissionRequestWorkflow { Name = "w", Operation = new WorkflowPermissionOperation("run"), ApprovalKey = "k", CanPersistApproval = false, Description = "d", Phases = [] }, context));
    }

    [Theory]
    [InlineData("get_command", "Allow")]
    [InlineData("find_resources", "Allow")]
    [InlineData("list_commands", "Allow")]
    [InlineData("propose_plan", "Deny")]
    public void Only_read_only_cache_tools_are_allowed_without_a_prompt(string tool, string oneshot)
    {
        var request = new PermissionRequestCustomTool { ToolName = tool, ToolDescription = "t" };
        Assert.Equal(Enum.Parse<PermissionVerdict>(oneshot), Evaluate(request, Context(interactive: false)));
    }

    [Fact]
    public void Reads_under_the_caller_directory_and_the_tool_output_directory_are_allowed()
    {
        var context = Context(interactive: false);
        Assert.Equal(PermissionVerdict.Allow, Evaluate(Read(Path.Combine(Caller, "params.json")), context));
        Assert.Equal(PermissionVerdict.Allow, Evaluate(Read(Path.Combine(Caller, "sub", "main.bicep")), context));
        Assert.Equal(PermissionVerdict.Allow, Evaluate(Read(Caller), context));
        Assert.Equal(PermissionVerdict.Allow, Evaluate(Read(Path.Combine(ToolOutput, "copilot-tool-output-1.txt")), context));
    }

    [Theory]
    [InlineData(false, "Deny")]
    [InlineData(true, "Ask")]
    public void Reads_outside_those_directories_ask_or_are_denied_by_style(bool interactive, string verdict)
    {
        var expected = Enum.Parse<PermissionVerdict>(verdict);
        var context = Context(interactive);
        Assert.Equal(expected, Evaluate(Read(Path.Combine(_root, "secret.txt")), context));
        // A sibling whose name starts with the caller directory's name is not under it.
        Assert.Equal(expected, Evaluate(Read(Caller + "-other" + Path.DirectorySeparatorChar + "a.txt"), context));
        // ".." that leaves the directory is resolved before the check.
        Assert.Equal(expected, Evaluate(Read(Path.Combine(Caller, "..", "secret.txt")), context));
        // A relative path would be read from the agent's own directory.
        Assert.Equal(expected, Evaluate(Read("params.json"), context));
    }

    [Fact]
    public void The_resolved_path_decides_and_a_sandbox_bypass_is_never_allowed()
    {
        var context = Context(interactive: false);
        // A link inside the caller directory that resolves outside it.
        Assert.Equal(PermissionVerdict.Deny,
            Evaluate(Read(Path.Combine(Caller, "link.txt"), resolved: Path.Combine(_root, "secret.txt")), context));
        Assert.Equal(PermissionVerdict.Deny, Evaluate(Read(Path.Combine(Caller, "a.txt"), bypass: true), context));
    }

    [Fact]
    public void A_file_that_the_failed_command_names_is_allowed_outside_the_caller_directory()
    {
        var elsewhere = Path.Combine(_root, "templates");
        Directory.CreateDirectory(elsewhere);
        var template = Path.Combine(elsewhere, "web-app.bicep");
        File.WriteAllText(template, "param name string");
        var files = FailedCommandFiles.From("deployment group create --template-file ../templates/web-app.bicep", Caller);

        Assert.Equal(PermissionVerdict.Allow, Evaluate(Read(template), Context(interactive: false, files)));
        Assert.Equal(PermissionVerdict.Deny, Evaluate(Read(Path.Combine(elsewhere, "other.bicep")), Context(interactive: false, files)));
        // A link whose resolved path is the named file is allowed; a named link resolving elsewhere is not.
        Assert.Equal(PermissionVerdict.Allow,
            Evaluate(Read(Path.Combine(elsewhere, "alias.bicep"), resolved: template), Context(interactive: false, files)));
        Assert.Equal(PermissionVerdict.Deny,
            Evaluate(Read(template, resolved: Path.Combine(_root, "secret.txt")), Context(interactive: false, files)));
    }

    [Fact]
    public void Reads_under_a_caller_directory_that_is_a_file_system_root_are_allowed()
    {
        var root = Path.GetPathRoot(_root)!;
        var context = new PermissionContext("oneshot", IsInteractive: false, root, ToolOutput, null);
        Assert.Equal(PermissionVerdict.Allow, Evaluate(Read(Path.Combine(_root, "template.bicep")), context));
    }

    [Theory]
    [InlineData("https://learn.microsoft.com/en-us/cli/azure/vm", null, false, "Allow")]
    [InlineData("https://LEARN.microsoft.com/en-us/rest/api/compute", null, false, "Allow")]
    [InlineData("http://learn.microsoft.com/en-us/cli/azure/vm", null, false, "Deny")]
    [InlineData("https://learn.microsoft.com.example.com/x", null, false, "Deny")]
    [InlineData("https://example.com/learn.microsoft.com", null, false, "Deny")]
    [InlineData("https://learn.microsoft.com/x", "https://example.com/redirect", false, "Deny")]
    [InlineData("https://example.com/x", "https://learn.microsoft.com/x", false, "Deny")]
    [InlineData("https://example.com/x", null, true, "Ask")]
    [InlineData("https://learn.microsoft.com/x", null, true, "Allow")]
    public void Only_https_learn_microsoft_com_is_fetched_without_a_prompt(
        string url, string? redirectedFrom, bool interactive, string expected) =>
        Assert.Equal(Enum.Parse<PermissionVerdict>(expected), Evaluate(Url(url, redirectedFrom), Context(interactive)));

    [Theory]
    [InlineData(false, "Deny")]
    [InlineData(true, "Ask")]
    public void Requests_no_rule_covers_ask_or_are_denied_by_style(bool interactive, string verdict)
    {
        var expected = Enum.Parse<PermissionVerdict>(verdict);
        var context = Context(interactive);
        Assert.Equal(expected, Evaluate(new PermissionRequestShell { FullCommandText = "ls", Intention = "list", CanOfferSessionApproval = false, Commands = [], HasWriteFileRedirection = false, PossiblePaths = [], PossibleUrls = [] }, context));
        Assert.Equal(expected, Evaluate(new PermissionRequestWrite { FileName = Path.Combine(Caller, "a.txt"), Diff = "", Intention = "write", CanOfferSessionApproval = false }, context));
        Assert.Equal(expected, Evaluate(new PermissionRequestMcp { ServerName = "s", ToolName = "t", ToolTitle = "t", ReadOnly = true }, context));
        Assert.Equal(expected, Evaluate(new PermissionRequestHook { ToolName = "bash" }, context));
    }

    [Fact]
    public void Deny_wins_over_allow_and_ask_wins_over_allow()
    {
        var request = Read(Path.Combine(Caller, "a.txt"));
        var interactive = Context(interactive: true);
        AgentPermissionRule Rule(PermissionVerdict verdict) => new("read", null, verdict);

        Assert.Equal(PermissionVerdict.Deny,
            PermissionPolicy.Evaluate([Rule(PermissionVerdict.Allow), Rule(PermissionVerdict.Deny)], request, interactive));
        Assert.Equal(PermissionVerdict.Ask,
            PermissionPolicy.Evaluate([Rule(PermissionVerdict.Allow), Rule(PermissionVerdict.Ask)], request, interactive));
        Assert.Equal(PermissionVerdict.Allow,
            PermissionPolicy.Evaluate([Rule(PermissionVerdict.Allow)], request, interactive));
    }

    [Fact]
    public void A_rule_limited_to_some_styles_applies_only_in_those_styles()
    {
        var rules = new[] { new AgentPermissionRule("url", null, PermissionVerdict.Allow, Styles: ["interactive"]) };
        var request = Url("https://example.com/x");

        Assert.Equal(PermissionVerdict.Allow, PermissionPolicy.Evaluate(rules, request, Context(interactive: true)));
        Assert.Equal(PermissionVerdict.Deny, PermissionPolicy.Evaluate(rules, request, Context(interactive: false)));
    }

    [Fact]
    public void Every_rule_names_a_kind_that_the_sdk_sends()
    {
        var kinds = typeof(PermissionRequest).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(PermissionRequest)) && !type.IsAbstract)
            .Select(type => ((PermissionRequest)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type)).Kind)
            .ToHashSet(StringComparer.Ordinal);

        Assert.All(PermissionPolicy.Rules, rule => Assert.Contains(rule.Kind, kinds));
    }
}

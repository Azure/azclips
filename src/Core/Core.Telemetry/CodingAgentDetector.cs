// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

namespace Core.Telemetry;

public static class CodingAgentDetector
{
    // Emitted when no known agent marker is detected, so new human traffic is
    // distinguishable from older builds that did not send codingAgent at all.
    public const string None = "none";

    // Agent names and ordering follow Aspire's CodingAgentDetector:
    // https://github.com/microsoft/aspire/blob/005375592f33f7796fab23e813dacafa54d1947a/src/Aspire.Cli/Telemetry/CodingAgentDetector.cs
    private static readonly Rule[] Rules =
    [
        new("cowork", ["CLAUDE_CODE_IS_COWORK"]),
        new("claude", ["CLAUDECODE", "CLAUDE_CODE", "CLAUDE_CODE_ENTRYPOINT"]),
        new("cursor", ["CURSOR_EDITOR", "CURSOR_AI", "CURSOR_TRACE_ID", "CURSOR_AGENT"]),
        new("gemini", ["GEMINI_CLI"]),
        new("copilot-cli", ["COPILOT_CLI", "GITHUB_COPILOT_CLI_MODE", "GH_COPILOT_WORKING_DIRECTORY",
            "COPILOT_MODEL", "COPILOT_ALLOW_ALL", "COPILOT_GITHUB_TOKEN"]),
        new("copilot-app", ["AI_AGENT"], "github_copilot_app_agent"),
        new("copilot-vscode", ["AI_AGENT"], "github_copilot_vscode_agent"),
        new("copilot-vscode", ["COPILOT_AGENT"]),
        new("codex", ["CODEX_CLI", "CODEX_SANDBOX", "CODEX_CI", "CODEX_THREAD_ID"]),
        new("aider", ["OR_APP_NAME"], "Aider"),
        new("plandex", ["OR_APP_NAME"], "plandex"),
        new("amp", ["AMP_HOME"]),
        new("qwen", ["QWEN_CODE"]),
        new("droid", ["DROID_CLI"]),
        new("opencode", ["OPENCODE_AI"]),
        new("opencode", ["OPENCODE"], "1"),
        new("opencode", ["OPENCODE_PID"], AllowEmpty: true),
        new("zed", ["ZED_ENVIRONMENT", "ZED_TERM"]),
        new("kimi", ["KIMI_CLI"]),
        new("openhands", ["OR_APP_NAME"], "OpenHands"),
        new("goose", ["GOOSE_TERMINAL", "GOOSE_PROVIDER"]),
        new("cline", ["CLINE_TASK_ID"]),
        new("roo", ["ROO_CODE_TASK_ID"]),
        new("windsurf", ["WINDSURF_SESSION"]),
        new("replit", ["REPL_ID"]),
        new("augment", ["AUGMENT_AGENT"]),
        new("antigravity", ["ANTIGRAVITY_AGENT"]),
        new("generic_agent", ["AGENT_CLI"]),
    ];

    // Runs every rule rather than stopping at the first match, since more than
    // one agent's markers can legitimately be present at once (e.g. a wrapper
    // CLI running inside an editor).
    public static string? Detect(Func<string, string?> getEnvironmentVariable)
    {
        List<string> agents = [];
        foreach (var rule in Rules)
        {
            if (rule.Variables.Any(variable => Matches(rule, getEnvironmentVariable(variable))) &&
                !agents.Contains(rule.Agent, StringComparer.Ordinal))
            {
                agents.Add(rule.Agent);
            }
        }

        return agents.Count == 0 ? null : string.Join(", ", agents);
    }

    // Three cases: exact value (OR_APP_NAME == "Aider"), non-empty (CLAUDECODE
    // set to anything), or just present (OPENCODE_PID, AllowEmpty).
    private static bool Matches(Rule rule, string? value) =>
        rule.ExpectedValue is { } expected
            ? string.Equals(value, expected, StringComparison.OrdinalIgnoreCase)
            : value is not null && (rule.AllowEmpty || value.Length > 0);

    private sealed record Rule(
        string Agent,
        string[] Variables,
        string? ExpectedValue = null,
        bool AllowEmpty = false);
}

using System.Diagnostics;
using Tests.Recording;
using Tests.Common.Utilities;

namespace Scenario.Tests;

internal sealed record ScriptRunResult(int ExitCode, string StdOut, string StdErr, int EntriesConsumed, int EntriesTotal);

/// <summary>
/// Runs a scenario script in a real shell (pwsh for .ps1, bash for .sh) against the built az
/// binary, with the recording hook active. The environment layer gives each run an isolated
/// azclips home (via AZCLIPS_HOME) seeded with a placeholder profile, plus a private copy of
/// the recording so the consumption ledger never touches the committed file. Explicit Live
/// instead inherits the real home/auth environment and never opens or copies the recording.
/// </summary>
internal static class ScriptScenarioRunner
{
#if DEBUG
    private const string BuildConfiguration = "Debug";
#else
    private const string BuildConfiguration = "Release";
#endif

    public static ScriptRunResult Run(string scriptName, string recordingPath)
    {
        var repoRoot = RepoLocator.GetRepoRoot();
        var scriptPath = Path.Combine(repoRoot, "tests", "Scenario.Tests", "Scripts", scriptName);
        if (!File.Exists(scriptPath))
        {
            throw new FileNotFoundException($"Scenario script not found: {scriptPath}");
        }

        // Record historically replays script fixtures. Only explicit Live opts into real execution.
        if (RecorderModeResolver.FromEnvironment() == RecorderMode.Live)
        {
            return Execute(CreateStartInfo(repoRoot, scriptName, scriptPath, RecorderMode.Live), scriptName, RecorderMode.Live);
        }

        var home = Path.Combine(Path.GetTempPath(), "azclips-scenario-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);
        try
        {
            var recordingCopy = Path.Combine(home, "recording.json");
            File.Copy(recordingPath, recordingCopy);
            SeedPlaybackProfile(home);

            return Execute(CreateStartInfo(repoRoot, scriptName, scriptPath, RecorderMode.Playback, home),
                scriptName, RecorderMode.Playback, recordingCopy);
        }
        finally
        {
            try { Directory.Delete(home, recursive: true); } catch { }
        }
    }

    private static ProcessStartInfo CreateStartInfo(string repoRoot, string scriptName, string scriptPath, RecorderMode mode, string? playbackHome = null)
    {
        var (shell, arguments) = scriptName.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
            ? ("pwsh", new[] { "-NoProfile", "-File", scriptPath })
            : (ResolveBash(), [scriptPath]);
        var psi = new ProcessStartInfo
        {
            FileName = shell,
            WorkingDirectory = repoRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }
        psi.Environment["AZCLIPS_TEST_AZ"] = ResolveCliBinary(repoRoot).Replace('\\', '/');
        ConfigureRecordingEnvironment(psi, mode, playbackHome);
        return psi;
    }

    // Kept separate so the Live environment contract can be tested without launching a shell or Azure.
    internal static void ConfigureRecordingEnvironment(ProcessStartInfo psi, RecorderMode mode, string? playbackHome = null)
    {
        if (mode == RecorderMode.Live)
        {
            // Inherit AZCLIPS_HOME and credentials; do not seed a fake profile or inject a recorder.
            psi.Environment.Remove(RecordingHook.RecordingPathVariable);
            psi.Environment[RecorderModeResolver.EnvironmentVariable] = nameof(RecorderMode.Live);
            return;
        }

        ArgumentNullException.ThrowIfNull(playbackHome);
        psi.Environment["AZCLIPS_HOME"] = playbackHome.Replace('\\', '/');
        psi.Environment[RecordingHook.RecordingPathVariable] = Path.Combine(playbackHome, "recording.json").Replace('\\', '/');
        psi.Environment["DOTNET_STARTUP_HOOKS"] = typeof(RecordingHook).Assembly.Location;
        psi.Environment.Remove(RecorderModeResolver.EnvironmentVariable);
    }

    private static ScriptRunResult Execute(ProcessStartInfo psi, string scriptName, RecorderMode mode, string? recordingCopy = null)
    {
        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start {psi.FileName}.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        // Real provisioning takes longer than replaying a fixture.
        var timeout = mode == RecorderMode.Live ? TimeSpan.FromMinutes(30) : TimeSpan.FromMinutes(2);
        if (!process.WaitForExit((int)timeout.TotalMilliseconds))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"Scenario script {scriptName} did not finish within {timeout.TotalMinutes} minutes.");
        }

        return new ScriptRunResult(
            process.ExitCode,
            stdout.GetAwaiter().GetResult(),
            stderr.GetAwaiter().GetResult(),
            mode == RecorderMode.Live ? 0 : new ConsumptionLedger(recordingCopy! + ".consumed").Read().Count,
            mode == RecorderMode.Live ? 0 : SessionRecord.Load(recordingCopy!).Entries.Count);
    }

    // On Windows, PATH's bash is often the System32 WSL relay, which fails without a distro.
    // Git's bash is present wherever the repo was cloned, so prefer it; null means no usable
    // bash, and bash scenarios skip instead of failing.
    internal static string? TryResolveBash()
    {
        if (!OperatingSystem.IsWindows())
        {
            return "bash";
        }

        string?[] roots =
        [
            Environment.GetEnvironmentVariable("ProgramFiles"),
            Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
            Environment.GetEnvironmentVariable("LocalAppData") is { } local ? Path.Combine(local, "Programs") : null,
        ];
        foreach (var root in roots)
        {
            if (root is not null && Path.Combine(root, "Git", "bin", "bash.exe") is var candidate && File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    private static string ResolveBash()
        => TryResolveBash()
           ?? throw new InvalidOperationException("No usable bash found; on Windows only Git's bash works, the System32 relay needs WSL.");

    private static void SeedPlaybackProfile(string home)
    {
        File.WriteAllText(Path.Combine(home, "profiles.json"), """
            {
              "playback": {
                "name": "playback",
                "tenantId": "00000000-0000-0000-0000-000000000000",
                "subscriptionId": "00000000-0000-0000-0000-000000000000",
                "cloudName": "AzureCloud",
                "authMethod": 0,
                "userPrincipalName": "playback@example.com"
              }
            }
            """);
        File.WriteAllText(Path.Combine(home, "active-profile"), "playback");
    }

    private static string ResolveCliBinary(string repoRoot)
    {
        var binary = Path.Combine(
            repoRoot, "artifacts", BuildConfiguration, "Core.Cli",
            OperatingSystem.IsWindows() ? "az.exe" : "az");
        return File.Exists(binary)
            ? binary
            : throw new InvalidOperationException($"CLI binary not found: {binary}. Run `dotnet build azclips.slnx` first.");
    }
}

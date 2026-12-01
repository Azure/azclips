using Tests.Common.Recording;
using Tests.Recording;

namespace Scenario.Tests;

/// <summary>
/// The vm create scenario as a user would run it: a script in a real shell, spawning the real
/// az binary per command, the resource group's name flowing into vm create through a shell
/// variable. Both scripts replay the committed recording end to end without credentials.
/// </summary>
[Collection("Scenario Tests")]
public class VmCreateScriptScenarioTests
{
    private static string RecordingPath
        => SessionRecordFiles.GetPath(typeof(VmCreateScenarioTests), "CreatesVirtualMachine");

    [PlaybackFact]
    public void PowerShellScript_ReplaysTheWholeRecording()
    {
        var result = ScriptScenarioRunner.Run("vm-create.ps1", RecordingPath);

        Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}\n{result.StdOut}\n{result.StdErr}");
        Assert.Contains("created scenario-vm in scenario-vm-rg: Succeeded", result.StdOut);
        Assert.Equal(result.EntriesTotal, result.EntriesConsumed);
    }

    [BashFact]
    public void BashScript_ReplaysTheWholeRecording()
    {
        var result = ScriptScenarioRunner.Run("vm-create.sh", RecordingPath);

        Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}\n{result.StdOut}\n{result.StdErr}");
        Assert.Contains("created scenario-vm in scenario-vm-rg: Succeeded", result.StdOut);
        Assert.Equal(result.EntriesTotal, result.EntriesConsumed);
    }

    [DebugArtifactsFact]
    public void ModuleScript_ReplaysTheWholeRecording()
    {
        var result = ScriptScenarioRunner.Run("vm-create-module.ps1", RecordingPath);

        Assert.True(result.ExitCode == 0, $"exit {result.ExitCode}\n{result.StdOut}\n{result.StdErr}");
        Assert.Contains("created scenario-vm in scenario-vm-rg: Succeeded", result.StdOut);
        Assert.Equal(result.EntriesTotal, result.EntriesConsumed);
    }

    private class PlaybackFactAttribute : FactAttribute
    {
        public PlaybackFactAttribute()
        {
            // These fixed playback scripts use placeholder subscriptions and have no resource cleanup.
            // Do not mistake replay success for Live coverage or send them to a real subscription.
            if (RecorderModeResolver.FromEnvironment() == RecorderMode.Live)
            {
                Skip = "Playback-only VM script fixture: placeholder subscription and no live cleanup.";
            }
        }
    }

    private sealed class BashFactAttribute : PlaybackFactAttribute
    {
        public BashFactAttribute()
        {
            if (ScriptScenarioRunner.TryResolveBash() is null)
            {
                Skip = "No usable bash on this machine; on Windows the System32 relay needs WSL, only Git's bash works.";
            }
        }
    }

    private sealed class DebugArtifactsFactAttribute : PlaybackFactAttribute
    {
        public DebugArtifactsFactAttribute()
        {
#if !DEBUG
            // The injected hook assembly would be a Release build loading beside the
            // Debug assemblies the manifests reference; mixed identities break the import.
            Skip = "The dev module manifests hard-code artifacts/Debug paths, so the module "
                + "scenario only runs from a Debug test build.";
            return;
#endif
            var debugCore = Path.Combine(global::Tests.Common.Utilities.RepoLocator.GetRepoRoot(), "artifacts", "Debug", "Core");
            if (!Directory.Exists(debugCore))
            {
                Skip = "The dev module manifests hard-code artifacts/Debug paths, so importing them "
                    + "needs a Debug build; this environment only has another configuration.";
            }
        }
    }
}

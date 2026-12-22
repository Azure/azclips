// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Runtime.Loader;

// The runtime requires the startup hook type in the global namespace. Injected into a spawned az
// via DOTNET_STARTUP_HOOKS, so the product carries no benchmark awareness; the hook does nothing
// at all unless the login benchmark environment variable is set.
internal static class StartupHook
{
    public static void Initialize()
    {
        if (!Benchmark.LoginHook.LoginBenchmarkHook.IsEnabled)
        {
            return;
        }

        Benchmark.LoginHook.LoginBenchmarkHook.ExitIfTelemetryUploader();

        // The host resolves this assembly's dependencies from its own app base first; anything
        // missing there (Tests.Common) is served from this directory.
        var hookDirectory = Path.GetDirectoryName(typeof(StartupHook).Assembly.Location)!;
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            var candidate = Path.Combine(hookDirectory, name.Name + ".dll");
            return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
        };

        Benchmark.LoginHook.LoginBenchmarkHook.TryRegister();
    }
}

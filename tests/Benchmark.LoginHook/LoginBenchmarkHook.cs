// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Authentication;
using Core.DependencyInjection;
using Core.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common.Stubs;

namespace Benchmark.LoginHook;

/// <summary>
/// Makes a real login run with every external call answered in-process, so the process's wall
/// clock is client time: no Entra ID, no ARM, no user wait. Everything else (startup, argument
/// parsing, extension loading, our MSAL setup and token cache, tenant and subscription logic,
/// profile persistence, telemetry, output) runs exactly as it does for a user.
/// </summary>
public static class LoginBenchmarkHook
{
    /// <summary>Set to any value to activate the hook.</summary>
    public const string EnableVariable = "AZCLIPS_BENCH_LOGIN";

    /// <summary>Optional directory for this run's trace files, kept off the upload queue.</summary>
    public const string TraceDirectoryVariable = "AZCLIPS_BENCH_TRACE_DIR";

    /// <summary>
    /// Set to keep MSAL's caches in a plaintext file in the home folder. For macOS, where Keychain
    /// records are keyed by name rather than path, so a fresh home cannot isolate them and every run
    /// would read and write the developer's real Keychain.
    /// </summary>
    public const string PlaintextCacheVariable = "AZCLIPS_BENCH_PLAINTEXT_CACHE";

    public static bool IsEnabled => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(EnableVariable));

    /// <summary>
    /// Each login ends by spawning a detached <c>az --upload-telemetry</c>, which inherits this
    /// environment and so loads this hook too. The spawn stays in the measurement because users pay
    /// for it, but the upload runs after az exits and would only compete with the next iteration for
    /// CPU. Traces are redirected away from the upload queue, so it has nothing to send anyway.
    /// </summary>
    public static void ExitIfTelemetryUploader()
    {
        if (Environment.GetCommandLineArgs().Contains("--upload-telemetry"))
        {
            Environment.Exit(0);
        }
    }

    public static void TryRegister()
    {
        if (!IsEnabled)
        {
            return;
        }

        var identity = FakeEntraIdentity.Default;
        var entra = new FakeEntraHttpClientFactory(identity);
        var traceDirectory = Environment.GetEnvironmentVariable(TraceDirectoryVariable);

        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(PlaintextCacheVariable)))
        {
            MsalTokenCacheFactory.ForcePlaintextForTests = true;
        }

        AzclipsServiceProvider.OverrideRegistration(services =>
        {
            // Entra ID: the real MSAL and MsalAuthService, with only MSAL's transport replaced.
            services.AddSingleton(sp => new MsalClientOptions(sp.GetRequiredService<IPersistenceStore>())
            {
                HttpClientFactory = entra,
            });

            // ARM: the real SubscriptionService over a canned subscription lookup.
            services.AddSingleton<ISubscriptionService>(sp => new SubscriptionService(
                new HttpClient(new FakeArmSubscriptionHandler(identity)),
                sp.GetRequiredService<ILoggingService>()));

            // Anything else built through IHttpClientFactory fails the run instead of reaching Azure.
            services.ConfigureHttpClientDefaults(client =>
                client.ConfigurePrimaryHttpMessageHandler(() => new BlockedNetworkHandler()));

            // Traces stay with the benchmark: the uploader only reads the home trace directory.
            if (!string.IsNullOrWhiteSpace(traceDirectory))
            {
                services.AddSingleton<ITraceDirectoryProvider>(new FixedTraceDirectoryProvider(traceDirectory));
            }
        });
    }

    /// <summary>
    /// Derives from HttpClientHandler, not HttpMessageHandler, because the sensitive client requires
    /// a primary handler whose redirects it can disable.
    /// </summary>
    private sealed class BlockedNetworkHandler : HttpClientHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(
                $"Network request blocked during the login benchmark: {request.Method} {request.RequestUri}. " +
                "Add a canned response for it, or the measurement would include network time.");
    }

    private sealed class FixedTraceDirectoryProvider(string directory) : ITraceDirectoryProvider
    {
        public string GetTraceDirectory()
        {
            Directory.CreateDirectory(directory);
            return directory;
        }
    }
}

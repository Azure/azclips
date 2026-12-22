// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Diagnostics;
using Benchmark.LoginHook;
using Benchmark.Startup;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using Tests.Common.Utilities;

namespace Benchmark.Login;

/// <summary>
/// Shared setup for login client-time benchmarks. Each [Benchmark] spawns the real published az
/// and runs a complete login, with the <see cref="LoginBenchmarkHook"/> startup hook answering
/// Entra ID and ARM in-process. With no network and no user wait left, the process's wall clock
/// is the login's client time (the KR2.1 measure).
/// </summary>
/// <remarks>
/// Unlike <see cref="StartupBenchmarkBase"/>, the command runs to completion: no resolve-only seam.
/// Every iteration gets a fresh home folder, created outside the measured region, so each run is
/// a first-ever login with no profile, token cache or data-boundary cache to reuse. The token cache
/// stays inside that folder on every OS: DPAPI on Windows, the plaintext fallback on Linux (forced
/// with a dead session bus) and on macOS (where Keychain cannot be redirected).
/// </remarks>
public abstract class LoginBenchmarkBase : StartupBenchmarkBase
{
    protected const string TenantId = "11111111-1111-1111-1111-111111111111";
    protected const string SubscriptionId = "33333333-3333-3333-3333-333333333333";

    protected static readonly string[] ServicePrincipalSecretArgs =
    [
        "--service-principal",
        "--client-id", "aaaaaaaa-1111-1111-1111-111111111111",
        "--client-secret", "benchmark-secret",
        "--tenant-id", TenantId,
        "--subscription-id", SubscriptionId,
    ];

    protected static readonly string[] DeviceCodeArgs = ["--use-device-code", "--subscription-id", SubscriptionId];

    // Anything not answered by the hook's fakes goes to a closed local port and fails fast, so a
    // missed network call can never silently add Azure latency to a client-time result. Both cases
    // are set because .NET reads the lowercase names first on Linux, where a CI agent's own proxy
    // settings would otherwise win.
    private const string BlackholeProxy = "http://127.0.0.1:9";
    private static readonly string[] ProxyVariables =
        ["HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "http_proxy", "https_proxy", "all_proxy"];

    private const string BenchmarkTraceFolder = "bench-traces";

    // libsecret records are keyed by attributes, not path, so a fresh home cannot isolate them. A
    // dead session bus makes az take the plaintext fallback in the home folder, as it does on a
    // headless Linux agent, and keeps the developer's keyring untouched.
    private const string DeadSessionBus = "unix:path=/nonexistent/azclips-login-benchmark-bus";

    private string _homesRoot = null!;
    private string? _home;

    [GlobalSetup]
    public void Setup()
    {
        InitializeCommon();
        _homesRoot = Path.Combine(RepoRoot, "artifacts", "Benchmark", "login-homes");
        DirectoryUtils.TryDeleteDirectory(_homesRoot);
        Directory.CreateDirectory(_homesRoot);
        VerifyHook();
    }

    [IterationSetup]
    public void CreateHome()
    {
        _home = Path.Combine(_homesRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_home);
    }

    [IterationCleanup]
    public void DeleteHome()
    {
        if (_home is not null)
        {
            DirectoryUtils.TryDeleteDirectory(_home);
        }
    }

    [GlobalCleanup]
    public void Cleanup() => DirectoryUtils.TryDeleteDirectory(_homesRoot);

    /// <summary>Runs a complete <c>az login</c> in this iteration's fresh home folder.</summary>
    protected void RunLogin(string[] loginArgs) =>
        RunToExit(LoginStartInfo(_home ?? throw new InvalidOperationException("IterationSetup did not create a home folder."), loginArgs));

    /// <summary>
    /// Proves, once per run, that a login completes offline, saves the expected profile and keeps its
    /// traces off the upload queue. Mirrors <c>BenchmarkBase.VerifyAuthFixture</c>: a hook that silently
    /// stopped loading, or a new network call, would otherwise change what is measured without failing.
    /// </summary>
    private void VerifyHook()
    {
        var home = Path.Combine(_homesRoot, "verify");
        Directory.CreateDirectory(home);
        try
        {
            RunToExit(LoginStartInfo(home, ServicePrincipalSecretArgs));

            var profiles = File.ReadAllText(Path.Combine(home, "profiles.json"));
            if (!profiles.Contains(SubscriptionId, StringComparison.OrdinalIgnoreCase) ||
                !profiles.Contains(TenantId, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Login did not save the expected profile (subscription {SubscriptionId}, tenant {TenantId}).");
            }

            var traceFolder = Path.Combine(home, BenchmarkTraceFolder);
            var traces = Directory.Exists(traceFolder)
                ? string.Concat(Directory.GetFiles(traceFolder).Select(File.ReadAllText))
                : string.Empty;
            if (!traces.Contains("CLI.Activity.Root", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"No command trace was written to '{traceFolder}', so the hook's trace redirect did not apply.");
            }

            if (traces.Contains("System.Net.Http.HttpRequestOut", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Login made a real HTTP request; every external call must be answered by the hook.");
            }

            var uploadQueue = Path.Combine(home, "traces");
            if (Directory.Exists(uploadQueue) && Directory.GetFiles(uploadQueue, "traces-*.log").Length > 0)
            {
                throw new InvalidOperationException($"Traces reached the upload queue in '{uploadQueue}'.");
            }

            // A .sig file means the payload went to libsecret or Keychain, which a fresh home folder
            // cannot isolate: iterations would share one cache and write to the developer's store.
            var cacheFiles = Directory.GetFiles(home, "*.*").Select(Path.GetFileName).ToArray();
            if (cacheFiles.Any(name => name!.EndsWith(".sig", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException(
                    $"Login used the OS credential store ({string.Join(", ", cacheFiles)}), so iterations are not isolated.");
            }

            var cache = cacheFiles.Any(name => name!.StartsWith("msal.cache", StringComparison.Ordinal) &&
                                               name.EndsWith(".bin", StringComparison.Ordinal))
                ? "DPAPI-encrypted"
                : "plaintext";
            Console.WriteLine(
                $"[Setup] Login hook verified: completed offline, profile saved, no HTTP, traces off the upload queue, {cache} token cache");
        }
        finally
        {
            DirectoryUtils.TryDeleteDirectory(home);
        }
    }

    private ProcessStartInfo LoginStartInfo(string home, string[] loginArgs)
    {
        var psi = new ProcessStartInfo
        {
            FileName = CliPath(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("login");
        foreach (var a in loginArgs) psi.ArgumentList.Add(a);

        psi.Environment["AZCLIPS_HOME"] = home;
        psi.Environment["DOTNET_STARTUP_HOOKS"] = typeof(LoginBenchmarkHook).Assembly.Location;
        psi.Environment[LoginBenchmarkHook.EnableVariable] = "1";
        psi.Environment[LoginBenchmarkHook.TraceDirectoryVariable] = Path.Combine(home, BenchmarkTraceFolder);
        foreach (var name in ProxyVariables) psi.Environment[name] = BlackholeProxy;
        psi.Environment.Remove("NO_PROXY");
        psi.Environment.Remove("no_proxy");

        if (OperatingSystem.IsLinux())
        {
            psi.Environment["DBUS_SESSION_BUS_ADDRESS"] = DeadSessionBus;
        }
        else if (OperatingSystem.IsMacOS())
        {
            psi.Environment[LoginBenchmarkHook.PlaintextCacheVariable] = "1";
        }
        return psi;
    }
}

/// <summary>Adds P95, the KR2.1 statistic, next to the suite's default columns.</summary>
public sealed class LoginBenchmarkConfig : ManualConfig
{
    public LoginBenchmarkConfig() => AddColumn(StatisticColumn.P95);
}

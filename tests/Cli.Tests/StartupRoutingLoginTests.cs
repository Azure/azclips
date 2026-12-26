// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Core.Abstractions;
using Core.Runtime;
using Core.Runtime.Persistence;
using Core.Telemetry;
using Tests.Common.Stubs;
using Xunit;

namespace Cli.Tests;

/// <summary>
/// A login's startup routing must not use a system-assigned boundary copied from another machine,
/// for example with a VM image; other commands keep using the cached boundary.
/// </summary>
public class StartupRoutingLoginTests
{
    private const string SystemAssignedKey = "managed-identity:msi@";

    // No token, so a fresh lookup can only fail; ARM is never called.
    private sealed class NoTokenAuthService : StubAuthService
    {
        protected override Task<AuthResult> AcquireTokenAsync(
            string[]? scopes, string? tenantId, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthResult
            {
                AccessToken = string.Empty,
                ExpiresOn = DateTimeOffset.UtcNow.AddHours(1),
                Scopes = [],
                TenantId = string.Empty,
            });
    }

    [Theory]
    [InlineData(new[] { "login", "--identity" }, UploadRegion.ROW, false)]
    [InlineData(new[] { "login", "--profile", "mi" }, UploadRegion.ROW, false)]
    [InlineData(new[] { "--debug", "login", "--identity" }, UploadRegion.ROW, false)]
    [InlineData(new[] { "group", "list" }, UploadRegion.EU, true)]
    public async Task ResolveStartupRoutingAsync_LoginDropsTheCopiedSystemAssignedBoundaryFirst(
        string[] args, UploadRegion expected, bool entryKept)
    {
        var home = Path.Combine(Path.GetTempPath(), "azclips-startup-routing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);
        try
        {
            var persistence = new FilePersistenceStore(home);
            var profiles = new ProfileService(new NullLoggingService(), persistence);
            await profiles.SaveAndActivateProfileAsync(new Profile
            {
                Name = "mi",
                TenantId = "",
                SubscriptionId = "00000000-0000-0000-0000-000000000001",
                AuthMethod = AuthMethod.ManagedIdentity,
                ManagedIdentityId = "MSI@",
            });
            // The cache a VM image carried over from a machine whose tenant is in the EU boundary.
            var cachePath = Path.Combine(home, HomePaths.DataBoundaryCacheFileName);
            File.WriteAllText(cachePath, JsonSerializer.Serialize(new Dictionary<string, string> { [SystemAssignedKey] = "EU|2099-01-01T00:00:00.0000000+00:00" }));

            var (_, region, _, _) = await Core.Cli.Program.ResolveStartupRoutingAsync(
                args, new DataBoundaryResolver(persistence, profiles), profiles, new NoTokenAuthService(),
                loggingService: null, CancellationToken.None);

            Assert.Equal(expected, region);
            var cache = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(cachePath));
            Assert.Equal(entryKept, cache!.ContainsKey(SystemAssignedKey));
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }
}

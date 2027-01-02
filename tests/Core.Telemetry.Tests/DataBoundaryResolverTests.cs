// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text;
using System.Text.Json;
using Core.Abstractions;
using Core.Runtime;
using Core.Runtime.Persistence;
using Tests.Common.Stubs;

namespace Core.Telemetry.Tests;

[CollectionDefinition(nameof(DataBoundaryResolverTests), DisableParallelization = true)]
public sealed class DataBoundaryResolverTestsCollection { }

[Collection(nameof(DataBoundaryResolverTests))]
public class DataBoundaryResolverTests
{
    [Theory]
    [InlineData(null, false, null, UploadRegion.ROW)]
    [InlineData("tenant-1", false, null, UploadRegion.ROW)]
    [InlineData("tenant-1", true, "EU", UploadRegion.EU)]
    [InlineData("tenant-1", true, "Global", UploadRegion.ROW)]
    [InlineData("tenant-1", true, null, UploadRegion.EU)]
    [InlineData("tenant-1", true, "APAC", UploadRegion.EU)]
    public async Task ResolveUploadRegionAsync_AppliesPolicyAndCachesOnlyConfirmedBoundaries(
        string? tenant, bool authenticated, string? boundary, UploadRegion expected)
    {
        using var home = new TestHome();
        var lookupCalls = 0;
        var region = await home.Resolver.ResolveUploadRegionAsync(tenant,
            _ => Task.FromResult(authenticated ? JwtForTenant(tenant!) : null),
            (_, _) => { lookupCalls++; return Task.FromResult(boundary); },
            TimeSpan.FromSeconds(1));

        Assert.Equal(expected, region);
        Assert.Equal(authenticated ? 1 : 0, lookupCalls);
        if (tenant is not null)
            Assert.Equal(boundary is "EU" or "Global" ? boundary : null, await home.Cache.GetAsync(tenant));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task ResolveAsync_NoTenant_SkipsProviders(string? tenant)
    {
        using var home = new TestHome();
        var result = await home.Resolver.ResolveAsync(tenant,
            _ => throw new InvalidOperationException("Token must not be requested."),
            (_, _) => throw new InvalidOperationException("Boundary must not be requested."),
            TimeSpan.FromSeconds(1));
        Assert.Equal(DataBoundaryOutcome.TenantUnavailable, result.Outcome);
        Assert.Null(result.Boundary);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid-token")]
    public async Task ResolveAsync_InvalidToken_IsAuthenticationUnavailable(string? token)
    {
        using var home = new TestHome();
        var result = await home.Resolver.ResolveAsync("tenant-1",
            _ => Task.FromResult(token),
            (_, _) => throw new InvalidOperationException("Boundary must not be requested."),
            TimeSpan.FromSeconds(1));
        Assert.Equal(DataBoundaryOutcome.AuthenticationUnavailable, result.Outcome);
        Assert.Null(result.Boundary);
        Assert.Null(await home.Cache.GetAsync("tenant-1"));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("default")]
    [InlineData("verbose")]
    public async Task ResolveAsync_InvalidToken_ReportsOnlyToVerbose(string logging)
    {
        using var home = new TestHome(logging == "none" ? null : new ScopedLoggingService());
        using var error = new StringWriter();
        var originalError = Console.Error;
        DataBoundaryResolution result;
        try
        {
            Console.SetError(error);
            using var scope = logging == "verbose"
                ? ScopedLoggingService.UseScope(new ConsoleLoggingService())
                : null;
            result = await home.Resolver.ResolveAsync("tenant-1",
                _ => Task.FromResult<string?>("non-matching-recording-token"),
                (_, _) => throw new InvalidOperationException("Boundary must not be requested."),
                TimeSpan.FromSeconds(1));
        }
        finally
        {
            Console.SetError(originalError);
        }

        Assert.Equal(DataBoundaryOutcome.AuthenticationUnavailable, result.Outcome);
        Assert.Null(result.Boundary);
        if (logging == "verbose")
        {
            Assert.Contains("VERBOSE: [DataBoundaryResolver] AuthenticationUnavailable: Missing or non-matching token.", error.ToString());
            Assert.DoesNotContain("DEBUG:", error.ToString());
        }
        else
        {
            Assert.Empty(error.ToString());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResolveAsync_TokenFailureOrTimeout_IsAuthenticationUnavailable(bool timeout)
    {
        using var home = new TestHome();
        var result = await home.Resolver.ResolveAsync("tenant-1",
            async ct =>
            {
                if (timeout)
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                throw new InvalidOperationException("Authentication failed.");
            },
            (_, _) => throw new InvalidOperationException("Boundary must not be requested."),
            TimeSpan.FromMilliseconds(20));
        Assert.Equal(DataBoundaryOutcome.AuthenticationUnavailable, result.Outcome);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Unknown")]
    [InlineData("APAC")]
    public async Task ResolveAsync_UnconfirmedResponse_IsBoundaryUnavailableAndNotCached(string? boundary)
    {
        using var home = new TestHome();
        var result = await home.Resolver.ResolveAsync("tenant-1",
            _ => Task.FromResult<string?>(JwtForTenant("tenant-1")),
            (_, _) => Task.FromResult(boundary),
            TimeSpan.FromSeconds(1));
        Assert.Equal(DataBoundaryOutcome.BoundaryUnavailable, result.Outcome);
        Assert.Null(result.Boundary);
        Assert.Null(await home.Cache.GetAsync("tenant-1"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResolveAsync_BoundaryFailureOrTimeout_UsesSameOutcome(bool timeout)
    {
        using var home = new TestHome();
        var result = await home.Resolver.ResolveAsync("tenant-1",
            _ => Task.FromResult<string?>(JwtForTenant("tenant-1")),
            async (_, ct) =>
            {
                if (timeout)
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                throw new HttpRequestException("Boundary request failed.");
            },
            TimeSpan.FromMilliseconds(20));
        Assert.Equal(DataBoundaryOutcome.BoundaryUnavailable, result.Outcome);
        Assert.Null(result.Boundary);
        Assert.Null(await home.Cache.GetAsync("tenant-1"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResolveAsync_CallerCancellation_Propagates(bool duringBoundary)
    {
        using var home = new TestHome();
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            home.Resolver.ResolveAsync("tenant-1",
                _ =>
                {
                    if (!duringBoundary) cts.Cancel();
                    return Task.FromResult<string?>(JwtForTenant("tenant-1"));
                },
                (_, _) =>
                {
                    cts.Cancel();
                    return Task.FromResult<string?>("EU");
                },
                TimeSpan.FromSeconds(1), cts.Token));
        Assert.Null(await home.Cache.GetAsync("tenant-1"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Unknown")]
    [InlineData("APAC")]
    public async Task ResolveAsync_InvalidCachedBoundary_IsRefreshed(string cached)
    {
        using var home = new TestHome();
        WriteCache(home.Path, new Dictionary<string, string> { ["tenant-1"] = cached });
        var called = false;
        var result = await home.Resolver.ResolveAsync("tenant-1",
            _ => Task.FromResult<string?>(JwtForTenant("tenant-1")),
            (_, _) => { called = true; return Task.FromResult<string?>("global"); },
            TimeSpan.FromSeconds(1));
        Assert.True(called);
        Assert.Equal(new DataBoundaryResolution("Global", DataBoundaryOutcome.Confirmed), result);
        Assert.Equal("Global", await home.Cache.GetAsync("tenant-1"));
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("APAC")]
    public async Task Cache_RejectsUnconfirmedBoundaries(string boundary)
    {
        using var home = new TestHome();
        await Assert.ThrowsAsync<ArgumentException>(() => home.Cache.SetAsync("tenant-1", boundary));
        Assert.Null(await home.Cache.GetAsync("tenant-1"));
    }

    [Fact]
    public async Task ResolveAsync_ReturnsCachedBoundary_WithoutCallingProviders()
    {
        using var home = new TestHome();
        WriteCache(home.Path, new Dictionary<string, string> { ["tenant-1"] = "EU" });
        var tokenCalled = false;
        var boundaryCalled = false;

        var resolution = await home.Resolver.ResolveAsync(
            "tenant-1",
            _ => { tokenCalled = true; return Task.FromResult<string?>(JwtForTenant("tenant-1")); },
            (_, _) => { boundaryCalled = true; return Task.FromResult<string?>("Global"); },
            TimeSpan.FromSeconds(1));

        Assert.Equal(new DataBoundaryResolution("EU", DataBoundaryOutcome.Confirmed), resolution);
        Assert.False(tokenCalled);
        Assert.False(boundaryCalled);
    }

    [Fact]
    public async Task ResolveAsync_CachesBoundary_WhenTokenTenantMatches()
    {
        using var home = new TestHome();

        var resolution = await home.Resolver.ResolveAsync(
            "tenant-1",
            _ => Task.FromResult<string?>(JwtForTenant("tenant-1")),
            (_, _) => Task.FromResult<string?>("EU"),
            TimeSpan.FromSeconds(1));

        Assert.Equal(new DataBoundaryResolution("EU", DataBoundaryOutcome.Confirmed), resolution);
        Assert.Equal("EU", await home.Cache.GetAsync("tenant-1"));
    }

    [Fact]
    public async Task Cache_PersistsConfirmedBoundaryUnderTheSelectedHome()
    {
        using var home = new TestHome();

        await home.Cache.SetAsync("tenant-1", "eu");

        var cachePath = Path.Combine(home.Path, HomePaths.DataBoundaryCacheFileName);
        Assert.True(File.Exists(cachePath));
        var persisted = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(cachePath));
        Assert.NotNull(persisted);
        Assert.Equal("EU", persisted["tenant-1"]);
    }

    [Theory]
    [InlineData("EU", UploadRegion.EU)]
    [InlineData("Global", UploadRegion.ROW)]
    public async Task ResolveCachedUploadRegion_ReadsProfileAndCacheFromTheSameHome(
        string boundary, UploadRegion expected)
    {
        using var home = new TestHome();
        File.WriteAllText(Path.Combine(home.Path, HomePaths.ActiveProfileFileName), "selected");
        File.WriteAllText(Path.Combine(home.Path, HomePaths.ProfilesFileName),
            JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["selected"] = new { TenantId = "selected-tenant" },
            }));
        WriteCache(home.Path, new Dictionary<string, string> { ["selected-tenant"] = boundary });

        var (tenant, region) = await home.Resolver.ResolveCachedUploadRegionAsync();

        Assert.Equal("selected-tenant", tenant);
        Assert.Equal(expected, region);
    }

    [Fact]
    public async Task ResolveAsync_DoesNotCallBoundaryProvider_WhenTokenTenantDiffers()
    {
        using var home = new TestHome();
        var boundaryCalled = false;

        var resolution = await home.Resolver.ResolveAsync(
            "tenant-1",
            _ => Task.FromResult<string?>(JwtForTenant("tenant-2")),
            (_, _) => { boundaryCalled = true; return Task.FromResult<string?>("EU"); },
            TimeSpan.FromSeconds(1));

        Assert.Equal(new DataBoundaryResolution(null, DataBoundaryOutcome.AuthenticationUnavailable), resolution);
        Assert.False(boundaryCalled);
        Assert.Null(await home.Cache.GetAsync("tenant-1"));
    }

    [Fact]
    public async Task ResolveAndCacheAsync_PreservesBoundaryOnlyCompatibility()
    {
        using var home = new TestHome();
        await home.Cache.SetAsync("tenant-1", "EU");

        var boundary = await home.Resolver.ResolveAndCacheAsync(
            "tenant-1",
            _ => throw new InvalidOperationException("Cached boundaries must not request a token."),
            TimeSpan.FromSeconds(1));

        Assert.Equal("EU", boundary);
        Assert.Null(await home.Resolver.ResolveAndCacheAsync(
            "tenant-2", _ => Task.FromResult<string?>(null), TimeSpan.FromSeconds(1)));
    }

    [Theory]
    [InlineData(null, "managed-identity:msi@")]
    [InlineData("MSI@", "managed-identity:msi@")]
    [InlineData("MSIClient@ABC-123", "managed-identity:msiclient@abc-123")]
    [InlineData("MSIObject@obj-1", "managed-identity:msiobject@obj-1")]
    [InlineData("MSIResource@/subscriptions/s/RG/id", "managed-identity:msiresource@/subscriptions/s/rg/id")]
    public void DataBoundaryKey_ManagedIdentityWithoutTenant_KeysOnTheIdentity(string? identity, string expected)
    {
        var key = DataBoundaryKey.ForProfile(ManagedIdentityProfile(identity));

        // Only the system-assigned key names no machine, so only it expires.
        var lifetime = expected == DataBoundaryKey.SystemAssignedCacheKey
            ? DataBoundaryKey.SystemAssignedLifetime
            : (TimeSpan?)null;
        Assert.Equal(new DataBoundaryKey(expected, null, lifetime), key);
    }

    [Fact]
    public async Task ResolveAsync_SystemAssignedBoundary_ExpiresAfter24Hours()
    {
        using var home = new TestHome();
        var lookups = 0;
        Task<DataBoundaryResolution> Resolve() => home.Resolver.ResolveAsync(ManagedIdentityProfile(null),
            _ => Task.FromResult<string?>("opaque-token"),
            (_, _) => { lookups++; return Task.FromResult<string?>("EU"); },
            TimeSpan.FromSeconds(1));

        await Resolve();
        home.Clock.Advance(TimeSpan.FromHours(23));
        await Resolve();
        Assert.Equal(1, lookups);

        home.Clock.Advance(TimeSpan.FromHours(2));
        var result = await Resolve();

        Assert.Equal(2, lookups);
        Assert.Equal(new DataBoundaryResolution("EU", DataBoundaryOutcome.Confirmed), result);
    }

    [Fact]
    public async Task ResolveAsync_UserAssignedBoundary_DoesNotExpire()
    {
        using var home = new TestHome();
        var lookups = 0;
        Task<DataBoundaryResolution> Resolve() => home.Resolver.ResolveAsync(ManagedIdentityProfile("MSIClient@abc"),
            _ => Task.FromResult<string?>("opaque-token"),
            (_, _) => { lookups++; return Task.FromResult<string?>("EU"); },
            TimeSpan.FromSeconds(1));

        await Resolve();
        home.Clock.Advance(TimeSpan.FromDays(30));
        await Resolve();

        Assert.Equal(1, lookups);
    }

    [Fact]
    public async Task ForgetSystemAssignedIdentityAsync_DropsACopiedEntry_SoTheNextLookupAsksArm()
    {
        // A cache copied with a VM image: the entry was not confirmed by this process.
        using var home = new TestHome();
        await home.Cache.SetAsync(DataBoundaryKey.SystemAssignedCacheKey, "Global", TimeSpan.FromHours(24));
        await home.Cache.SetAsync("managed-identity:msiclient@abc", "Global");
        await home.Cache.SetAsync("tenant-1", "Global");

        await home.Resolver.ForgetSystemAssignedIdentityAsync();
        var result = await home.Resolver.ResolveAsync(ManagedIdentityProfile(null),
            _ => Task.FromResult<string?>("opaque-token"),
            (_, _) => Task.FromResult<string?>("EU"),
            TimeSpan.FromSeconds(1));

        Assert.Equal(new DataBoundaryResolution("EU", DataBoundaryOutcome.Confirmed), result);
        Assert.Equal("Global", await home.Cache.GetAsync("managed-identity:msiclient@abc"));
        Assert.Equal("Global", await home.Cache.GetAsync("tenant-1"));
    }

    [Fact]
    public async Task ForgetSystemAssignedIdentityAsync_KeepsAnEntryThisProcessConfirmed()
    {
        // The CLI's startup lookup and the login command's own lookup must share one ARM call.
        using var home = new TestHome();
        var lookups = 0;
        Task<DataBoundaryResolution> Resolve() => home.Resolver.ResolveAsync(ManagedIdentityProfile(null),
            _ => Task.FromResult<string?>("opaque-token"),
            (_, _) => { lookups++; return Task.FromResult<string?>("EU"); },
            TimeSpan.FromSeconds(1));

        await home.Resolver.ForgetSystemAssignedIdentityAsync();
        await Resolve();
        await home.Resolver.ForgetSystemAssignedIdentityAsync();
        await Resolve();

        Assert.Equal(1, lookups);
    }

    [Fact]
    public async Task ForgetSystemAssignedIdentityAsync_CacheFailure_DoesNotFailTheLogin()
    {
        var root = Path.Combine(Path.GetTempPath(), "azclips-data-boundary-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var persistence = new FailingWriteStore(root, CopiedSystemAssignedCache(),
                new InvalidOperationException("Simulated storage failure."));
            var resolver = new DataBoundaryResolver(persistence, new StubProfileService(seedDefault: false));

            await resolver.ForgetSystemAssignedIdentityAsync();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ForgetSystemAssignedIdentityAsync_FileNotRewritten_StillAsksArm()
    {
        // The copied file stays on disk; this process must not read the entry back from it.
        var root = Path.Combine(Path.GetTempPath(), "azclips-data-boundary-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var persistence = new FailingWriteStore(root, CopiedSystemAssignedCache(),
                new IOException("Simulated read-only file."));
            var resolver = new DataBoundaryResolver(persistence, new StubProfileService(seedDefault: false));
            var lookups = 0;

            await resolver.ForgetSystemAssignedIdentityAsync();
            var result = await resolver.ResolveAsync(ManagedIdentityProfile(null),
                _ => Task.FromResult<string?>("opaque-token"),
                (_, _) => { lookups++; return Task.FromResult<string?>("EU"); },
                TimeSpan.FromSeconds(1));

            Assert.Equal(new DataBoundaryResolution("EU", DataBoundaryOutcome.Confirmed), result);
            Assert.Equal(1, lookups);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static byte[] CopiedSystemAssignedCache() =>
        JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string>
        {
            [DataBoundaryKey.SystemAssignedCacheKey] = "Global|2099-01-01T00:00:00.0000000+00:00",
        });

    private sealed class FailingWriteStore(string root, byte[] content, Exception writeFailure) : StubPersistenceStore(root)
    {
        public override Task<byte[]?> ReadAsync(string relativePath, CancellationToken cancellationToken = default) =>
            Task.FromResult<byte[]?>(content);

        public override Task WriteAsync(string relativePath, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default) =>
            throw writeFailure;
    }

    [Fact]
    public async Task Cache_SystemAssignedEntryWithoutExpiry_IsAMissAndPruned()
    {
        // Entries written before the expiry existed must not outlive it; other keys keep plain values.
        using var home = new TestHome();
        WriteCache(home.Path, new Dictionary<string, string>
        {
            [DataBoundaryKey.SystemAssignedCacheKey] = "Global",
            ["managed-identity:msiclient@abc"] = "Global",
        });

        Assert.Null(await home.Cache.GetAsync(DataBoundaryKey.SystemAssignedCacheKey));
        Assert.Equal("Global", await home.Cache.GetAsync("managed-identity:msiclient@abc"));

        await home.Cache.SetAsync("tenant-1", "EU");

        var persisted = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(home.Path, HomePaths.DataBoundaryCacheFileName)));
        Assert.NotNull(persisted);
        Assert.False(persisted.ContainsKey(DataBoundaryKey.SystemAssignedCacheKey));
        Assert.Equal("Global", persisted["managed-identity:msiclient@abc"]);
    }

    [Fact]
    public async Task Cache_ExpiringEntry_StaysAPlainStringMap()
    {
        using var home = new TestHome();
        await home.Cache.SetAsync(DataBoundaryKey.SystemAssignedCacheKey, "eu", TimeSpan.FromHours(24));

        var persisted = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(home.Path, HomePaths.DataBoundaryCacheFileName)));

        Assert.NotNull(persisted);
        Assert.Equal("EU|2026-12-02T09:00:00.0000000+00:00", persisted[DataBoundaryKey.SystemAssignedCacheKey]);
        Assert.Equal("EU", await home.Cache.GetAsync(DataBoundaryKey.SystemAssignedCacheKey));
    }

    [Theory]
    [InlineData("EU|not-a-date")]
    [InlineData("EU|2026-11-30T09:00:00.0000000+00:00")]
    public async Task Cache_UnreadableOrPastExpiry_IsAMiss(string value)
    {
        using var home = new TestHome();
        WriteCache(home.Path, new Dictionary<string, string> { [DataBoundaryKey.SystemAssignedCacheKey] = value });

        Assert.Null(await home.Cache.GetAsync(DataBoundaryKey.SystemAssignedCacheKey));
    }

    [Fact]
    public async Task Cache_Write_PrunesExpiredEntries()
    {
        using var home = new TestHome();
        await home.Cache.SetAsync(DataBoundaryKey.SystemAssignedCacheKey, "EU", TimeSpan.FromHours(24));
        home.Clock.Advance(TimeSpan.FromHours(25));

        await home.Cache.SetAsync("tenant-1", "Global");

        var persisted = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(home.Path, HomePaths.DataBoundaryCacheFileName)));
        Assert.NotNull(persisted);
        Assert.False(persisted.ContainsKey(DataBoundaryKey.SystemAssignedCacheKey));
        Assert.Equal("Global", persisted["tenant-1"]);
    }

    [Theory]
    [InlineData(AuthMethod.ManagedIdentity, "MSIClient@abc")]
    [InlineData(AuthMethod.Browser, null)]
    public void DataBoundaryKey_ProfileWithTenant_KeysOnTheTenant(AuthMethod authMethod, string? identity)
    {
        var key = DataBoundaryKey.ForProfile(new Profile
        {
            Name = "p", TenantId = "tenant-1", AuthMethod = authMethod, ManagedIdentityId = identity,
        });

        Assert.Equal(new DataBoundaryKey("tenant-1", "tenant-1"), key);
    }

    [Theory]
    [InlineData(AuthMethod.Browser, null)]
    [InlineData(AuthMethod.ManagedIdentity, "Unknown@abc")]
    public void DataBoundaryKey_NoTenantAndNoUsableIdentity_IsNull(AuthMethod authMethod, string? identity)
    {
        Assert.Null(DataBoundaryKey.ForProfile(null));
        Assert.Null(DataBoundaryKey.ForProfile(new Profile
        {
            Name = "p", TenantId = "", AuthMethod = authMethod, ManagedIdentityId = identity,
        }));
    }

    [Theory]
    [InlineData("EU", UploadRegion.EU)]
    [InlineData("Global", UploadRegion.ROW)]
    public async Task ResolveUploadRegionAsync_ManagedIdentityProfile_LooksUpAndCachesUnderTheIdentity(
        string boundary, UploadRegion expected)
    {
        using var home = new TestHome();
        string? lookupToken = null;

        // The managed identity token carries no tenant the profile could match.
        var token = JwtWithoutTenant();
        var region = await home.Resolver.ResolveUploadRegionAsync(ManagedIdentityProfile("MSIClient@abc"),
            _ => Task.FromResult<string?>(token),
            (t, _) => { lookupToken = t; return Task.FromResult<string?>(boundary); },
            TimeSpan.FromSeconds(1));

        Assert.Equal(expected, region);
        Assert.Equal(token, lookupToken);
        Assert.Equal(boundary, await home.Cache.GetAsync("managed-identity:msiclient@abc"));
    }

    [Fact]
    public async Task ResolveAsync_ManagedIdentityProfile_UsesItsCachedBoundaryWithoutCallingProviders()
    {
        using var home = new TestHome();
        WriteCache(home.Path, new Dictionary<string, string> { ["managed-identity:msiclient@abc"] = "EU" });

        var result = await home.Resolver.ResolveAsync(ManagedIdentityProfile("MSIClient@abc"),
            _ => throw new InvalidOperationException("Token must not be requested."),
            (_, _) => throw new InvalidOperationException("Boundary must not be requested."),
            TimeSpan.FromSeconds(1));

        Assert.Equal(new DataBoundaryResolution("EU", DataBoundaryOutcome.Confirmed), result);
    }

    [Fact]
    public async Task ResolveAsync_ManagedIdentityProfile_DoesNotBorrowAnotherIdentitysBoundary()
    {
        using var home = new TestHome();
        WriteCache(home.Path, new Dictionary<string, string> { ["managed-identity:msiclient@abc"] = "EU" });

        var result = await home.Resolver.ResolveAsync(ManagedIdentityProfile("MSIClient@other"),
            _ => Task.FromResult<string?>(JwtWithoutTenant()),
            (_, _) => Task.FromResult<string?>("Global"),
            TimeSpan.FromSeconds(1));

        Assert.Equal(new DataBoundaryResolution("Global", DataBoundaryOutcome.Confirmed), result);
        Assert.Equal("EU", await home.Cache.GetAsync("managed-identity:msiclient@abc"));
        Assert.Equal("Global", await home.Cache.GetAsync("managed-identity:msiclient@other"));
    }

    [Fact]
    public async Task ResolveAsync_ManagedIdentityProfile_AcceptsAnOpaqueToken()
    {
        // Entra access tokens are opaque to clients, so the token's format is never checked.
        using var home = new TestHome();
        string? lookupToken = null;

        var result = await home.Resolver.ResolveAsync(ManagedIdentityProfile("MSIClient@abc"),
            _ => Task.FromResult<string?>("opaque-token"),
            (t, _) => { lookupToken = t; return Task.FromResult<string?>("EU"); },
            TimeSpan.FromSeconds(1));

        Assert.Equal(new DataBoundaryResolution("EU", DataBoundaryOutcome.Confirmed), result);
        Assert.Equal("opaque-token", lookupToken);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task ResolveAsync_ManagedIdentityProfile_MissingToken_IsAuthenticationUnavailable(string? token)
    {
        using var home = new TestHome();

        var result = await home.Resolver.ResolveAsync(ManagedIdentityProfile("MSIClient@abc"),
            _ => Task.FromResult(token),
            (_, _) => throw new InvalidOperationException("Boundary must not be requested."),
            TimeSpan.FromSeconds(1));

        Assert.Equal(new DataBoundaryResolution(null, DataBoundaryOutcome.AuthenticationUnavailable), result);
        Assert.Null(await home.Cache.GetAsync("managed-identity:msiclient@abc"));
    }

    [Fact]
    public async Task ResolveAsync_ProfileWithTenant_StillRequiresTheTokenTenantToMatch()
    {
        using var home = new TestHome();
        var profile = new Profile { Name = "p", TenantId = "tenant-1", AuthMethod = AuthMethod.Browser };

        var result = await home.Resolver.ResolveAsync(profile,
            _ => Task.FromResult<string?>(JwtForTenant("tenant-2")),
            (_, _) => throw new InvalidOperationException("Boundary must not be requested."),
            TimeSpan.FromSeconds(1));

        Assert.Equal(new DataBoundaryResolution(null, DataBoundaryOutcome.AuthenticationUnavailable), result);
    }

    [Fact]
    public async Task ResolveAsync_ProfileWithoutTenantOrManagedIdentity_SkipsProviders()
    {
        using var home = new TestHome();
        var profile = new Profile { Name = "p", TenantId = "", AuthMethod = AuthMethod.Browser };

        var result = await home.Resolver.ResolveAsync(profile,
            _ => throw new InvalidOperationException("Token must not be requested."),
            (_, _) => throw new InvalidOperationException("Boundary must not be requested."),
            TimeSpan.FromSeconds(1));

        Assert.Equal(new DataBoundaryResolution(null, DataBoundaryOutcome.TenantUnavailable), result);
    }

    [Theory]
    [InlineData("EU", UploadRegion.EU)]
    [InlineData("Global", UploadRegion.ROW)]
    public async Task ResolveCachedUploadRegion_ManagedIdentityProfile_ReadsTheIdentityBoundary(
        string boundary, UploadRegion expected)
    {
        using var home = new TestHome();
        await home.Profiles.SaveAndActivateProfileAsync(ManagedIdentityProfile("MSIClient@abc"));
        WriteCache(home.Path, new Dictionary<string, string> { ["managed-identity:msiclient@abc"] = boundary });

        var (tenant, region) = await home.Resolver.ResolveCachedUploadRegionAsync();

        Assert.True(string.IsNullOrEmpty(tenant));
        Assert.Equal(expected, region);
    }

    [Fact]
    public void ResolveAriaExporter_DoesNotBorrowTheActiveProfileBoundary()
    {
        using var home = new TestHome();
        WriteCache(home.Path, new Dictionary<string, string> { ["tenant-1"] = "Global" });
        File.WriteAllText(Path.Combine(home.Path, HomePaths.ActiveProfileFileName), "test");
        File.WriteAllText(Path.Combine(home.Path, HomePaths.ProfilesFileName),
            JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["test"] = new { TenantId = "tenant-1" },
            }));

        Assert.Equal(WellKnownEndpoints.AriaEuEndpoint, TelemetryExporters.ResolveAriaExporter(UploadRegion.EU).Endpoint);
    }

    private static void WriteCache(string home, Dictionary<string, string> cache)
    {
        File.WriteAllText(
            Path.Combine(home, HomePaths.DataBoundaryCacheFileName),
            JsonSerializer.Serialize(cache));
    }

    private static string JwtForTenant(string tenantId)
    {
        var header = Base64Url("{}");
        var payload = Base64Url(JsonSerializer.Serialize(new { tid = tenantId }));
        return $"{header}.{payload}.signature";
    }

    private static string JwtWithoutTenant() =>
        $"{Base64Url("{}")}.{Base64Url(JsonSerializer.Serialize(new { oid = "identity" }))}.signature";

    private static Profile ManagedIdentityProfile(string? identity) => new()
    {
        Name = "mi",
        TenantId = "",
        SubscriptionId = "00000000-0000-0000-0000-000000000001",
        AuthMethod = AuthMethod.ManagedIdentity,
        ManagedIdentityId = identity,
    };

    private static string Base64Url(string value)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(value))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    internal sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class TestHome : IDisposable
    {
        public TestHome(ILoggingService? loggingService = null)
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "azclips-data-boundary-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
            var persistence = new FilePersistenceStore(Path);
            Cache = new DataBoundaryCache(persistence, Clock);
            Profiles = new ProfileService(new NullLoggingService(), persistence);
            Resolver = new DataBoundaryResolver(persistence, Profiles, loggingService, Clock);
        }

        public string Path { get; }
        public ManualClock Clock { get; } = new();
        public IProfileService Profiles { get; }
        public DataBoundaryCache Cache { get; }
        public DataBoundaryResolver Resolver { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Telemetry.Routing;
using Tests.Common.Stubs;

namespace Core.Telemetry.Tests.Routing;

public class TelemetryRoutingResolverTests
{
    private readonly DataBoundaryResolver _boundaryResolver = new(
        new StubPersistenceStore(Path.GetTempPath()), new StubProfileService(seedDefault: false));

    [Fact]
    public async Task ResolveRoutingAsync_ReturnsOnlyRegionAndPreservesAvailableIdentity()
    {
        var profiles = new StubProfileService(seedDefault: false);
        var noTenant = await TelemetryRoutingResolver.ResolveRoutingAsync(
            _boundaryResolver,
            profiles, new StubAuthService(), null, CancellationToken.None);
        Assert.Equal(UploadRegion.ROW, noTenant.UploadRegion);
        Assert.Null(noTenant.TenantId);
        await profiles.SaveAndActivateProfileAsync(new Profile
        {
            Name = "routing-test",
            TenantId = "routing-" + Guid.NewGuid().ToString("N"),
            SubscriptionId = "sub-1",
            AuthMethod = AuthMethod.Browser,
        });
        var noAuth = await TelemetryRoutingResolver.ResolveRoutingAsync(
            _boundaryResolver,
            profiles, new StubAuthService(), null, CancellationToken.None);
        Assert.Equal(UploadRegion.ROW, noAuth.UploadRegion);
        Assert.Equal("sub-1", noAuth.SubscriptionId);
        Assert.StartsWith("routing-", noAuth.TenantId);
    }

    [Fact]
    public async Task ResolveAsync_PreservesSubscriptionIdAndAuthType_ForBrowserProfile()
    {
        var profileService = new StubProfileService(seedDefault: false);
        await profileService.SaveAndActivateProfileAsync(new Profile
        {
            Name = "default",
            TenantId = "tenant-1",
            SubscriptionId = "sub-1",
            CloudName = "AzureCloud",
            AuthMethod = AuthMethod.Browser,
        });

        var (tenantId, boundary, subscriptionId, authType) = await TelemetryRoutingResolver.ResolveAsync(
            _boundaryResolver,
            profileService,
            new StubAuthService(),
            profileNameOverride: null,
            CancellationToken.None);

        Assert.Equal("tenant-1", tenantId);
        Assert.Null(boundary);
        Assert.Equal("sub-1", subscriptionId);
        Assert.Equal(nameof(AuthMethod.Browser), authType);
    }

    [Fact]
    public async Task ResolveAsync_PreservesSubscriptionIdAndAuthType_ForManagedIdentityProfile()
    {
        // Managed-identity profiles deliberately do not persist a TenantId (see
        // ManagedIdentityE2ETests.cs). The boundary lookup still runs, keyed on the identity,
        // so a token is requested; the stub returns no token, so ARM is never called.
        // SubscriptionId/AuthMethod must be kept and TenantId stays unset.
        var profileService = new StubProfileService(seedDefault: false);
        var authService = new NoTokenAuthService();
        await profileService.SaveAndActivateProfileAsync(new Profile
        {
            Name = "default",
            TenantId = "",
            SubscriptionId = "sub-1",
            CloudName = "AzureCloud",
            AuthMethod = AuthMethod.ManagedIdentity,
        });

        var (tenantId, boundary, subscriptionId, authType) = await TelemetryRoutingResolver.ResolveAsync(
            _boundaryResolver,
            profileService,
            authService,
            profileNameOverride: null,
            CancellationToken.None);

        Assert.Null(tenantId);
        Assert.Null(boundary);
        Assert.Equal("sub-1", subscriptionId);
        Assert.Equal(nameof(AuthMethod.ManagedIdentity), authType);
        Assert.Equal(1, authService.AcquireCount);
    }

    [Fact]
    public async Task ResolveAsync_ReturnsAllNull_WhenNoActiveProfile()
    {
        var (tenantId, boundary, subscriptionId, authType) = await TelemetryRoutingResolver.ResolveAsync(
            _boundaryResolver,
            new StubProfileService(seedDefault: false),
            new StubAuthService(),
            profileNameOverride: null,
            CancellationToken.None);

        Assert.Null(tenantId);
        Assert.Null(boundary);
        Assert.Null(subscriptionId);
        Assert.Null(authType);
    }

    [Fact]
    public async Task ResolveAsync_LogsVerboseOnCatch_WhenLoggingServiceProvided()
    {
        var throwingProfileService = new ThrowingProfileService();
        var capturingLogger = new CapturingLoggingService();

        var (tenantId, boundary, subscriptionId, authType) = await TelemetryRoutingResolver.ResolveAsync(
            _boundaryResolver,
            throwingProfileService,
            new StubAuthService(),
            profileNameOverride: "test-profile",
            CancellationToken.None,
            loggingService: capturingLogger);

        Assert.Null(tenantId);
        Assert.Null(boundary);
        Assert.Null(subscriptionId);
        Assert.Null(authType);
        Assert.Contains(capturingLogger.Messages, m => m.StartsWith("VERBOSE: [TelemetryRoutingResolver] Failed to resolve telemetry routing for profile 'test-profile': Simulated failure", StringComparison.Ordinal));
        Assert.DoesNotContain(capturingLogger.Messages, m => m.StartsWith("DEBUG:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ResolveAsync_NoLogger_DoesNotWriteConsoleOnCatch()
    {
        using var error = new StringWriter();
        var originalError = Console.Error;
        try
        {
            Console.SetError(error);
            var result = await TelemetryRoutingResolver.ResolveAsync(
                _boundaryResolver, new ThrowingProfileService(), new StubAuthService(),
                "test-profile", CancellationToken.None);

            Assert.Null(result.TenantId);
            Assert.Null(result.Boundary);
            Assert.Null(result.SubscriptionId);
            Assert.Null(result.AuthType);
        }
        finally
        {
            Console.SetError(originalError);
        }
        Assert.Empty(error.ToString());
    }

    [Fact]
    public async Task ResolveAsync_LogsActiveLabel_WhenOverrideIsWhitespace()
    {
        var capturingLogger = new CapturingLoggingService();

        await TelemetryRoutingResolver.ResolveAsync(
            _boundaryResolver,
            new ThrowingProfileService(),
            new StubAuthService(),
            profileNameOverride: "   ",
            CancellationToken.None,
            loggingService: capturingLogger);

        Assert.Contains(capturingLogger.Messages, m => m.Contains("for profile 'active': Simulated failure", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ResolveAsync_ReturnsFallback_WhenLoggingServiceThrows()
    {
        var throwingProfileService = new ThrowingProfileService();

        var (tenantId, boundary, subscriptionId, authType) = await TelemetryRoutingResolver.ResolveAsync(
            _boundaryResolver,
            throwingProfileService,
            new StubAuthService(),
            profileNameOverride: "test-profile",
            CancellationToken.None,
            loggingService: new ThrowingLoggingService());

        Assert.Null(tenantId);
        Assert.Null(boundary);
        Assert.Null(subscriptionId);
        Assert.Null(authType);
    }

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

    private sealed class ThrowingProfileService : StubProfileService
    {
        public ThrowingProfileService() : base(seedDefault: false) { }

        public override Task<Profile?> GetActiveProfileAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Simulated failure");
        public override Task<Profile?> GetProfileAsync(string name, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Simulated failure");
    }

    private sealed class ThrowingLoggingService : ILoggingService
    {
        public void Log(string message) => throw new InvalidOperationException("Logger failure");
        public void Info(string message) => throw new InvalidOperationException("Logger failure");
        public void Verbose(string message) => throw new InvalidOperationException("Logger failure");
        public void Debug(string message) => throw new InvalidOperationException("Logger failure");
        public void Warn(string message) => throw new InvalidOperationException("Logger failure");
        public void Error(string message) => throw new InvalidOperationException("Logger failure");
    }

    private sealed class CapturingLoggingService : ILoggingService
    {
        public List<string> Messages { get; } = new();
        public void Log(string message) => Messages.Add($"LOG: {message}");
        public void Info(string message) => Messages.Add($"INFO: {message}");
        public void Verbose(string message) => Messages.Add($"VERBOSE: {message}");
        public void Debug(string message) => Messages.Add($"DEBUG: {message}");
        public void Warn(string message) => Messages.Add($"WARN: {message}");
        public void Error(string message) => Messages.Add($"ERROR: {message}");
    }
}

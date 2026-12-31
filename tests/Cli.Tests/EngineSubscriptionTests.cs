// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Engine;
using Moq;
using Xunit;

namespace Cli.Tests;

public class EngineSubscriptionTests
{
    [Fact]
    public async Task WarningEvent_ShouldBeRoutedToLoggingServiceWarn()
    {
        var mockLogging = new Mock<ILoggingService>();
        var engine = CreateEngine(new Mock<ITelemetryService>(), mockLogging);

        using ISession session = OpenSession(engine);
        await session.EventBus.Publish(Events.Warning, new EventData { Message = "Sample warning message" });

        mockLogging.Verify(l => l.Warn("Sample warning message"), Times.Once);
        mockLogging.Verify(l => l.Info(It.Is<string>(s => s.Contains("Sample warning message"))), Times.Never);
    }

    [Fact]
    public async Task ProfileActivated_RetagsRootWithTheProfileLoginCreated()
    {
        var (mockTelemetry, tags) = RecordingTelemetry();
        var engine = CreateEngine(mockTelemetry, new Mock<ILoggingService>());

        using ISession session = OpenSession(engine);
        await session.EventBus.Publish(Events.ProcessorContextCreated, new EventData { Payload = PreviousProfile });
        await session.EventBus.Publish(Events.LoginStarted);
        await session.EventBus.Publish(Events.LoginMethodResolved, new EventData { Payload = AuthMethod.DeviceCode });
        await session.EventBus.Publish(Events.ProfileActivated, new EventData { Payload = CreatedProfile });

        Assert.Equal("new-tenant", tags[TelemetryTags.TenantId]);
        Assert.Equal("new-sub", tags[TelemetryTags.SubscriptionId]);
        Assert.Equal(nameof(AuthMethod.DeviceCode), tags[TelemetryTags.AuthType]);
    }

    [Fact]
    public async Task ProfileActivated_TagsAuthTypeOnFirstEverLogin()
    {
        var (mockTelemetry, tags) = RecordingTelemetry();
        var engine = CreateEngine(mockTelemetry, new Mock<ILoggingService>());
        var created = CreatedProfile with { AuthMethod = AuthMethod.ServicePrincipalSecret };

        using ISession session = OpenSession(engine);
        await session.EventBus.Publish(Events.ProcessorContextCreated, new EventData { Payload = null });
        await session.EventBus.Publish(Events.LoginStarted);
        await session.EventBus.Publish(Events.LoginMethodResolved, new EventData { Payload = AuthMethod.ServicePrincipalSecret });
        await session.EventBus.Publish(Events.ProfileActivated, new EventData { Payload = created });

        Assert.Equal(nameof(AuthMethod.ServicePrincipalSecret), tags[TelemetryTags.AuthType]);
        Assert.Equal("new-tenant", tags[TelemetryTags.TenantId]);
        Assert.Equal("new-sub", tags[TelemetryTags.SubscriptionId]);
    }

    [Fact]
    public async Task LoginStarted_NewSignInFailingBeforeSignIn_ReportsNoIdentity()
    {
        var (mockTelemetry, tags) = RecordingTelemetry();
        var engine = CreateEngine(mockTelemetry, new Mock<ILoggingService>());
        var previous = PreviousProfile with { Metadata = new() { EntraObjectId = "old-object-id" } };

        using ISession session = OpenSession(engine);
        await session.EventBus.Publish(Events.ProcessorContextCreated, new EventData { Payload = previous });
        await session.EventBus.Publish(Events.AuthAfterTokenAcquisition, new EventData { Payload = previous });
        await session.EventBus.Publish(Events.LoginStarted);

        Assert.Null(tags[TelemetryTags.AuthType]);
        Assert.Null(tags[TelemetryTags.TenantId]);
        Assert.Null(tags[TelemetryTags.SubscriptionId]);
        Assert.Null(tags[TelemetryTags.EntraObjectId]);
    }

    [Fact]
    public async Task LoginMethodResolved_NewSignInFailingDuringSignIn_ReportsOnlyTheAttemptedMethod()
    {
        var (mockTelemetry, tags) = RecordingTelemetry();
        var engine = CreateEngine(mockTelemetry, new Mock<ILoggingService>());

        using ISession session = OpenSession(engine);
        await session.EventBus.Publish(Events.ProcessorContextCreated, new EventData { Payload = PreviousProfile });
        await session.EventBus.Publish(Events.LoginStarted);
        await session.EventBus.Publish(Events.LoginMethodResolved, new EventData { Payload = AuthMethod.DeviceCode });

        Assert.Equal(nameof(AuthMethod.DeviceCode), tags[TelemetryTags.AuthType]);
        Assert.Null(tags[TelemetryTags.TenantId]);
        Assert.Null(tags[TelemetryTags.SubscriptionId]);
    }

    [Fact]
    public async Task LoginMethodResolved_ReauthenticationFailingDuringSignIn_KeepsTheProfile()
    {
        // Re-authenticating with --profile doesn't publish LoginStarted: that profile is the target.
        var (mockTelemetry, tags) = RecordingTelemetry();
        var engine = CreateEngine(mockTelemetry, new Mock<ILoggingService>());

        using ISession session = OpenSession(engine);
        await session.EventBus.Publish(Events.ProcessorContextCreated, new EventData { Payload = PreviousProfile });
        await session.EventBus.Publish(Events.LoginMethodResolved, new EventData { Payload = PreviousProfile.AuthMethod });

        Assert.Equal("old-tenant", tags[TelemetryTags.TenantId]);
        Assert.Equal("old-sub", tags[TelemetryTags.SubscriptionId]);
        Assert.Equal(nameof(AuthMethod.Browser), tags[TelemetryTags.AuthType]);
    }

    [Fact]
    public async Task AuthAfterTokenAcquisition_LeavesProfileTagsUnchanged()
    {
        // AuthHandler publishes this before every HTTP request in every command; only the
        // login events may change the profile tags.
        var (mockTelemetry, tags) = RecordingTelemetry();
        var engine = CreateEngine(mockTelemetry, new Mock<ILoggingService>());

        using ISession session = OpenSession(engine);
        await session.EventBus.Publish(Events.ProcessorContextCreated, new EventData { Payload = PreviousProfile });
        await session.EventBus.Publish(Events.AuthAfterTokenAcquisition, new EventData { Payload = CreatedProfile });

        Assert.Equal("old-tenant", tags[TelemetryTags.TenantId]);
        Assert.Equal("old-sub", tags[TelemetryTags.SubscriptionId]);
        Assert.Equal(nameof(AuthMethod.Browser), tags[TelemetryTags.AuthType]);
    }

    private static readonly Profile PreviousProfile = new()
    {
        Name = "default", TenantId = "old-tenant", SubscriptionId = "old-sub", AuthMethod = AuthMethod.Browser,
    };

    private static readonly Profile CreatedProfile = new()
    {
        Name = "default", TenantId = "new-tenant", SubscriptionId = "new-sub", AuthMethod = AuthMethod.DeviceCode,
    };

    private static (Mock<ITelemetryService> Telemetry, Dictionary<string, object?> Tags) RecordingTelemetry()
    {
        var tags = new Dictionary<string, object?>();
        var mockTelemetry = new Mock<ITelemetryService>();
        mockTelemetry
            .Setup(t => t.AddTag(It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<System.Diagnostics.Activity?>()))
            .Callback<string, object?, System.Diagnostics.Activity?>((name, value, _) => tags[name] = value);
        return (mockTelemetry, tags);
    }

    private static Engine CreateEngine(Mock<ITelemetryService> mockTelemetry, Mock<ILoggingService> mockLogging)
    {
        var mockConfig = new Mock<IConfigurationService>();
        mockConfig.Setup(c => c.GetConfiguration<BenchmarkOptions>()).Returns(new BenchmarkOptions());

        return new Engine(
            new ClientMetadata(ClientType.CLI, "test-app-id"),
            new Mock<ISendAsyncTerminalFactory>().Object,
            new Mock<IProfileService>().Object,
            new Mock<IAuthService>().Object,
            mockTelemetry.Object,
            mockLogging.Object,
            new Mock<IAssemblyLoadingService>().Object,
            new Mock<IArgumentParsingService>().Object,
            mockConfig.Object,
            new Mock<IHttpPipelineService>().Object,
            new Core.Telemetry.DataBoundaryResolver(new Mock<IPersistenceStore>().Object, new Mock<IProfileService>().Object));
    }

    private static ISession OpenSession(Engine engine)
    {
        OutputStreamDelegate noop = (_, _) => Task.CompletedTask;
        var streams = new OutputStreams(noop, noop, noop, noop, noop, noop);
        var invocation = new CommandInvocation("test", "test", new Dictionary<string, object>(), IsTransient: false);
        return engine.OpenExecutionSession(invocation, streams);
    }
}

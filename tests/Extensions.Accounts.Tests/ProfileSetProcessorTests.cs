// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Reflection;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.DependencyInjection;
using Microsoft.Azure.Azclips.Extensions.Accounts.Processors;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Extensions.Accounts.Tests;

[Collection("Azclips Service Provider Tests")]
public class ProfileSetProcessorTests : IDisposable
{
    // Strict: setting the active profile (or any other call) after the failed lookup throws MockException.
    private readonly Mock<IProfileService> _mockProfiles = new(MockBehavior.Strict);
    private readonly Mock<IEventPublisher> _mockPublisher = new();

    public void Dispose() => AzclipsServiceProvider.Dispose();

    [Fact]
    public async Task ProcessAsync_ProfileDoesNotExist_ThrowsProfileNotFound()
    {
        _mockProfiles.Setup(p => p.GetProfileAsync("missing", It.IsAny<CancellationToken>())).ReturnsAsync((Profile?)null);
        ProfileSetProcessor processor = CreateProcessor(name: "missing");

        Exception? exception = await Record.ExceptionAsync(processor.ProcessAsync);

        Assert.Equal("Profile 'missing' does not exist.", Assert.IsType<AzclipsErrorException>(exception).Message);
    }

    [Fact]
    public async Task ProcessAsync_ProfileExists_PublishesProfileActivatedAfterActivatingIt()
    {
        // Telemetry reports the profile this command switched to, not the one it started with.
        var profile = new Profile { Name = "b", TenantId = "tenant-b", SubscriptionId = "sub-b", AuthMethod = AuthMethod.DeviceCode };
        var calls = new List<object>();
        _mockProfiles.Setup(p => p.GetProfileAsync("b", It.IsAny<CancellationToken>())).ReturnsAsync(profile);
        _mockProfiles.Setup(p => p.SetActiveProfileNameAsync("b", It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("activate"))
            .Returns(Task.CompletedTask);
        _mockPublisher.Setup(p => p.Publish(Events.ProfileActivated, It.IsAny<EventData>()))
            .Callback<string, EventData>((_, data) => calls.Add(data.Payload!))
            .Returns(Task.CompletedTask);
        ProfileSetProcessor processor = CreateProcessor(name: "b");

        await processor.ProcessAsync();

        Assert.Equal(new object[] { "activate", profile }, calls);
    }

    [Fact]
    public async Task ProcessAsync_ProfileDoesNotExist_DoesNotPublishProfileActivated()
    {
        _mockProfiles.Setup(p => p.GetProfileAsync("missing", It.IsAny<CancellationToken>())).ReturnsAsync((Profile?)null);
        ProfileSetProcessor processor = CreateProcessor(name: "missing");

        await Record.ExceptionAsync(processor.ProcessAsync);

        _mockPublisher.Verify(p => p.Publish(Events.ProfileActivated, It.IsAny<EventData>()), Times.Never);
    }

    private ProfileSetProcessor CreateProcessor(string name)
    {
        AzclipsServiceProvider.Dispose();
        AzclipsServiceProvider.OverrideRegistration(services => services.AddSingleton(_mockProfiles.Object));
        AzclipsServiceProvider.Initialize(new ClientMetadata(ClientType.CLI, "00000000-0000-0000-0000-000000000000"));

        var processor = new ProfileSetProcessor { Name = name };
        SetBaseField(processor, "Publisher", _mockPublisher.Object);
        SetBaseField(processor, "WriteOutput", (OutputStreamDelegate)((_, _) => Task.CompletedTask));
        return processor;
    }

    private static void SetBaseField(ProfileSetProcessor processor, string name, object value) =>
        typeof(ProfileProcessorBase)
            .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(processor, value);
}

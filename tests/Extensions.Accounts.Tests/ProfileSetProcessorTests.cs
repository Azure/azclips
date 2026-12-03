// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Microsoft.Azure.Azclips.Extensions.Accounts.Processors;
using Moq;
using Tests.Common.Stubs;

namespace Extensions.Accounts.Tests;

public class ProfileSetProcessorTests
{
    // Strict: setting the active profile (or any other call) after the failed lookup throws MockException.
    private readonly Mock<IProfileService> _mockProfiles = new(MockBehavior.Strict);

    [Fact]
    public async Task ProcessAsync_ProfileDoesNotExist_ThrowsProfileNotFound()
    {
        _mockProfiles.Setup(p => p.GetProfileAsync("missing", It.IsAny<CancellationToken>())).ReturnsAsync((Profile?)null);
        ProfileSetProcessor processor = CreateProcessor(name: "missing");

        Exception? exception = await Record.ExceptionAsync(processor.ProcessAsync);

        Assert.Equal("Profile 'missing' does not exist.", Assert.IsType<AzclipsErrorException>(exception).Message);
    }

    private ProfileSetProcessor CreateProcessor(string name)
    {
        var processor = new ProfileSetProcessor { Name = name };
        var accounts = LoginProcessorTestHelpers.CreateAccountsDependencies(profiles: _mockProfiles.Object);
        processor.Init(new ProcessorContext(
            new FakeHttpPipeline((_, _) => throw new NotSupportedException()),
            new FakeEventPublisher(),
            new FakeAuthHandler(profile: null),
            new FakeOutputHandler())
        {
            Accounts = accounts,
            LoggingService = accounts.LoggingService,
        });
        return processor;
    }
}

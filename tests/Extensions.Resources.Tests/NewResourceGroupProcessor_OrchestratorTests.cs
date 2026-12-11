// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Microsoft.Azure.Azclips.Extensions.Resources.Processors;
using Moq;
using static Extensions.Resources.Tests.ResourcesProcessorTestHelpers;

namespace Extensions.Resources.Tests;

public class NewResourceGroupProcessor_OrchestratorTests
{
    private const string TestSubscriptionId = "00000000-0000-0000-0000-000000000001";
    private const string NameRequiredMessage = "Resource group name is required.";
    private const string LocationRequiredMessage = "Location is required.";

    private readonly Mock<IRuntimeHttpPipeline> _mockPipeline = new(MockBehavior.Strict);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessAsync_BlankName_ThrowsInvalidInput(string name)
    {
        var processor = Initialize(
            new NewResourceGroupProcessor_Orchestrator
            {
                SubscriptionId = TestSubscriptionId,
                Name = name,
                Location = "westus",
            },
            _mockPipeline);

        Exception? exception = await Record.ExceptionAsync(processor.ProcessAsync);

        Assert.Equal(NameRequiredMessage, Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessAsync_BlankName_SendAsyncIsNotCalled(string name)
    {
        var processor = Initialize(
            new NewResourceGroupProcessor_Orchestrator
            {
                SubscriptionId = TestSubscriptionId,
                Name = name,
                Location = "westus",
            },
            _mockPipeline);

        await Record.ExceptionAsync(processor.ProcessAsync);

        _mockPipeline.Verify(p => p.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()), Times.Never);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessAsync_BlankLocation_ThrowsInvalidInput(string location)
    {
        var processor = Initialize(
            new NewResourceGroupProcessor_Orchestrator
            {
                SubscriptionId = TestSubscriptionId,
                Name = "my-rg",
                Location = location,
            },
            _mockPipeline);

        Exception? exception = await Record.ExceptionAsync(processor.ProcessAsync);

        Assert.Equal(LocationRequiredMessage, Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessAsync_BlankLocation_SendAsyncIsNotCalled(string location)
    {
        var processor = Initialize(
            new NewResourceGroupProcessor_Orchestrator
            {
                SubscriptionId = TestSubscriptionId,
                Name = "my-rg",
                Location = location,
            },
            _mockPipeline);

        await Record.ExceptionAsync(processor.ProcessAsync);

        _mockPipeline.Verify(p => p.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()), Times.Never);
    }
}

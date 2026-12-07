// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Microsoft.Azure.Azclips.Extensions.ManagedServiceIdentity.Customization;
using Moq;
using static Extensions.ManagedServiceIdentity.Tests.IdentityProcessorTestHelpers;

namespace Extensions.ManagedServiceIdentity.Tests;

public class ListFederatedCredentialProcessor_OrchestratorTests
{
    private readonly Mock<IRuntimeHttpPipeline> _mockPipeline = new(MockBehavior.Strict);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessAsync_BlankResourceGroup_ThrowsInvalidInput(string resourceGroup)
    {
        var processor = Initialize(
            new ListFederatedCredentialProcessor_Orchestrator
            {
                SubscriptionId = TestSubscriptionId,
                ResourceGroup = resourceGroup,
                IdentityName = "id1",
            },
            _mockPipeline);

        var exception = await Assert.ThrowsAsync<InvalidInputException>(processor.ProcessAsync);

        Assert.Equal("Resource group is required.", exception.Message);
    }


    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessAsync_BlankResourceGroup_SendAsyncIsNotCalled(string resourceGroup)
    {
        var processor = Initialize(
            new ListFederatedCredentialProcessor_Orchestrator
            {
                SubscriptionId = TestSubscriptionId,
                ResourceGroup = resourceGroup,
                IdentityName = "id1",
            },
            _mockPipeline);

        await Assert.ThrowsAsync<InvalidInputException>(processor.ProcessAsync);

        _mockPipeline.Verify(p=> p.SendAsync(It.IsAny<HttpRequestMessage>(),It.IsAny<IEventPublisher>()),Times.Never);
    
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessAsync_BlankIdentityName_ThrowsInvalidInput(string identityName)
    {
        var processor = Initialize(
            new ListFederatedCredentialProcessor_Orchestrator
            {
                SubscriptionId = TestSubscriptionId,
                ResourceGroup = "rg1",
                IdentityName = identityName,
            },
            _mockPipeline);

        var exception = await Assert.ThrowsAsync<InvalidInputException>(processor.ProcessAsync);

        Assert.Equal("Identity name is required.", exception.Message);
    }
    
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessAsync_BlankIdentityName_SendAsyncIsNotCalled(string identityName)
    {
        var processor = Initialize(
            new ListFederatedCredentialProcessor_Orchestrator
            {
                SubscriptionId = TestSubscriptionId,
                ResourceGroup = "rg1",
                IdentityName = identityName,
            },
            _mockPipeline);

        await Assert.ThrowsAsync<InvalidInputException>(processor.ProcessAsync);

        _mockPipeline.Verify(p=> p.SendAsync(It.IsAny<HttpRequestMessage>(),It.IsAny<IEventPublisher>()),Times.Never);
    }
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Microsoft.Azure.Azclips.Extensions.ManagedServiceIdentity.Customization;
using Moq;
using static Extensions.ManagedServiceIdentity.Tests.IdentityProcessorTestHelpers;

namespace Extensions.ManagedServiceIdentity.Tests;

// IdentityCliArgumentParserTests covers every tag and resource-restriction case; these prove the orchestrator
// parses both before any request.
public class CreateIdentityProcessor_OrchestratorTests
{
    private readonly Mock<IRuntimeHttpPipeline> _mockPipeline = new(MockBehavior.Strict);

    [Fact]
    public async Task ProcessAsync_InvalidTags_ThrowsInvalidInput()
    {
        var processor = CreateOrchestrator(tagsInput: ["badtag-without-equals"], resourceRestriction: null);

        Exception? exception = await Record.ExceptionAsync(processor.ProcessAsync);

        Assert.Equal(
            "Invalid dictionary entry 'badtag-without-equals'. Expected KEY=VALUE format.",
            Assert.IsType<InvalidInputException>(exception).Message);
    }

    // Malformed JSON surfaces the framework JsonException (a derived type), not a custom message.
    [Fact]
    public async Task ProcessAsync_InvalidResourceRestrictionJson_ThrowsJsonException()
    {
        var processor = CreateOrchestrator(tagsInput: null, resourceRestriction: ["{bad-json"]);

        Exception? exception = await Record.ExceptionAsync(processor.ProcessAsync);

        Assert.IsAssignableFrom<JsonException>(exception);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessAsync_BlankResourceGroup_ThrowsInvalidInput(string resourceGroup)
    {
        var processor = Initialize(
            new CreateIdentityProcessor_Orchestrator
            {
                SubscriptionId = TestSubscriptionId,
                ResourceGroup = resourceGroup,
                ResourceName = "id1",
                Location = "eastus",
            },
            _mockPipeline);

        var exception = await Assert.ThrowsAsync<InvalidInputException>(processor.ProcessAsync);

        Assert.Equal("Resource group is required.", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessAsync_BlankResourceName_ThrowsInvalidInput(string resourceName)
    {
        var processor = Initialize(
            new CreateIdentityProcessor_Orchestrator
            {
                SubscriptionId = TestSubscriptionId,
                ResourceGroup = "rg1",
                ResourceName = resourceName,
                Location = "eastus",
            },
            _mockPipeline);

        var exception = await Assert.ThrowsAsync<InvalidInputException>(processor.ProcessAsync);

        Assert.Equal("Identity name is required.", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessAsync_BlankResourceGroup_SendAsyncIsNotCalled(string resourceGroup)
    {
        var processor = CreateOrchestrator(tagsInput: null, resourceRestriction: null);
        processor.ResourceGroup = resourceGroup;

        await Assert.ThrowsAsync<InvalidInputException>(processor.ProcessAsync);

        _mockPipeline.Verify(p => p.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()), Times.Never);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessAsync_BlankResourceName_SendAsyncIsNotCalled(string resourceName)
    {
        var processor = CreateOrchestrator(tagsInput: null, resourceRestriction: null);
        processor.ResourceName = resourceName;

        await Assert.ThrowsAsync<InvalidInputException>(processor.ProcessAsync);

        _mockPipeline.Verify(p => p.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()), Times.Never);
    }

    [Fact]
    public async Task ProcessAsync_ValidIdentity_SendsSinglePutRequest()
    {
        string expectedPath = $"/subscriptions/{TestSubscriptionId}/resourceGroups/rg1/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id1";
        _mockPipeline
            .Setup(p => p.SendAsync(
                It.Is<HttpRequestMessage>(request =>
                    request.Method == HttpMethod.Put &&
                    request.RequestUri!.AbsolutePath == expectedPath),
                It.IsAny<IEventPublisher>()))
            .ReturnsAsync(new HttpResponseMessage(System.Net.HttpStatusCode.NoContent));
        var processor = CreateOrchestrator(tagsInput: null, resourceRestriction: null);

        await processor.ProcessAsync();

        _mockPipeline.Verify(p => p.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()), Times.Once);
    }

    [Fact]
    public async Task ProcessAsync_DirectTagsAndRestrictionsWithoutCliInputs_PreservesPowerShellBindings()
    {
        string? capturedBody = null;
        _mockPipeline
            .Setup(p => p.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()))
            .Callback<HttpRequestMessage, IEventPublisher>((req, _) =>
                capturedBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult())
            .ReturnsAsync(new HttpResponseMessage(System.Net.HttpStatusCode.NoContent));

        var processor = Initialize(
            new CreateIdentityProcessor_Orchestrator
            {
                SubscriptionId = TestSubscriptionId,
                ResourceGroup = "rg1",
                ResourceName = "id1",
                Location = "eastus",
                Tags = new Dictionary<string, string> { ["env"] = "prod" },
                ResourceRestrictionProviders = ["Microsoft.Compute"],
            },
            _mockPipeline);

        await processor.ProcessAsync();

        Assert.NotNull(capturedBody);
        Assert.Contains("\"env\":\"prod\"", capturedBody);
        Assert.Contains("Microsoft.Compute", capturedBody);
    }

    private CreateIdentityProcessor_Orchestrator CreateOrchestrator(string[]? tagsInput, string[]? resourceRestriction) =>
        Initialize(
            new CreateIdentityProcessor_Orchestrator
            {
                SubscriptionId = TestSubscriptionId,
                ResourceGroup = "rg1",
                ResourceName = "id1",
                Location = "eastus",
                TagsInput = tagsInput,
                ResourceRestriction = resourceRestriction,
            },
            _mockPipeline);
}

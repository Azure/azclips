// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Microsoft.Azure.Azclips.Extensions.MsGraph.Processors;
using Moq;

namespace Extensions.MsGraph.Tests;

public class ApplicationProcessor_OrchestratorTests
{
    private const string ApplicationIdRequiredMessage = "Application id is required.";

    private static IEventPublisher NoOpPublisher() => Mock.Of<IEventPublisher>();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DeleteApplication_BlankId_ThrowsInvalidInput(string id)
    {
        var pipeline = new FakeGraphHttpPipeline(_ => FakeGraphHttpPipeline.JsonResponse("{}"));
        var orch = new DeleteApplicationProcessor_Orchestrator { Id = id }
            .WithFakeContext(pipeline, NoOpPublisher());

        Exception? exception = await Record.ExceptionAsync(orch.ProcessAsync);

        Assert.Equal(ApplicationIdRequiredMessage, Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DeleteApplication_BlankId_DoesNotSendRequest(string id)
    {
        var pipeline = new FakeGraphHttpPipeline(_ => FakeGraphHttpPipeline.JsonResponse("{}"));
        var orch = new DeleteApplicationProcessor_Orchestrator { Id = id }
            .WithFakeContext(pipeline, NoOpPublisher());

        await Record.ExceptionAsync(orch.ProcessAsync);

        Assert.Empty(pipeline.Sent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetApplication_BlankId_ThrowsInvalidInput(string id)
    {
        var pipeline = new FakeGraphHttpPipeline(_ => FakeGraphHttpPipeline.JsonResponse("{}"));
        var orch = new GetApplicationProcessor_Orchestrator { Id = id }
            .WithFakeContext(pipeline, NoOpPublisher());

        Exception? exception = await Record.ExceptionAsync(orch.ProcessAsync);

        Assert.Equal(ApplicationIdRequiredMessage, Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetApplication_BlankId_DoesNotSendRequest(string id)
    {
        var pipeline = new FakeGraphHttpPipeline(_ => FakeGraphHttpPipeline.JsonResponse("{}"));
        var orch = new GetApplicationProcessor_Orchestrator { Id = id }
            .WithFakeContext(pipeline, NoOpPublisher());

        await Record.ExceptionAsync(orch.ProcessAsync);

        Assert.Empty(pipeline.Sent);
    }
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Microsoft.Azure.Azclips.Extensions.MsGraph.Processors;
using Moq;

namespace Extensions.MsGraph.Tests;

public class ApplicationProcessor_OrchestratorTests
{
    private const string IdRequiredMessage = "Id is required.";

    private readonly FakeGraphHttpPipeline _pipeline = new(_ => FakeGraphHttpPipeline.JsonResponse("{}"));
    private readonly IEventPublisher _publisher = Mock.Of<IEventPublisher>();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DeleteApplication_BlankId_ThrowsInvalidInput(string id)
    {
        var orch = new DeleteApplicationProcessor_Orchestrator { Id = id }
            .WithFakeContext(_pipeline, _publisher);

        Exception? exception = await Record.ExceptionAsync(orch.ProcessAsync);

        Assert.Equal(IdRequiredMessage, Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DeleteApplication_BlankId_DoesNotSendRequest(string id)
    {
        var orch = new DeleteApplicationProcessor_Orchestrator { Id = id }
            .WithFakeContext(_pipeline, _publisher);

        await Record.ExceptionAsync(orch.ProcessAsync);

        Assert.Empty(_pipeline.Sent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetApplication_BlankId_ThrowsInvalidInput(string id)
    {
        var orch = new GetApplicationProcessor_Orchestrator { Id = id }
            .WithFakeContext(_pipeline, _publisher);

        Exception? exception = await Record.ExceptionAsync(orch.ProcessAsync);

        Assert.Equal(IdRequiredMessage, Assert.IsType<InvalidInputException>(exception).Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetApplication_BlankId_DoesNotSendRequest(string id)
    {
        var orch = new GetApplicationProcessor_Orchestrator { Id = id }
            .WithFakeContext(_pipeline, _publisher);

        await Record.ExceptionAsync(orch.ProcessAsync);

        Assert.Empty(_pipeline.Sent);
    }
}

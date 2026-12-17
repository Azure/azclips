// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Runtime;

namespace Core.Engine.Tests;

/// <summary>
/// A login must drop a cached system-assigned boundary before it resolves its own upload region,
/// because the entry may have been copied with a VM image from a machine in another tenant.
/// </summary>
public class ExecutionSessionLoginBoundaryTests
{
    // Named like the Accounts extension's processor, which Core recognises by name.
    private sealed class LoginProcessor : IProcessor
    {
        public IProcessor Init(ProcessorContext context) => this;
        public Task ProcessAsync() => Task.CompletedTask;
    }

    private sealed class OtherProcessor : IProcessor
    {
        public IProcessor Init(ProcessorContext context) => this;
        public Task ProcessAsync() => Task.CompletedTask;
    }

    private sealed class SingleCommandIndex(Type processorType) : IExtensionIndex
    {
        private readonly CommandMetadata _meta = new(
            Name: processorType.Name,
            InvocationName: "x",
            Aliases: new List<string>(),
            FullName: processorType.FullName!,
            AssemblyName: processorType.Assembly.GetName().Name!,
            ProcessorType: processorType,
            Parameters: new Dictionary<string, ParameterMetadata>(),
            ParameterAliases: new Dictionary<string, string>());

        public CommandMetadata GetCommandMetadata(string name, ClientType clientType) => _meta;
        public IReadOnlyDictionary<string, CommandMetadata> GetCommandTable(ClientType clientType)
            => new Dictionary<string, CommandMetadata> { ["x"] = _meta };
        public IEnumerable<string> GetCommandKeys(ClientType clientType) => new[] { "x" };
        public IEnumerable<CommandMetadata> GetAllCommands(ClientType clientType) => new[] { _meta };
        public IReadOnlyList<string> GetVerbs() => new[] { "test" };
    }

    private static (ExecutionSession Session, List<string> Calls) CreateSession(Type processorType, ClientType clientType)
    {
        OutputStreamDelegate noop = (_, _) => Task.CompletedTask;
        var streams = new OutputStreams(noop, noop, noop, noop, noop, noop);
        var invocation = new CommandInvocation("test", "x", new Dictionary<string, object>(), IsTransient: false);
        var index = new SingleCommandIndex(processorType);
        var calls = new List<string>();
        var session = new ExecutionSession(clientType, invocation, streams)
        {
            GetExtensionVersion = () => string.Empty,
            CacheGetOrAdd = (_, _, _) => index,
            BindProcessor = (processor, _, _, _) => processor,
            ResolveProfileAsync = _ => Task.FromResult<Profile?>(new Profile { SubscriptionId = "sub-1" }),
            CreateProcessorContext = s => Task.FromResult(new ProcessorContext(null!, s.EventBus, null!, null!)),
            TagUploadRegion = _ => calls.Add("tag"),
            ResolveUploadRegionAsync = (_, _) => { calls.Add("resolve"); return Task.FromResult(UploadRegion.EU); },
            ForgetSystemAssignedBoundaryAsync = _ => { calls.Add("forget"); return Task.CompletedTask; },
        };
        return (session, calls);
    }

    [Fact]
    public async Task RunAsync_Login_ForgetsTheSystemAssignedBoundaryBeforeResolving()
    {
        var (session, calls) = CreateSession(typeof(LoginProcessor), ClientType.CLI);
        using (session)
            await session.RunAsync();

        Assert.Equal(new[] { "forget", "resolve", "tag" }, calls);
    }

    [Fact]
    public void Run_PowerShellLogin_ForgetsTheSystemAssignedBoundaryBeforeResolving()
    {
        var (session, calls) = CreateSession(typeof(LoginProcessor), ClientType.PowerShell);
        using (session)
            session.Run();

        Assert.Equal(new[] { "forget", "resolve", "tag" }, calls);
    }

    [Fact]
    public async Task RunAsync_OtherCommand_KeepsTheCachedBoundary()
    {
        var (session, calls) = CreateSession(typeof(OtherProcessor), ClientType.CLI);
        using (session)
            await session.RunAsync();

        Assert.Equal(new[] { "resolve", "tag" }, calls);
    }
}

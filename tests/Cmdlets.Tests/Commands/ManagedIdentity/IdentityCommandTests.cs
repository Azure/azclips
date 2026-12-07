// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections;
using System.Management.Automation;
using System.Net;
using System.Text.Json;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.DependencyInjection;
using Core.Engine;
using Microsoft.Azure.Azclips.Cmdlets.ManagedServiceIdentity;
using Moq;
using static Cmdlets.Tests.Commands.CommandTestHelpers;
using ManagedServiceIdentityIndex = Microsoft.Azure.Azclips.Extensions.ManagedServiceIdentity.ExtensionIndex;

namespace Cmdlets.Tests.Commands.ManagedIdentity;

/// <summary>
/// Runs user-assigned identity cmdlets in PowerShell through the real engine with a strict wire mock to check
/// rejected input and request bodies without contacting Azure.
/// </summary>
[Collection("Azclips Service Provider Tests")]
public sealed class IdentityCommandTests : IDisposable
{
    private readonly Mock<ISendAsync> _mockWire = new(MockBehavior.Strict);
    private readonly Engine _engine;

    public IdentityCommandTests()
    {
        _engine = CreateEngine(typeof(ManagedServiceIdentityIndex).Assembly, _mockWire);
        RegisterEngine(_engine);
    }

    public void Dispose()
    {
        AzclipsServiceProvider.Dispose();
        _engine.Dispose();
    }

    // ── New-AzUserAssignedIdentity ─────────────────────────────────────────────────────────────

    [Fact]
    public void Invoke_NewUserAssignedIdentityBlankResourceGroup_ThrowsInvalidInput()
    {
        using PowerShell shell = CreateShell<NewAzUserAssignedIdentityCmdlet>();
        shell.AddParameter("ResourceGroupName", "   ")
            .AddParameter("Name", "id")
            .AddParameter("Location", "westus");

        Exception? exception = Record.Exception(() => shell.Invoke());

        Assert.Equal(
            "Resource group is required.",
            Assert.IsType<InvalidInputException>(Assert.IsType<CmdletInvocationException>(exception).InnerException).Message);
        _mockWire.Verify(w => w.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()), Times.Never);
    }

    [Fact]
    public void Invoke_NewUserAssignedIdentityBlankName_ThrowsInvalidInput()
    {
        using PowerShell shell = CreateShell<NewAzUserAssignedIdentityCmdlet>();
        shell.AddParameter("ResourceGroupName", "rg")
            .AddParameter("Name", "   ")
            .AddParameter("Location", "westus");

        Exception? exception = Record.Exception(() => shell.Invoke());

        Assert.Equal(
            "Identity name is required.",
            Assert.IsType<InvalidInputException>(Assert.IsType<CmdletInvocationException>(exception).InnerException).Message);
        _mockWire.Verify(w => w.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()), Times.Never);
    }

    [Fact]
    public void Invoke_NewUserAssignedIdentityWithTagsAndRestrictions_PreservesBindingsInRequestBody()
    {
        string? capturedBody = null;
        _mockWire
            .Setup(w => w.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()))
            .Returns(async (HttpRequestMessage request, IEventPublisher _) =>
            {
                capturedBody = await request.Content!.ReadAsStringAsync();
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"name":"id","location":"westus"}"""),
                };
            });
        using PowerShell shell = CreateShell<NewAzUserAssignedIdentityCmdlet>();
        shell.AddParameter("ResourceGroupName", "rg")
            .AddParameter("Name", "id")
            .AddParameter("Location", "westus")
            .AddParameter("Tag", new Hashtable { ["env"] = "prod" })
            .AddParameter("ResourceRestriction", new[] { "Microsoft.Compute" });

        shell.Invoke();

        Assert.False(shell.HadErrors);
        Assert.NotNull(capturedBody);
        using JsonDocument body = JsonDocument.Parse(capturedBody);
        Assert.Equal("prod", body.RootElement.GetProperty("tags").GetProperty("env").GetString());
        Assert.Equal(
            ["Microsoft.Compute"],
            body.RootElement.GetProperty("properties").GetProperty("assignmentRestrictions").GetProperty("providers")
                .EnumerateArray().Select(provider => provider.GetString()));
        _mockWire.Verify(w => w.SendAsync(
            It.Is<HttpRequestMessage>(request =>
                request.Method == HttpMethod.Put &&
                request.RequestUri!.AbsolutePath == $"/subscriptions/{SubscriptionId}/resourceGroups/rg/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id"),
            It.IsAny<IEventPublisher>()), Times.Once);
        _mockWire.VerifyNoOtherCalls();
    }

    // [ValidateSet] rejects the scope while binding (Update-AzUserAssignedIdentity has the same set). The binder throws
    // the internal ParameterBindingValidationException, so the type is matched by its public base.
    [Fact]
    public void Invoke_NewUserAssignedIdentityIsolationScopeNotNoneOrRegional_ThrowsParameterBindingException()
    {
        string isolationScopeNotNoneOrRegional = "Global";
        using PowerShell shell = CreateShell<NewAzUserAssignedIdentityCmdlet>();
        shell.AddParameter("ResourceGroupName", "rg")
            .AddParameter("Name", "id")
            .AddParameter("Location", "westus")
            .AddParameter("IsolationScope", isolationScopeNotNoneOrRegional);

        Exception? exception = Record.Exception(() => shell.Invoke());

        Assert.Equal(
            "Cannot validate argument on parameter 'IsolationScope'. The argument \"Global\" does not belong to the set \"None,Regional\" specified by the ValidateSet attribute. Supply an argument that is in the set and then try the command again.",
            Assert.IsAssignableFrom<ParameterBindingException>(exception).Message);
    }
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net;
using System.Reflection;
using System.Text;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using static Cli.Tests.Commands.CommandTestHelpers;
using NetworkIndex = Microsoft.Azure.Azclips.Extensions.Network.ExtensionIndex;

namespace Cli.Tests.Commands.Network;

/// <summary>
/// Runs <c>Program.Main</c> to check what the user sees when Azure rejects the resource group read of a
/// create command. Only the sign-in, the extension lookup and the wire are replaced.
/// </summary>
[Collection("Azclips Service Provider Tests")]
public sealed class NetworkCliErrorTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("azclips-network-error-").FullName;
    private readonly string? _previousHome = Environment.GetEnvironmentVariable(HomePaths.HomeOverrideVariable);
    private readonly string? _previousAgentMode = Environment.GetEnvironmentVariable("AZCLIPS_IN_AGENT_MODE");
    private readonly TextWriter _previousError = Console.Error;
    private readonly StringWriter _error = new();
    private readonly List<HttpMethod> _methods = [];

    public NetworkCliErrorTests()
    {
        Environment.SetEnvironmentVariable(HomePaths.HomeOverrideVariable, _home);
        Environment.SetEnvironmentVariable("AZCLIPS_IN_AGENT_MODE", "1");
        File.WriteAllText(
            Path.Combine(_home, "config.json"),
            """{"agent":{"recovery":{"trigger":"off"}},"telemetry":{"enabled":false}}""");
        File.WriteAllText(
            Path.Combine(_home, "profiles.json"),
            $$"""{"default":{"name":"default","tenantId":"{{TenantId}}","subscriptionId":"{{SubscriptionId}}","cloudName":"AzureCloud","authMethod":"Browser"} }""");
        File.WriteAllText(Path.Combine(_home, "active-profile"), "default");
        File.WriteAllText(Path.Combine(_home, HomePaths.DataBoundaryCacheFileName), $$"""{"{{TenantId}}":"Global"}""");

        var wire = new Mock<ISendAsync>(MockBehavior.Strict);
        wire.Setup(w => w.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()))
            .ReturnsAsync((HttpRequestMessage request, IEventPublisher _) =>
            {
                _methods.Add(request.Method);
                return new HttpResponseMessage(HttpStatusCode.NotFound)
                {
                    RequestMessage = request,
                    Content = new StringContent(
                        """{ "error": { "code": "ResourceGroupNotFound", "message": "Resource group 'rg' could not be found." } }""",
                        Encoding.UTF8,
                        "application/json"),
                };
            });
        var wireFactory = new Mock<ISendAsyncTerminalFactory>();
        wireFactory.Setup(factory => factory.Create()).Returns(wire.Object);

        var auth = new Mock<IAuthService>();
        auth.Setup(a => a.AcquireTokenSilentlyAsync(
                It.IsAny<string[]?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>(), It.IsAny<Profile?>()))
            .ReturnsAsync(new AuthResult { AccessToken = "token", ExpiresOn = DateTimeOffset.UtcNow.AddHours(1), TenantId = TenantId, Scopes = [] });

        Assembly network = typeof(NetworkIndex).Assembly;
        var loader = new Mock<IAssemblyLoadingService>();
        loader.Setup(l => l.GetProductVersion()).Returns("0.0.0");
        loader.Setup(l => l.LoadExtension(It.IsAny<string>(), It.IsAny<string?>())).Returns(network);
        loader.Setup(l => l.LoadAllExtensions()).Returns([(new InstalledExtensionRef("Network", string.Empty, null), () => network)]);

        AzclipsServiceProvider.Dispose();
        AzclipsServiceProvider.OverrideRegistration(services =>
        {
            services.AddSingleton(wireFactory.Object);
            services.AddSingleton(auth.Object);
            services.AddSingleton(loader.Object);
        });
        Console.SetError(_error);
    }

    public void Dispose()
    {
        Console.SetError(_previousError);
        AzclipsServiceProvider.Dispose();
        Environment.SetEnvironmentVariable(HomePaths.HomeOverrideVariable, _previousHome);
        Environment.SetEnvironmentVariable("AZCLIPS_IN_AGENT_MODE", _previousAgentMode);
        Directory.Delete(_home, recursive: true);
    }

    [Theory]
    [InlineData("vnet", "create")]
    [InlineData("nsg", "create")]
    [InlineData("nic", "create", "--subnet", "default", "--vnet-name", "vnet")]
    [InlineData("public-ip", "create")]
    public async Task Main_ResourceGroupReadFails_PrintsOneErrorAndSendsNoPut(params string[] command)
    {
        int exitCode = await Core.Cli.Program.Main(["network", .. command, "-g", "rg", "-n", "name"]);

        string error = _error.ToString();
        Assert.True(exitCode == 1, $"Exit code {exitCode}.\n{error}");
        Assert.Equal(2, error.Split("could not be found").Length);
        Assert.Equal(2, error.Split("ERROR").Length);
        Assert.Contains("ResourceGroupNotFound", error);
        Assert.DoesNotContain("--location", error);
        Assert.Equal([HttpMethod.Get], _methods);
    }
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net;
using System.Text;
using System.Text.Json;
using Core.Abstractions;
using Core.Abstractions.Runtime;
using Core.Engine;
using Moq;
using static Cli.Tests.Commands.CommandTestHelpers;
using NetworkIndex = Microsoft.Azure.Azclips.Extensions.Network.ExtensionIndex;

namespace Cli.Tests.Commands.Network;

/// <summary>
/// Runs network CLI commands through the real engine and checks the request that each one sends.
/// The wire is a mock that answers every request, so no request reaches Azure.
/// </summary>
[Collection("Azclips Service Provider Tests")]
public sealed class NetworkCommandTests : IDisposable
{
    private const string PollingVariable = "TEMP_AZCLIPS_PLAYBACK_TEST_POLLING_INTERVAL";
    private const string PoolA = "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Network/networkManagers/nm/ipamPools/a";
    private const string PoolB = "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Network/networkManagers/nm/ipamPools/b";

    private static readonly string[] s_vnetCreate = ["network", "vnet", "create", "-g", "rg", "-n", "vnet", "--location", "eastus"];
    private static readonly string[] s_subnetCreate = ["network", "vnet", "subnet", "create", "-g", "rg", "--vnet-name", "vnet", "-n", "web"];

    private readonly Mock<ISendAsync> _mockWire = new(MockBehavior.Strict);
    private readonly List<(HttpMethod Method, string Path, string? Body)> _requests = [];
    private readonly List<string> _warnings = [];
    private readonly string? _previousPolling = Environment.GetEnvironmentVariable(PollingVariable);
    private readonly Engine _engine;

    public NetworkCommandTests()
    {
        // The engine waits 15 seconds between polls by default.
        Environment.SetEnvironmentVariable(PollingVariable, "0");
        _mockWire.Setup(wire => wire.SendAsync(It.IsAny<HttpRequestMessage>(), It.IsAny<IEventPublisher>()))
            .Returns(async (HttpRequestMessage request, IEventPublisher _) =>
            {
                _requests.Add((
                    request.Method,
                    request.RequestUri!.AbsolutePath,
                    request.Content is null ? null : await request.Content.ReadAsStringAsync()));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = new StringContent(
                        """{ "value": [], "name": "created", "properties": { "provisioningState": "Succeeded" } }""",
                        Encoding.UTF8,
                        "application/json"),
                };
            });
        _engine = CreateEngine(typeof(NetworkIndex).Assembly, _mockWire);
    }

    public void Dispose()
    {
        _engine.Dispose();
        Environment.SetEnvironmentVariable(PollingVariable, _previousPolling);
    }

    // ── network vnet create ────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("DropUnencrypted")]
    [InlineData("AllowUnencrypted")]
    public async Task VnetCreate_EncryptionPolicyWithoutEnable_SendsDisabledEncryption(string policy)
    {
        JsonElement properties = await RunCreateAsync([.. s_vnetCreate, "--encryption-policy", policy]);

        JsonElement encryption = properties.GetProperty("encryption");
        Assert.False(encryption.GetProperty("enabled").GetBoolean());
        Assert.Equal(policy, encryption.GetProperty("enforcement").GetString());
        Assert.Empty(_warnings);
    }

    [Fact]
    public async Task VnetCreate_IpamPoolWithoutPrefixes_OmitsAddressPrefixes()
    {
        JsonElement properties = await RunCreateAsync([.. s_vnetCreate, "--ipam-allocations", PoolA]);

        JsonElement addressSpace = properties.GetProperty("addressSpace");
        Assert.False(addressSpace.TryGetProperty("addressPrefixes", out _));
        Assert.Equal(PoolA, addressSpace.GetProperty("ipamPoolPrefixAllocations")[0].GetProperty("pool").GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task VnetCreate_BlankAddressPrefix_IsSentAndGetsNoDefault(string prefix)
    {
        JsonElement properties = await RunCreateAsync([.. s_vnetCreate, "--address-prefixes", prefix]);

        Assert.Equal([prefix], Strings(properties.GetProperty("addressSpace").GetProperty("addressPrefixes")));
    }

    [Fact]
    public async Task VnetCreate_FlowTimeoutZero_IsSent()
    {
        JsonElement properties = await RunCreateAsync([.. s_vnetCreate, "--flowtimeout", "0"]);

        Assert.Equal(0, properties.GetProperty("flowTimeoutInMinutes").GetInt32());
    }

    [Theory]
    [InlineData("address-prefix", "service-endpoints", "route-table")]
    [InlineData("address_prefix", "service_endpoints", "route_table")]
    public async Task VnetCreate_InlineSubnetKeys_AcceptHyphensAndUnderscores(string prefixKey, string endpointsKey, string routeTableKey)
    {
        JsonElement properties = await RunCreateAsync(
        [
            .. s_vnetCreate, "--subnets", "name=web",
            $"{prefixKey}=10.0.1.0/24", $"{endpointsKey}=Microsoft.Storage", $"{routeTableKey}=routes"
        ]);

        JsonElement subnet = properties.GetProperty("subnets")[0].GetProperty("properties");
        Assert.Equal("10.0.1.0/24", subnet.GetProperty("addressPrefix").GetString());
        Assert.Equal("Microsoft.Storage", subnet.GetProperty("serviceEndpoints")[0].GetProperty("service").GetString());
        Assert.EndsWith("/routeTables/routes", subnet.GetProperty("routeTable").GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("default-outbound-access")]
    [InlineData("disable-private-endpoint-network-policies")]
    [InlineData("disable-private-link-service-network-policies")]
    public async Task VnetCreate_InlineSubnetFlagWithoutValue_ThrowsInvalidInput(string key)
    {
        Exception? exception = await RunAsync([.. s_vnetCreate, "--subnets", "name=web", $"{key}="]);

        Assert.Contains(key, Assert.IsType<InvalidInputException>(exception).Message);
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task VnetCreate_InlineSubnetDelegation_IsNamedAfterTheServiceText()
    {
        JsonElement properties = await RunCreateAsync(
            [.. s_vnetCreate, "--subnets", "name=web", "delegations=Microsoft.Web.serverFarms,Microsoft.Sql/managedInstances"]);

        AssertDelegations(properties.GetProperty("subnets")[0].GetProperty("properties"));
    }

    [Fact]
    public async Task VnetCreate_IpAllocationName_ThrowsInvalidInputWithoutOptionName()
    {
        Exception? exception = await RunAsync([.. s_vnetCreate, "--ip-allocations", "allocation"]);

        string message = Assert.IsType<InvalidInputException>(exception).Message;
        Assert.Contains("'allocation'", message);
        Assert.Contains("resource ID", message);
        Assert.DoesNotContain("--", message);
        Assert.Empty(_requests);
    }

    [Theory]
    [InlineData("network vnet create -g rg -n vnet --location eastus --ipam-allocations mypool")]
    [InlineData("network vnet create -g rg -n vnet --location eastus --subnets name=web ipam-pool-prefix-allocations=mypool|256")]
    [InlineData("network vnet subnet create -g rg --vnet-name vnet -n web --ipam-allocations id=mypool")]
    public async Task Create_IpamPoolName_ThrowsInvalidInput(string commandLine)
    {
        Exception? exception = await RunAsync(commandLine.Split(' '));

        string message = Assert.IsType<InvalidInputException>(exception).Message;
        Assert.Contains("'mypool'", message);
        Assert.Contains("resource ID", message);
        Assert.Empty(_requests);
    }

    // ── network vnet subnet create ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task SubnetCreate_WithoutNetworkPolicies_SendsTheReleasedDefaults()
    {
        JsonElement properties = await RunCreateAsync([.. s_subnetCreate, "--address-prefixes", "10.0.1.0/24"]);

        Assert.Equal("Disabled", properties.GetProperty("privateEndpointNetworkPolicies").GetString());
        Assert.Equal("Enabled", properties.GetProperty("privateLinkServiceNetworkPolicies").GetString());
    }

    [Fact]
    public async Task SubnetCreate_GivenNetworkPolicies_WinOverTheDefaults()
    {
        JsonElement properties = await RunCreateAsync(
        [
            .. s_subnetCreate,
            "--private-endpoint-network-policies", "RouteTableEnabled",
            "--private-link-service-network-policies", "Disabled"
        ]);

        Assert.Equal("RouteTableEnabled", properties.GetProperty("privateEndpointNetworkPolicies").GetString());
        Assert.Equal("Disabled", properties.GetProperty("privateLinkServiceNetworkPolicies").GetString());
    }

    [Fact]
    public async Task SubnetCreate_Delegation_IsNamedAfterTheServiceText()
    {
        JsonElement properties = await RunCreateAsync(
            [.. s_subnetCreate, "--delegations", "Microsoft.Web.serverFarms", "Microsoft.Sql/managedInstances"]);

        AssertDelegations(properties);
    }

    [Theory]
    [InlineData(new[] { "number-of-ip-addresses=256", "id=" + PoolA }, new[] { PoolA + " 256" })]
    [InlineData(new[] { "number-of-ip-addresses=256", PoolA, "id=" + PoolB }, new[] { PoolA + " 256", PoolB + " " })]
    [InlineData(
        new[] { "number-of-ip-addresses=256", "id=" + PoolA, "number-of-ip-addresses=128", "id=" + PoolB },
        new[] { PoolA + " 256", PoolB + " 128" })]
    [InlineData(
        new[] { "id=" + PoolA, "number-of-ip-addresses=256", "id=" + PoolB, "number-of-ip-addresses=128" },
        new[] { PoolA + " 256", PoolB + " 128" })]
    [InlineData(
        new[] { "id=" + PoolA, "number-of-ip-addresses=256", "number-of-ip-addresses=128" },
        new[] { PoolA + " 128" })]
    public async Task SubnetCreate_IpamNumber_CanComeBeforeOrAfterThePoolId(string[] words, string[] expected)
    {
        JsonElement properties = await RunCreateAsync([.. s_subnetCreate, "--ipam-allocations", .. words]);

        Assert.Equal(expected, properties.GetProperty("ipamPoolPrefixAllocations").EnumerateArray().Select(allocation =>
        {
            string? number = allocation.TryGetProperty("numberOfIpAddresses", out JsonElement value) ? value.GetString() : null;
            return $"{allocation.GetProperty("pool").GetProperty("id").GetString()} {number}";
        }));
    }

    [Fact]
    public async Task SubnetCreate_IpamNumberInAnotherUseThanThePoolId_ThrowsInvalidInput()
    {
        Exception? exception = await RunAsync(
            [.. s_subnetCreate, "--ipam-allocations", "number-of-ip-addresses=256", "--ipam-allocations", $"id={PoolA}"]);

        Assert.Contains("number-of-ip-addresses=256", Assert.IsType<InvalidInputException>(exception).Message);
        Assert.Empty(_requests);
    }

    // ── tags and IP tags ───────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task PublicIpCreate_TagsAndIpTags_AreTrimmed()
    {
        await RunCreateAsync(
        [
            "network", "public-ip", "create", "-g", "rg", "-n", "pip", "--location", "eastus",
            "--tags", " env = dev ", " reviewed ", "--ip-tags", " RoutingPreference = Internet "
        ]);

        JsonElement body = JsonDocument.Parse(PutBody()).RootElement;
        Assert.Equal("dev", body.GetProperty("tags").GetProperty("env").GetString());
        Assert.Equal(string.Empty, body.GetProperty("tags").GetProperty("reviewed").GetString());
        JsonElement ipTag = body.GetProperty("properties").GetProperty("ipTags")[0];
        Assert.Equal("RoutingPreference", ipTag.GetProperty("ipTagType").GetString());
        Assert.Equal("Internet", ipTag.GetProperty("tag").GetString());
    }

    // ── list ───────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("vnet", "virtualNetworks")]
    [InlineData("nsg", "networkSecurityGroups")]
    [InlineData("nic", "networkInterfaces")]
    [InlineData("public-ip", "publicIPAddresses")]
    public async Task List_OnlyAnEmptyResourceGroup_ListsTheSubscription(string group, string resourceType)
    {
        Assert.Null(await RunAsync(["network", group, "list", "-g", "  "]));
        Assert.Null(await RunAsync(["network", group, "list", "-g", ""]));

        Assert.Equal(
            [
                $"/subscriptions/{SubscriptionId}/resourceGroups/%20%20/providers/Microsoft.Network/{resourceType}",
                $"/subscriptions/{SubscriptionId}/providers/Microsoft.Network/{resourceType}"
            ],
            _requests.Select(request => request.Path));
    }

    private static void AssertDelegations(JsonElement subnetProperties)
        => Assert.Equal(
            ["Microsoft.Web.serverFarms Microsoft.Web/serverFarms", "Microsoft.Sql/managedInstances Microsoft.Sql/managedInstances"],
            subnetProperties.GetProperty("delegations").EnumerateArray().Select(delegation =>
                $"{delegation.GetProperty("name").GetString()} {delegation.GetProperty("properties").GetProperty("serviceName").GetString()}"));

    private static IEnumerable<string?> Strings(JsonElement array) => array.EnumerateArray().Select(item => item.GetString());

    private async Task<JsonElement> RunCreateAsync(string[] commandLine)
    {
        Assert.Null(await RunAsync(commandLine));
        return JsonDocument.Parse(PutBody()).RootElement.GetProperty("properties");
    }

    private string PutBody() => Assert.Single(_requests, request => request.Method == HttpMethod.Put).Body!;

    private async Task<Exception?> RunAsync(string[] commandLine)
    {
        OutputStreams streams = CreateOutput([]) with
        {
            WriteWarning = (value, _) =>
            {
                _warnings.Add(value.ToString()!);
                return Task.CompletedTask;
            },
        };
        using ISession session = _engine.OpenExecutionSession(CreateInvocation("Network", commandLine), streams);
        return await Record.ExceptionAsync(session.RunAsync);
    }
}

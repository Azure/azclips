// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json;
using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Network.Models;
using Tests.Recording;

namespace Scenario.Tests;

[Collection("Scenario Tests")]
public class SubnetScenarioTests
{
    private const string SubscriptionId = "00000000-0000-0000-0000-000000000000";
    private const string ResourceGroupName = "scenario-subnet-rg";
    private const string VirtualNetworkName = "scenario-vnet";
    private const string SubnetName = "scenario-subnet";

    [Fact]
    public void CreateShowListDelete_ReplaysThroughTheCliSurface()
    {
        var record = RecordFromCli();

        using var cli = new ScenarioHost(
            ClientType.CLI,
            new RecordPlaybackInterceptor(RecorderMode.Playback, record),
            extensions: [ExtensionUnderTest.Network]);

        AssertSubnet(Assert.Single(cli.RunCli(CreateArgs())));
        AssertSubnet(Assert.Single(cli.RunCli(ShowArgs())));
        var listed = Assert.IsType<List<Subnet>>(Assert.Single(cli.RunCli(ListArgs())));
        Assert.Collection(
            listed,
            subnet => AssertSubnet(subnet),
            subnet => AssertSubnet(subnet, "scenario-subnet-page-2"));
        cli.RunCli(DeleteArgs());
    }

    [Fact]
    public void Create_UsesLegacyShape_AndDeletePollsOnlyTheOperationUri()
    {
        var record = RecordFromCli();
        var create = record.Entries.First(entry => entry.Request.Method == "PUT");

        Assert.Contains($"/virtualNetworks/{VirtualNetworkName}/subnets/{SubnetName}", create.Request.Uri);
        Assert.Contains("api-version=2026-05-01", create.Request.Uri);
        Assert.Contains("\"addressPrefixes\":[\"10.20.1.0/24\"]", create.Request.Body);
        Assert.DoesNotContain("\"addressPrefix\":", create.Request.Body);
        Assert.Contains("\"service\":\"Microsoft.Storage\"", create.Request.Body);
        Assert.Contains("\"serviceName\":\"Microsoft.Web/serverFarms\"", create.Request.Body);
        Assert.Contains("\"defaultOutboundAccess\":false", create.Request.Body);
        Assert.DoesNotContain("networkSecurityGroup", create.Request.Body);
        Assert.Contains(record.Entries, entry => entry.Request.Uri.Contains("/operations/subnet-create"));

        var deleteIndex = record.Entries.FindIndex(entry => entry.Request.Method == "DELETE");
        var afterDelete = record.Entries.Skip(deleteIndex + 1).ToList();
        Assert.NotEmpty(afterDelete);
        Assert.All(afterDelete, entry => Assert.Contains("/operations/subnet-delete", entry.Request.Uri));
    }

    // Spec: network-subnets-tests, T2.
    [Fact]
    public void Create_LinksResourcesByNameAndById()
    {
        AssertLinks(ResourceGroupName, (_, name) => name);
        AssertLinks("other-rg", (id, _) => id);

        static void AssertLinks(string groupName, Func<string, string, string> value)
        {
            var networkIds = $"/subscriptions/{SubscriptionId}/resourceGroups/{groupName}/providers/Microsoft.Network";
            var nsgId = $"{networkIds}/networkSecurityGroups/nsg1";
            var routeTableId = $"{networkIds}/routeTables/rt1";
            var natGatewayId = $"{networkIds}/natGateways/nat1";
            var policyId = $"{networkIds}/serviceEndpointPolicies/policy1";

            var (properties, subnet) = Create(
                "--address-prefixes", "10.0.1.0/24",
                "--network-security-group", value(nsgId, "nsg1"),
                "--route-table", value(routeTableId, "rt1"),
                "--nat-gateway", value(natGatewayId, "nat1"),
                "--service-endpoints", "Microsoft.Storage",
                "--service-endpoint-policy", value(policyId, "policy1"));

            Assert.Equal(nsgId, properties.GetProperty("networkSecurityGroup").GetProperty("id").GetString());
            Assert.Equal(routeTableId, properties.GetProperty("routeTable").GetProperty("id").GetString());
            Assert.Equal(natGatewayId, properties.GetProperty("natGateway").GetProperty("id").GetString());
            Assert.Equal(policyId, Assert.Single(properties.GetProperty("serviceEndpointPolicies").EnumerateArray()).GetProperty("id").GetString());
            Assert.Equal(nsgId, subnet.NetworkSecurityGroupId);
            Assert.Equal(routeTableId, subnet.RouteTableId);
            Assert.Equal(natGatewayId, subnet.NatGatewayId);
            Assert.Equal(policyId, Assert.Single(subnet.ServiceEndpointPolicies ?? []).Id);
        }
    }

    // Spec: network-subnets-tests, T3.
    [Fact]
    public void Create_WithAnIpamPool_SendsNoAddressPrefix()
    {
        const string poolId = $"/subscriptions/{SubscriptionId}/resourceGroups/{ResourceGroupName}/providers/Microsoft.Network/networkManagers/scenario-manager/ipamPools/scenario-pool";

        var (properties, subnet) = Create(
            "--address-prefixes", "10.0.1.0/24",
            "--ipam-allocations", $"id={poolId}", "number-of-ip-addresses=5");

        var sent = Assert.Single(properties.GetProperty("ipamPoolPrefixAllocations").EnumerateArray());
        Assert.Contains($"\"{poolId}\"", sent.GetRawText());
        Assert.Equal("5", sent.GetProperty("numberOfIpAddresses").GetString());
        Assert.False(properties.TryGetProperty("addressPrefixes", out _));
        Assert.False(properties.TryGetProperty("addressPrefix", out _));

        var allocation = Assert.Single(subnet.IpamPoolPrefixAllocations ?? []);
        Assert.Equal(poolId, allocation.PoolId);
        Assert.Equal("5", allocation.NumberOfIpAddresses);
    }

    // Spec: network-subnets-tests, T4.
    [Theory]
    [InlineData("Enabled", "Enabled", "--disable-private-endpoint-network-policies", "false")]
    [InlineData("Disabled", "Disabled", "--disable-private-endpoint-network-policies", "true", "--disable-private-link-service-network-policies", "true")]
    [InlineData("NetworkSecurityGroupEnabled", "Disabled", "--private-endpoint-network-policies", "NetworkSecurityGroupEnabled", "--private-link-service-network-policies", "Disabled")]
    public void Create_SendsTheNetworkPolicies(string privateEndpoint, string privateLinkService, params string[] options)
    {
        var (properties, subnet) = Create(["--address-prefixes", "10.0.1.0/24", .. options]);

        Assert.Equal(privateEndpoint, properties.GetProperty("privateEndpointNetworkPolicies").GetString());
        Assert.Equal(privateLinkService, properties.GetProperty("privateLinkServiceNetworkPolicies").GetString());
        Assert.Equal(privateEndpoint, subnet.PrivateEndpointNetworkPolicies);
        Assert.Equal(privateLinkService, subnet.PrivateLinkServiceNetworkPolicies);
    }

    // Spec: network-subnets-tests, T5.
    [Fact]
    public void Create_SendsTheSharingScopeAndManyPrefixes()
    {
        var (properties, subnet) = Create("--address-prefixes", "10.0.1.0/24", "--default-outbound-access", "false", "--sharing-scope", "Tenant");
        Assert.Equal("Tenant", properties.GetProperty("sharingScope").GetString());
        Assert.False(properties.GetProperty("defaultOutboundAccess").GetBoolean());
        Assert.Equal("Tenant", subnet.SharingScope);
        Assert.False(subnet.DefaultOutboundAccess);

        (properties, subnet) = Create("--address-prefixes", "10.0.1.0/28", "10.0.2.0/28");
        Assert.Equal(["10.0.1.0/28", "10.0.2.0/28"], properties.GetProperty("addressPrefixes").EnumerateArray().Select(prefix => prefix.GetString()));
        Assert.False(properties.TryGetProperty("addressPrefix", out _));
        Assert.Equal(["10.0.1.0/28", "10.0.2.0/28"], subnet.AddressPrefixes ?? []);
    }

    /// <summary>Creates one subnet on a new fake backend. Returns the properties in the request and the output.</summary>
    private static (JsonElement Properties, Subnet Output) Create(params string[] options)
    {
        var record = new SessionRecord();
        using var host = new ScenarioHost(
            ClientType.CLI,
            new RecordPlaybackInterceptor(RecorderMode.Record, record),
            new FakeSubnetArmBackend(SubscriptionId, ResourceGroupName, VirtualNetworkName),
            extensions: [ExtensionUnderTest.Network]);

        var subnet = Assert.IsType<Subnet>(Assert.Single(host.RunCli(
        [
            "network", "vnet", "subnet", "create",
            "--subscription-id", SubscriptionId,
            "--resource-group", ResourceGroupName,
            "--vnet-name", VirtualNetworkName,
            "--name", SubnetName,
            .. options,
        ])));
        var put = Assert.Single(record.Entries, entry => entry.Request.Method == "PUT");
        using var body = JsonDocument.Parse(put.Request.Body!);
        return (body.RootElement.GetProperty("properties").Clone(), subnet);
    }

    private static SessionRecord RecordFromCli()
    {
        var record = new SessionRecord();
        using var host = new ScenarioHost(
            ClientType.CLI,
            new RecordPlaybackInterceptor(RecorderMode.Record, record),
            new FakeSubnetArmBackend(SubscriptionId, ResourceGroupName, VirtualNetworkName),
            extensions: [ExtensionUnderTest.Network]);

        AssertSubnet(Assert.Single(host.RunCli(CreateArgs())));
        AssertSubnet(Assert.Single(host.RunCli(ShowArgs())));
        Assert.Equal(2, Assert.IsType<List<Subnet>>(Assert.Single(host.RunCli(ListArgs()))).Count);
        host.RunCli(DeleteArgs());
        return record;
    }

    private static string[] CreateArgs() =>
    [
        "network", "vnet", "subnet", "create",
        "--subscription-id", SubscriptionId,
        "--resource-group", ResourceGroupName,
        "--vnet-name", VirtualNetworkName,
        "--name", SubnetName,
        "--address-prefixes", "10.20.1.0/24",
        "--service-endpoints", "Microsoft.Storage",
        "--delegations", "Microsoft.Web/serverFarms",
        "--default-outbound-access", "false"
    ];

    private static string[] ShowArgs() =>
    [
        "network", "vnet", "subnet", "show",
        "--subscription-id", SubscriptionId,
        "--resource-group", ResourceGroupName,
        "--vnet-name", VirtualNetworkName,
        "--name", SubnetName
    ];

    private static string[] ListArgs() =>
    [
        "network", "vnet", "subnet", "list",
        "--subscription-id", SubscriptionId,
        "--resource-group", ResourceGroupName,
        "--vnet-name", VirtualNetworkName
    ];

    private static string[] DeleteArgs() =>
    [
        "network", "vnet", "subnet", "delete",
        "--subscription-id", SubscriptionId,
        "--resource-group", ResourceGroupName,
        "--vnet-name", VirtualNetworkName,
        "--name", SubnetName
    ];

    private static void AssertSubnet(object output, string expectedName = SubnetName)
    {
        var subnet = Assert.IsType<Subnet>(output);
        Assert.Equal(expectedName, subnet.Name);
        Assert.Equal("10.20.1.0/24", Assert.Single(subnet.AddressPrefixes ?? []));
        Assert.Equal("Microsoft.Storage", Assert.Single(subnet.ServiceEndpoints ?? []).Service);
        Assert.Equal("Microsoft.Web/serverFarms", Assert.Single(subnet.Delegations ?? []).ServiceName);
        Assert.False(subnet.DefaultOutboundAccess);
    }
}

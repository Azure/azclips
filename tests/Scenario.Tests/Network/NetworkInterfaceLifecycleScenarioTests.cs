// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net;
using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Network.Models;
using Tests.Common.Recording;
using Tests.Recording;

namespace Scenario.Tests;

/// <summary>
/// Runs the network interface lifecycle against live Azure in Record and Live modes. The CLI makes the
/// recording. Playback runs both surfaces from it and compares the request bodies. The CLI gives names
/// and PowerShell gives IDs, so the comparison also checks how the CLI makes IDs from names. The offline
/// tests are in <see cref="NetworkInterfaceScenarioTests"/>.
/// </summary>
[Collection("Scenario Tests")]
public class NetworkInterfaceLifecycleScenarioTests
{
    private const string SubscriptionId = "00000000-0000-0000-0000-000000000000";
    private const string GroupName = "scenario-nic-lifecycle-rg";
    private const string NicName = "scenario-nic";
    private const string VNetName = "scenario-vnet";
    private const string NsgName = "scenario-nsg";
    private const string PipName = "scenario-pip";
    private const string Location = "westus2";
    private const string Expand = "ipConfigurations/publicIPAddress";

    // Spec: network-network-interfaces-tests, T1.
    [Fact]
    [Trait("Category", "Live")]
    [Trait("Module", "Network")]
    public void CreateShowListDeleteNetworkInterface()
    {
        var recording = SessionRecordFiles.OpenSession(
            typeof(NetworkInterfaceLifecycleScenarioTests),
            nameof(CreateShowListDeleteNetworkInterface),
            new DefaultRequestMatcher(matchBody: true));
        ExtensionUnderTest[] extensions = [ExtensionUnderTest.Resources, ExtensionUnderTest.Network];

        if (recording.UsesLiveServices)
        {
            var groupName = TestRun.ScopedName(GroupName, recording.Mode);
            using var host = new ScenarioHost(ClientType.CLI, recording.CreateInterceptor(), useLiveAuth: true, extensions: extensions);

            var subscriptionId = host.LiveSubscriptionId();
            try
            {
                RunCliLifecycle(host, subscriptionId, groupName);
                recording.Save();
            }
            finally
            {
                // After the save, so the delete never lands in the recording.
                try { host.RunCli("group", "delete", "--subscription-id", subscriptionId, "--name", groupName); } catch { }
            }
            return;
        }

        using (var cli = new ScenarioHost(ClientType.CLI, recording.CreateInterceptor(), extensions: extensions))
        {
            RunCliLifecycle(cli, SubscriptionId, GroupName);
        }

        using (var ps = new ScenarioHost(ClientType.PowerShell, recording.CreateInterceptor(), extensions: extensions))
        {
            RunPowerShellLifecycle(ps);
        }
    }

    private static void RunCliLifecycle(ScenarioHost cli, string subscriptionId, string groupName)
    {
        IReadOnlyList<object> Run(params string[] args)
            => cli.RunCli([.. args, "--subscription-id", subscriptionId, "--resource-group", groupName]);
        var networkIds = NetworkIds(subscriptionId, groupName);

        cli.RunCli("group", "create", "--subscription-id", subscriptionId, "--name", groupName, "--location", Location);
        Run("network", "vnet", "create", "--name", VNetName, "--location", Location, "--address-prefixes", "10.0.0.0/16",
            "--subnets", "name=default", "address-prefixes=10.0.0.0/24");
        Run("network", "nsg", "create", "--name", NsgName, "--location", Location);
        Run("network", "public-ip", "create", "--name", PipName, "--location", Location, "--sku", "Standard", "--allocation-method", "Static");

        // The location comes from the resource group.
        AssertMinimal(Assert.Single(Run("network", "nic", "create", "--name", NicName, "--vnet-name", VNetName, "--subnet", "default")));
        AssertFull(Assert.Single(Run(
            "network", "nic", "create",
            "--name", NicName,
            "--location", Location,
            "--vnet-name", VNetName,
            "--subnet", "default",
            "--public-ip-address", PipName,
            "--network-security-group", NsgName,
            "--private-ip-address", "10.0.0.10",
            "--accelerated-networking", "true",
            "--ip-forwarding", "true",
            "--internal-dns-name", "test",
            "--dns-servers", "10.0.0.4",
            "--tags", "env=scenario")), networkIds);
        AssertReplaced(Assert.Single(Run(
            "network", "nic", "create",
            "--name", NicName,
            "--location", Location,
            "--subnet", $"{networkIds}/virtualNetworks/{VNetName}/subnets/default",
            "--public-ip-address", $"{networkIds}/publicIPAddresses/{PipName}",
            "--network-security-group", $"{networkIds}/networkSecurityGroups/{NsgName}")), networkIds);

        Assert.Null(ShownPublicIpName(Run("network", "nic", "show", "--name", NicName)));
        Assert.Equal(PipName, ShownPublicIpName(Run("network", "nic", "show", "--name", NicName, "--expand", Expand)));
        Assert.Equal(NicName, Assert.Single(Listed(Run("network", "nic", "list"))).Name);
        Assert.Empty(Run("network", "nic", "delete", "--name", NicName));
        Assert.Empty(Listed(Run("network", "nic", "list")));
        AssertNotFound(() => Run("network", "nic", "show", "--name", NicName));
    }

    private static void RunPowerShellLifecycle(ScenarioHost ps)
    {
        IReadOnlyList<object> Run(string command, Dictionary<string, object>? parameters = null)
            => ps.RunPowerShell(command, new Dictionary<string, object>(parameters ?? [])
            {
                ["SubscriptionId"] = SubscriptionId,
                ["ResourceGroupName"] = GroupName,
            }, extension: "Network");
        var networkIds = NetworkIds(SubscriptionId, GroupName);

        ps.RunPowerShell("New-AzResourceGroup", new Dictionary<string, object>
        {
            ["SubscriptionId"] = SubscriptionId,
            ["Name"] = GroupName,
            ["Location"] = Location,
        }, extension: "Resources");
        Run("New-AzVirtualNetwork", new()
        {
            ["Name"] = VNetName,
            ["Location"] = Location,
            ["AddressPrefix"] = new List<string> { "10.0.0.0/16" },
            ["Subnet"] = new List<List<string>> { new() { "Name=default", "AddressPrefixes=10.0.0.0/24" } },
        });
        Run("New-AzNetworkSecurityGroup", new() { ["Name"] = NsgName, ["Location"] = Location });
        Run("New-AzPublicIpAddress", new()
        {
            ["Name"] = PipName,
            ["Location"] = Location,
            ["Sku"] = "Standard",
            ["AllocationMethod"] = "Static",
        });

        Dictionary<string, object> minimal = new()
        {
            ["Name"] = NicName,
            ["Location"] = Location,
            ["SubnetId"] = $"{networkIds}/virtualNetworks/{VNetName}/subnets/default",
        };
        Dictionary<string, object> linked = new(minimal)
        {
            ["PublicIpAddressId"] = $"{networkIds}/publicIPAddresses/{PipName}",
            ["NetworkSecurityGroupId"] = $"{networkIds}/networkSecurityGroups/{NsgName}",
        };
        AssertMinimal(Assert.Single(Run("New-AzNetworkInterface", minimal)));
        AssertFull(Assert.Single(Run("New-AzNetworkInterface", new(linked)
        {
            ["PrivateIpAddress"] = "10.0.0.10",
            ["EnableAcceleratedNetworking"] = true,
            ["EnableIPForwarding"] = true,
            ["InternalDnsNameLabel"] = "test",
            ["DnsServer"] = new List<string> { "10.0.0.4" },
            ["Tag"] = new List<string> { "env=scenario" },
        })), networkIds);
        AssertReplaced(Assert.Single(Run("New-AzNetworkInterface", linked)), networkIds);

        Dictionary<string, object> named = new() { ["Name"] = NicName };
        Assert.Null(ShownPublicIpName(Run("Get-AzNetworkInterface_Get", named)));
        Assert.Equal(PipName, ShownPublicIpName(Run("Get-AzNetworkInterface_Get", new(named) { ["ExpandResource"] = Expand })));
        Assert.Equal(NicName, Assert.Single(Listed(Run("Get-AzNetworkInterface_List"))).Name);
        Assert.Empty(Run("Remove-AzNetworkInterface", named));
        Assert.Empty(Listed(Run("Get-AzNetworkInterface_List")));
        AssertNotFound(() => Run("Get-AzNetworkInterface_Get", named));
    }

    private static string NetworkIds(string subscriptionId, string groupName)
        => $"/subscriptions/{subscriptionId}/resourceGroups/{groupName}/providers/Microsoft.Network";

    private static List<NetworkInterface> Listed(IReadOnlyList<object> outputs)
        => Assert.IsType<List<NetworkInterface>>(Assert.Single(outputs));

    private static string? ShownPublicIpName(IReadOnlyList<object> outputs)
    {
        var nic = Assert.IsType<NetworkInterface>(Assert.Single(outputs));
        Assert.Equal(NicName, nic.Name);
        return Assert.Single(nic.IpConfigurations ?? []).PublicIpAddressName;
    }

    private static void AssertNotFound(Action show)
        => Assert.Equal(HttpStatusCode.NotFound, Assert.IsType<HttpRequestException>(Assert.ThrowsAny<Exception>(show)).StatusCode);

    private static void AssertMinimal(object output)
    {
        var nic = Assert.IsType<NetworkInterface>(output);
        Assert.Equal(Location, nic.Location);
        Assert.Equal("Succeeded", nic.ProvisioningState);
        Assert.Null(nic.NetworkSecurityGroupId);

        var ipConfiguration = Assert.Single(nic.IpConfigurations ?? []);
        Assert.Equal("ipconfig1", ipConfiguration.Name);
        Assert.Equal("Dynamic", ipConfiguration.PrivateIPAllocationMethod);
        Assert.Null(ipConfiguration.PublicIpAddressId);
    }

    private static void AssertFull(object output, string networkIds)
    {
        var nic = Assert.IsType<NetworkInterface>(output);
        AssertLinks(nic, networkIds);
        Assert.True(nic.EnableAcceleratedNetworking);
        Assert.True(nic.EnableIPForwarding);
        Assert.Equal("test", nic.DnsSettingsInternalDnsNameLabel);
        Assert.Equal(["10.0.0.4"], nic.DnsSettingsDnsServers ?? []);
        Assert.Equal("scenario", nic.Tags?["env"]);

        var ipConfiguration = Assert.Single(nic.IpConfigurations ?? []);
        Assert.Equal("Static", ipConfiguration.PrivateIPAllocationMethod);
        Assert.Equal("10.0.0.10", ipConfiguration.PrivateIPAddress);
    }

    // A create replaces the resource, so the values of the create before it are gone.
    private static void AssertReplaced(object output, string networkIds)
    {
        var nic = Assert.IsType<NetworkInterface>(output);
        AssertLinks(nic, networkIds);
        Assert.False(nic.EnableIPForwarding);
        Assert.Equal("Dynamic", Assert.Single(nic.IpConfigurations ?? []).PrivateIPAllocationMethod);
    }

    private static void AssertLinks(NetworkInterface nic, string networkIds)
    {
        Assert.Equal($"{networkIds}/networkSecurityGroups/{NsgName}", nic.NetworkSecurityGroupId, ignoreCase: true);
        Assert.Equal($"{networkIds}/publicIPAddresses/{PipName}", Assert.Single(nic.IpConfigurations ?? []).PublicIpAddressId, ignoreCase: true);
    }
}

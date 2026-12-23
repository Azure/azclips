// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections;
using Core.Abstractions;
using Microsoft.Azure.Azclips.Cmdlets.Network;
using Microsoft.Azure.Azclips.Extensions.Network.Models;
using Tests.Common.Recording;
using Tests.Recording;

namespace Scenario.Tests;

/// <summary>
/// Runs the public IP address lifecycle against live Azure in Record and Live modes. The CLI makes the
/// recording. Playback runs the CLI and the real PowerShell cmdlets from it and compares the request
/// bodies. The offline tests are in <see cref="PublicIpScenarioTests"/>.
/// </summary>
[Collection("Scenario Tests")]
public class PublicIpLifecycleScenarioTests
{
    private const string SubscriptionId = "00000000-0000-0000-0000-000000000000";
    private const string GroupName = "scenario-pip-lifecycle-rg";
    private const string DefaultName = "scenario-pip-default";
    private const string FullName = "scenario-pip-full";
    private const string DnsLabel = "scenario-pip-dns";
    private const string Location = "eastus2";

    // Spec: network-public-ip-addresses-tests, T1.
    [Fact]
    [Trait("Category", "Live")]
    [Trait("Module", "Network")]
    public void CreateShowListDeletePublicIpAddress()
    {
        var recording = SessionRecordFiles.OpenSession(
            typeof(PublicIpLifecycleScenarioTests),
            nameof(CreateShowListDeletePublicIpAddress),
            new DefaultRequestMatcher(matchBody: true));
        ExtensionUnderTest[] extensions = [ExtensionUnderTest.Resources, ExtensionUnderTest.Network];

        if (recording.UsesLiveServices)
        {
            var groupName = TestRun.ScopedName(GroupName, recording.Mode);
            using var host = new ScenarioHost(ClientType.CLI, recording.CreateInterceptor(), useLiveAuth: true, extensions: extensions);

            var subscriptionId = host.LiveSubscriptionId();
            try
            {
                // A DNS label must be unique in the region, so it has the run suffix too.
                RunCliLifecycle(host, subscriptionId, groupName, TestRun.ScopedName(DnsLabel, recording.Mode));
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
            RunCliLifecycle(cli, SubscriptionId, GroupName, DnsLabel);
        }

        using (var ps = new ScenarioHost(ClientType.PowerShell, recording.CreateInterceptor(), extensions: extensions))
        {
            RunPowerShellLifecycle(ps);
        }
    }

    private static void RunCliLifecycle(ScenarioHost cli, string subscriptionId, string groupName, string dnsLabel)
    {
        IReadOnlyList<object> Run(string action, params string[] args) => cli.RunCli(
            ["network", "public-ip", action, "--subscription-id", subscriptionId, "--resource-group", groupName, .. args]);

        cli.RunCli("group", "create", "--subscription-id", subscriptionId, "--name", groupName, "--location", Location);

        // The location comes from the resource group.
        AssertDefault(Assert.Single(Run("create", "--name", DefaultName)));
        AssertFull(Assert.Single(Run(
            "create",
            "--name", FullName,
            "--location", Location,
            "--sku", "Standard",
            "--allocation-method", "Static",
            "--zone", "1", "2", "3",
            "--dns-name", dnsLabel,
            "--idle-timeout", "15",
            "--tags", "env=scenario")), dnsLabel);
        AssertFull(Assert.Single(Run("show", "--name", FullName)), dnsLabel);
        AssertNames([DefaultName, FullName], Listed(Run("list")));
        Assert.Empty(Run("delete", "--name", DefaultName));
        AssertNames([FullName], Listed(Run("list")));
    }

    private static void RunPowerShellLifecycle(ScenarioHost ps)
    {
        Dictionary<string, object> group = new()
        {
            ["SubscriptionId"] = SubscriptionId,
            ["ResourceGroupName"] = GroupName,
        };

        ps.RunPowerShell("New-AzResourceGroup", new Dictionary<string, object>
        {
            ["SubscriptionId"] = SubscriptionId,
            ["Name"] = GroupName,
            ["Location"] = Location,
        }, extension: "Resources");

        AssertDefault(Assert.Single(ps.RunPowerShellCmdlet<NewPublicIpAddressCmdlet>(new Dictionary<string, object>(group)
        {
            ["Name"] = DefaultName,
            ["Location"] = Location,
        })));

        // Each hashtable has one entry, because the order of more entries is not fixed.
        AssertFull(Assert.Single(ps.RunPowerShellCmdlet<NewPublicIpAddressCmdlet>(new Dictionary<string, object>(group)
        {
            ["Name"] = FullName,
            ["Location"] = Location,
            ["Sku"] = "Standard",
            ["AllocationMethod"] = "Static",
            ["Zone"] = new[] { "1", "2", "3" },
            ["DomainNameLabel"] = DnsLabel,
            ["IdleTimeoutInMinutes"] = 15,
            ["Tag"] = new Hashtable { ["env"] = "scenario" },
        })), DnsLabel);
        AssertFull(Assert.Single(ps.RunPowerShellCmdlet<GetPublicIpAddressCmdlet>(
            new Dictionary<string, object>(group) { ["Name"] = FullName })), DnsLabel);

        // The cmdlet writes each list item as one pipeline object.
        AssertNames([DefaultName, FullName], ps.RunPowerShellCmdlet<GetPublicIpAddressCmdlet>(group).Cast<PublicIPAddress>());
        Assert.Equal([true], ps.RunPowerShellCmdlet<RemovePublicIpAddressCmdlet>(new Dictionary<string, object>(group)
        {
            ["Name"] = DefaultName,
            ["Force"] = true,
            ["PassThru"] = true,
        }));
        AssertNames([FullName], ps.RunPowerShellCmdlet<GetPublicIpAddressCmdlet>(group).Cast<PublicIPAddress>());
    }

    private static List<PublicIPAddress> Listed(IReadOnlyList<object> outputs)
        => Assert.IsType<List<PublicIPAddress>>(Assert.Single(outputs));

    private static void AssertNames(string[] expected, IEnumerable<PublicIPAddress> addresses)
        => Assert.Equal(expected, addresses.Select(address => address.Name).Order(StringComparer.Ordinal));

    private static void AssertDefault(object output)
    {
        var address = Assert.IsType<PublicIPAddress>(output);
        Assert.Equal(DefaultName, address.Name);
        Assert.Equal(Location, address.Location);
        Assert.Equal("Succeeded", address.ProvisioningState);
        Assert.Equal("Standard", address.SkuName);
        Assert.Equal("Regional", address.SkuTier);
        Assert.Equal("Static", address.PublicIPAllocationMethod);
        Assert.Equal("IPv4", address.PublicIPAddressVersion);
        Assert.Equal(4, address.IdleTimeoutInMinutes);
        Assert.Null(address.DnsSettingsDomainNameLabel);
    }

    private static void AssertFull(object output, string dnsLabel)
    {
        var address = Assert.IsType<PublicIPAddress>(output);
        Assert.Equal(FullName, address.Name);
        Assert.Equal("Succeeded", address.ProvisioningState);
        Assert.Equal("Standard", address.SkuName);
        Assert.Equal(["1", "2", "3"], (address.Zones ?? []).Order(StringComparer.Ordinal));
        Assert.Equal(dnsLabel, address.DnsSettingsDomainNameLabel);
        Assert.Equal(15, address.IdleTimeoutInMinutes);
        Assert.Equal("scenario", address.Tags?["env"]);
    }
}

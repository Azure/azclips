using System.Collections;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Net;
using System.Text.Json;
using Core.Abstractions;
using Tests.Recording;
using Microsoft.Azure.Azclips.Cmdlets.Network;
using Microsoft.Azure.Azclips.Extensions.Network.Models;
using Tests.Common.Recording;

namespace Scenario.Tests;

/// <summary>
/// Exercises the virtual network lifecycle through the real dispatcher/binder and ARM request
/// pipeline on both client surfaces. Record mode captures the CLI dispatcher and real PowerShell
/// cmdlet workflows against live Azure; playback replays the recordings without credentials.
/// <para>
/// The create covers the parameters that legacy <c>az network vnet create</c> and
/// <c>New-AzVirtualNetwork</c> callers rely on: a compound subnet declaration, DNS servers,
/// tags, and a flow timeout.
/// </para>
/// <para>
/// The request-shape and delete-polling tests record in memory against
/// <see cref="FakeVirtualNetworkArmBackend"/>, which answers like the committed live recording.
/// </para>
/// </summary>
[Collection("Scenario Tests")]
public class VNetScenarioTests
{
    private const string SubscriptionId = "00000000-0000-0000-0000-000000000000";
    private const string ResourceGroupName = "scenario-vnet-rg";
    private const string VNetName = "scenario-vnet";
    private const string Location = "westus2";

    // The live groups have their own names. The recorder replaces the run suffix only after a name
    // with lower-case letters and hyphens.
    private const string LifecycleGroupName = "scenario-vnet-lifecycle-rg";
    private const string CmdletGroupName = "scenario-vnet-cmdlets-rg";
    private const string NsgName = "scenario-nsg";
    private const string NicName = "scenario-nic";
    private const string MinimalVNetName = "scenario-vnet-min";
    private const string EncryptedVNetName = "scenario-vnet-enc";

    /// <summary>
    /// One live lifecycle for virtual networks, subnets and network security groups. The CLI records
    /// it, and both surfaces replay it with the request bodies compared. PowerShell has no subnet
    /// commands, so it does not run the subnet steps.
    /// </summary>
    // Specs: network-virtual-networks-tests T1 and T2, network-subnets-tests T1,
    // network-network-security-groups-tests T1.
    [Fact]
    [Trait("Category", "Live")]
    [Trait("Module", "Network")]
    public void CreateShowListDeleteVirtualNetwork()
    {
        // The subscription list returns the virtual networks of other people too. The sanitizer keeps
        // only the ones in the group of this test.
        var recording = SessionRecordFiles.OpenSession(
            typeof(VNetScenarioTests),
            nameof(CreateShowListDeleteVirtualNetwork),
            new DefaultRequestMatcher(matchBody: true),
            RecordingSanitizers.Default.With([new ResourceGroupListSanitizer(LifecycleGroupName)]));
        ExtensionUnderTest[] extensions = [ExtensionUnderTest.Resources, ExtensionUnderTest.Network];

        if (recording.UsesLiveServices)
        {
            var groupName = TestRun.ScopedName(LifecycleGroupName, recording.Mode);
            var interceptor = recording.CreateInterceptor();
            using var host = new ScenarioHost(ClientType.CLI, interceptor, useLiveAuth: true, extensions: extensions);

            var subscriptionId = host.LiveSubscriptionId();
            try
            {
                RunCliLifecycle(host, interceptor, subscriptionId, groupName);
                recording.Save();
            }
            finally
            {
                // After the save, so the delete never lands in the recording.
                try { host.RunCli("group", "delete", "--subscription-id", subscriptionId, "--name", groupName); } catch { }
            }
            return;
        }

        var cliInterceptor = recording.CreateInterceptor();
        using (var cli = new ScenarioHost(ClientType.CLI, cliInterceptor, extensions: extensions))
        {
            RunCliLifecycle(cli, cliInterceptor, SubscriptionId, LifecycleGroupName);
        }

        var psInterceptor = recording.CreateInterceptor();
        using (var ps = new ScenarioHost(ClientType.PowerShell, psInterceptor, extensions: extensions))
        {
            RunPowerShellLifecycle(ps, psInterceptor);
        }
    }

    private static void RunCliLifecycle(ScenarioHost cli, RecordPlaybackInterceptor interceptor, string subscriptionId, string groupName)
    {
        IReadOnlyList<object> Run(params string[] args) => cli.RunCli([.. args, "--subscription-id", subscriptionId]);
        IReadOnlyList<object> RunInGroup(params string[] args) => Run([.. args, "--resource-group", groupName]);

        Run("group", "create", "--name", groupName, "--location", Location);

        // Security group T1: the location comes from the resource group.
        var nsg = AssertNsg(Assert.Single(RunInGroup("network", "nsg", "create", "--name", NsgName, "--tags", "foo=doo")));
        AssertNsgBody(interceptor);
        AssertNsg(Assert.Single(RunInGroup("network", "nsg", "show", "--name", NsgName)));
        AssertNsg(Assert.Single(ListOf<NetworkSecurityGroup>(RunInGroup("network", "nsg", "list"))));

        // Virtual network T1.
        var vnet = AssertLifecycleVNet(Assert.Single(RunInGroup(
            "network", "vnet", "create",
            "--name", VNetName,
            "--location", Location,
            "--address-prefixes", "10.0.0.0/16", "10.1.0.0/16",
            "--dns-servers", "10.0.0.4", "10.0.0.5",
            "--tags", "env=scenario",
            "--flowtimeout", "10",
            "--subnets", "name=web", "address-prefixes=10.0.1.0/24", "default-outbound-access=false", $"nsg={NsgName}", "delegations=Microsoft.Sql/managedInstances",
            "--subnets", "name=data", "address-prefixes=10.0.2.0/24", "service-endpoints=Microsoft.Storage")), nsg.Id!);
        AssertLifecycleVNet(Assert.Single(RunInGroup("network", "vnet", "show", "--name", VNetName)), nsg.Id!);
        AssertLifecycleVNet(Assert.Single(ListOf<VirtualNetwork>(RunInGroup("network", "vnet", "list"))), nsg.Id!);
        Assert.Contains(ListOf<VirtualNetwork>(Run("network", "vnet", "list")), item => SameId(vnet.Id, item.Id));
        AssertSubscriptionListUri(interceptor);

        // Security group T1, linked resources. Subnet web is delegated, so the interface uses subnet data.
        var nic = AssertNic(Assert.Single(RunInGroup(
            "network", "nic", "create",
            "--name", NicName,
            "--location", Location,
            "--vnet-name", VNetName,
            "--subnet", "data",
            "--network-security-group", NsgName)), nsg.Id!);
        AssertExpandedNsg(Assert.Single(RunInGroup("network", "nsg", "show", "--name", NsgName, "--expand", "subnets")), Subnet(vnet, "web").Id, nic.Id);
        AssertExpandUri(interceptor);
        Assert.Empty(RunInGroup("network", "nic", "delete", "--name", NicName));

        RunSubnetLifecycle(RunInGroup);

        Assert.Empty(RunInGroup("network", "vnet", "delete", "--name", VNetName));
        Assert.Empty(ListOf<VirtualNetwork>(RunInGroup("network", "vnet", "list")));

        // Virtual network T2: the location and the address space are defaults.
        AssertDefaults(Assert.Single(RunInGroup(
            "network", "vnet", "create",
            "--name", MinimalVNetName,
            "--subnet-names", "default",
            "--subnet-address-prefixes", "10.0.0.0/24")));
        AssertMinimalBody(interceptor);
        AssertEncryptionNeedsPolicy(() => RunInGroup(
            "network", "vnet", "create",
            "--name", EncryptedVNetName,
            "--location", Location,
            "--address-prefixes", "10.0.0.0/16",
            "--enable-encryption", "true"));

        Assert.Empty(RunInGroup("network", "nsg", "delete", "--name", NsgName));
        Assert.Empty(ListOf<NetworkSecurityGroup>(RunInGroup("network", "nsg", "list")));
    }

    /// <summary>Subnet T1. These commands are only on the CLI.</summary>
    private static void RunSubnetLifecycle(Func<string[], IReadOnlyList<object>> runInGroup)
    {
        IReadOnlyList<object> RunSubnet(string action, params string[] args)
            => runInGroup(["network", "vnet", "subnet", action, "--vnet-name", VNetName, .. args]);

        AssertSubnetA(Assert.Single(RunSubnet(
            "create",
            "--name", "subnet-a",
            "--address-prefixes", "10.0.3.0/24",
            "--network-security-group", NsgName,
            "--service-endpoints", "Microsoft.Storage",
            "--delegations", "Microsoft.Web/serverFarms",
            "--default-outbound-access", "false")));

        // The dotted name is the older form of the same delegation.
        var subnetB = Assert.IsType<Subnet>(Assert.Single(RunSubnet(
            "create",
            "--name", "subnet-b",
            "--address-prefixes", "10.0.4.0/24",
            "--delegations", "Microsoft.Web.serverFarms",
            "--disable-private-link-service-network-policies", "true",
            "--default-outbound-access", "true")));
        Assert.Equal("Succeeded", subnetB.ProvisioningState);
        Assert.Equal("Microsoft.Web/serverFarms", Assert.Single(subnetB.Delegations ?? []).ServiceName);
        Assert.Equal("Disabled", subnetB.PrivateLinkServiceNetworkPolicies);
        Assert.Equal("Disabled", subnetB.PrivateEndpointNetworkPolicies);
        Assert.True(subnetB.DefaultOutboundAccess);

        AssertSubnetA(Assert.Single(RunSubnet("show", "--name", "subnet-a")));
        Assert.Equal(["data", "subnet-a", "subnet-b", "web"], SubnetNames(RunSubnet("list")));
        Assert.Empty(RunSubnet("delete", "--name", "subnet-a"));
        Assert.Equal(["data", "subnet-b", "web"], SubnetNames(RunSubnet("list")));

        var missing = Assert.IsType<HttpRequestException>(Assert.ThrowsAny<Exception>(() => RunSubnet("show", "--name", "subnet-a")));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    private static void RunPowerShellLifecycle(ScenarioHost ps, RecordPlaybackInterceptor interceptor)
    {
        const string networkIds = $"/subscriptions/{SubscriptionId}/resourceGroups/{LifecycleGroupName}/providers/Microsoft.Network";

        IReadOnlyList<object> RunInGroup(string command, Dictionary<string, object>? parameters = null)
            => ps.RunPowerShell(command, new Dictionary<string, object>(parameters ?? [])
            {
                ["SubscriptionId"] = SubscriptionId,
                ["ResourceGroupName"] = LifecycleGroupName,
            }, extension: "Network");

        ps.RunPowerShell("New-AzResourceGroup", PsGroupParameters(SubscriptionId, LifecycleGroupName), extension: "Resources");

        var nsg = AssertNsg(Assert.Single(RunInGroup("New-AzNetworkSecurityGroup", new()
        {
            ["Name"] = NsgName,
            ["Location"] = Location,
            ["Tag"] = new List<string> { "foo=doo" },
        })));
        AssertNsgBody(interceptor);
        AssertNsg(Assert.Single(RunInGroup("Get-AzNetworkSecurityGroup_Get", new() { ["Name"] = NsgName })));
        AssertNsg(Assert.Single(ListOf<NetworkSecurityGroup>(RunInGroup("Get-AzNetworkSecurityGroup_List"))));

        var vnet = AssertLifecycleVNet(Assert.Single(RunInGroup("New-AzVirtualNetwork", new()
        {
            ["Name"] = VNetName,
            ["Location"] = Location,
            ["AddressPrefix"] = new List<string> { "10.0.0.0/16", "10.1.0.0/16" },
            ["DnsServer"] = new List<string> { "10.0.0.4", "10.0.0.5" },
            ["Tag"] = new List<string> { "env=scenario" },
            ["FlowTimeout"] = 10,
            ["Subnet"] = new List<List<string>>
            {
                new() { "Name=web", "AddressPrefixes=10.0.1.0/24", "DefaultOutboundAccess=false", $"NetworkSecurityGroup={NsgName}", "Delegation=Microsoft.Sql/managedInstances" },
                new() { "Name=data", "AddressPrefixes=10.0.2.0/24", "ServiceEndpoint=Microsoft.Storage" },
            },
        })), nsg.Id!);
        AssertLifecycleVNet(Assert.Single(RunInGroup("Get-AzVirtualNetwork_Get", new() { ["Name"] = VNetName })), nsg.Id!);
        AssertLifecycleVNet(Assert.Single(ListOf<VirtualNetwork>(RunInGroup("Get-AzVirtualNetwork_List"))), nsg.Id!);
        Assert.Contains(
            ListOf<VirtualNetwork>(ps.RunPowerShell(
                "Get-AzVirtualNetwork_List",
                new Dictionary<string, object> { ["SubscriptionId"] = SubscriptionId },
                extension: "Network")),
            item => SameId(vnet.Id, item.Id));
        AssertSubscriptionListUri(interceptor);

        var nic = AssertNic(Assert.Single(RunInGroup("New-AzNetworkInterface", new()
        {
            ["Name"] = NicName,
            ["Location"] = Location,
            ["SubnetId"] = $"{networkIds}/virtualNetworks/{VNetName}/subnets/data",
            ["NetworkSecurityGroupId"] = $"{networkIds}/networkSecurityGroups/{NsgName}",
        })), nsg.Id!);
        AssertExpandedNsg(Assert.Single(RunInGroup("Get-AzNetworkSecurityGroup_Get", new()
        {
            ["Name"] = NsgName,
            ["ExpandResource"] = "subnets",
        })), Subnet(vnet, "web").Id, nic.Id);
        AssertExpandUri(interceptor);
        Assert.Empty(RunInGroup("Remove-AzNetworkInterface", new() { ["Name"] = NicName }));

        Assert.Empty(RunInGroup("Remove-AzVirtualNetwork", new() { ["Name"] = VNetName }));
        Assert.Empty(ListOf<VirtualNetwork>(RunInGroup("Get-AzVirtualNetwork_List")));

        AssertDefaults(Assert.Single(RunInGroup("New-AzVirtualNetwork", new()
        {
            ["Name"] = MinimalVNetName,
            ["Location"] = Location,
            ["SubnetNames"] = new List<string> { "default" },
            ["SubnetAddressPrefixes"] = new List<List<string>> { new() { "10.0.0.0/24" } },
        })));
        AssertMinimalBody(interceptor);
        AssertEncryptionNeedsPolicy(() => RunInGroup("New-AzVirtualNetwork", new()
        {
            ["Name"] = EncryptedVNetName,
            ["Location"] = Location,
            ["AddressPrefix"] = new List<string> { "10.0.0.0/16" },
            ["EnableEncryption"] = true,
        }));

        Assert.Empty(RunInGroup("Remove-AzNetworkSecurityGroup", new() { ["Name"] = NsgName }));
        Assert.Empty(ListOf<NetworkSecurityGroup>(RunInGroup("Get-AzNetworkSecurityGroup_List")));
    }

    /// <summary>
    /// These inputs need an edge zone, a DDoS plan or an IPAM pool, so the test uses the fake backend.
    /// </summary>
    // Spec: network-virtual-networks-tests, T4.
    [Fact]
    public void Create_SendsTheEdgeZoneDdosPlanAndIpamPool()
    {
        const string networkIds = $"/subscriptions/{SubscriptionId}/resourceGroups/{ResourceGroupName}/providers/Microsoft.Network";
        const string planId = $"{networkIds}/ddosProtectionPlans/scenario-plan";
        const string poolId = $"{networkIds}/networkManagers/scenario-manager/ipamPools/scenario-pool";

        CreateOnBothSurfaces(
            [
                "--location", "westus",
                "--address-prefixes", "10.0.0.0/16",
                "--extended-location", "microsoftlosangeles1",
                "--ddos-protection", "true",
                "--ddos-protection-plan", "scenario-plan",
            ],
            new()
            {
                ["Location"] = "westus",
                ["AddressPrefix"] = new List<string> { "10.0.0.0/16" },
                ["EdgeZone"] = "microsoftlosangeles1",
                ["EnableDdosProtection"] = true,
                ["DdosProtectionPlanId"] = planId,
            },
            (body, vnet) =>
            {
                Assert.Equal("microsoftlosangeles1", body.GetProperty("extendedLocation").GetProperty("name").GetString());
                Assert.Equal("EdgeZone", body.GetProperty("extendedLocation").GetProperty("type").GetString());
                var properties = body.GetProperty("properties");
                Assert.True(properties.GetProperty("enableDdosProtection").GetBoolean());
                Assert.Equal(planId, properties.GetProperty("ddosProtectionPlan").GetProperty("id").GetString());
                Assert.Equal("microsoftlosangeles1", vnet.ExtendedLocationName);
            });

        CreateOnBothSurfaces(
            ["--location", Location, "--ipam-allocations", poolId],
            new() { ["Location"] = Location, ["IpamPoolPrefixAllocation"] = new List<string> { poolId } },
            (body, _) =>
            {
                Assert.Contains(poolId, body.GetRawText());
                Assert.DoesNotContain("10.0.0.0/16", body.GetRawText());
                Assert.Equal(1, body.GetProperty("properties").GetProperty("addressSpace").GetProperty("ipamPoolPrefixAllocations").GetArrayLength());
            });
    }

    /// <summary>
    /// These options are not certain to work together in Azure, so the test uses the fake backend.
    /// </summary>
    // Spec: network-virtual-networks-tests, T5.
    [Fact]
    public void Create_SendsTheOptionalValues()
    {
        CreateOnBothSurfaces(
            [
                "--location", Location,
                "--address-prefixes", "10.0.0.0/16",
                "--bgp-community", "12076:20000",
                "--enable-encryption", "true",
                "--encryption-policy", "DropUnencrypted",
                "--pe-vnet-policies", "Basic",
                "--sgp", "10.0.0.0/16",
                "--subnets", "name=multi", "address-prefixes=10.0.3.0/28,10.0.4.0/28",
            ],
            new()
            {
                ["Location"] = Location,
                ["AddressPrefix"] = new List<string> { "10.0.0.0/16" },
                ["BgpCommunity"] = "12076:20000",
                ["EnableEncryption"] = true,
                ["EncryptionEnforcementPolicy"] = "DropUnencrypted",
                ["PrivateEndpointVNetPoliciesValue"] = "Basic",
                ["SummarizedGatewayPrefix"] = new List<string> { "10.0.0.0/16" },
                ["Subnet"] = new List<List<string>> { new() { "Name=multi", "AddressPrefixes=10.0.3.0/28,10.0.4.0/28" } },
            },
            (_, vnet) =>
            {
                Assert.Equal("12076:20000", vnet.BgpCommunitiesVirtualNetworkCommunity);
                Assert.True(vnet.EncryptionEnabled);
                Assert.Equal("DropUnencrypted", vnet.EncryptionEnforcement);
                Assert.Equal("Basic", vnet.PrivateEndpointVNetPolicies);
                Assert.Equal(["10.0.0.0/16"], vnet.SummarizedGatewayPrefixesAddressPrefixes ?? []);
                Assert.Equal(["10.0.3.0/28", "10.0.4.0/28"], Assert.Single(vnet.Subnets ?? []).AddressPrefixes ?? []);
            });

        CreateOnBothSurfaces(
            ["--location", Location, "--subnet-names", "default"],
            new() { ["Location"] = Location, ["SubnetNames"] = new List<string> { "default" } },
            (body, _) =>
            {
                var subnet = Assert.Single(body.GetProperty("properties").GetProperty("subnets").EnumerateArray());
                Assert.Equal("default", subnet.GetProperty("name").GetString());
                Assert.DoesNotContain("addressPrefix", subnet.GetRawText());
            });
    }

    /// <summary>
    /// Creates the virtual network against a new fake backend on each surface, checks the request body
    /// and the output, and checks that both surfaces send the same body.
    /// </summary>
    private static void CreateOnBothSurfaces(string[] cliOptions, Dictionary<string, object> psParameters, Action<JsonElement, VirtualNetwork> assert)
    {
        string Create(ClientType surface, Func<ScenarioHost, IReadOnlyList<object>> run)
        {
            var record = new SessionRecord();
            using var host = new ScenarioHost(
                surface,
                new RecordPlaybackInterceptor(RecorderMode.Record, record),
                new FakeVirtualNetworkArmBackend(SubscriptionId, ResourceGroupName),
                extensions: [ExtensionUnderTest.Network]);
            var vnet = Assert.IsType<VirtualNetwork>(Assert.Single(run(host)));

            var body = Assert.Single(record.Entries, entry => entry.Request.Method == "PUT").Request.Body!;
            using var document = JsonDocument.Parse(body);
            assert(document.RootElement, vnet);
            return body;
        }

        var cliBody = Create(ClientType.CLI, host => host.RunCli(
        [
            "network", "vnet", "create",
            "--subscription-id", SubscriptionId,
            "--resource-group", ResourceGroupName,
            "--name", VNetName,
            .. cliOptions,
        ]));
        var psBody = Create(ClientType.PowerShell, host => host.RunPowerShell(
            "New-AzVirtualNetwork",
            new Dictionary<string, object>(PsShowParameters().Concat(psParameters)),
            extension: "Network"));
        Assert.Equal(cliBody, psBody);
    }
    /// <summary>
    /// The create must PUT only what the caller asked for, against the pinned api-version, and
    /// poll the Azure-AsyncOperation before the runtime re-reads the resource.
    /// </summary>
    [Fact]
    public void Create_PutsTheLegacyBody_AndPollsTheAsyncOperation()
    {
        var record = RecordFromFakeCli();
        var create = record.Entries.First(e => e.Request.Method == "PUT");

        Assert.Contains($"/virtualNetworks/{VNetName}", create.Request.Uri);
        Assert.Contains("api-version=2026-05-01", create.Request.Uri);
        Assert.Equal(201, create.Response.StatusCode);

        var body = create.Request.Body!;
        Assert.Contains("\"addressPrefixes\":[\"10.0.0.0/16\"]", body);
        Assert.Contains("\"dnsServers\":[\"10.0.0.4\",\"10.0.0.5\"]", body);
        Assert.Contains("\"flowTimeoutInMinutes\":10", body);
        Assert.Contains("\"env\":\"scenario\"", body);
        Assert.Contains("\"name\":\"web\"", body);
        Assert.Contains("\"defaultOutboundAccess\":false", body);
        Assert.Contains("\"service\":\"Microsoft.Storage\"", body);

        // Both subnet network policies are optional; the RP default applies unless a flag sets them.
        Assert.DoesNotContain("privateEndpointNetworkPolicies", body);
        Assert.DoesNotContain("privateLinkServiceNetworkPolicies", body);

        var createIndex = record.Entries.IndexOf(create);
        Assert.Contains("/operations/vnet-create", record.Entries[createIndex + 1].Request.Uri);
        Assert.Contains($"/virtualNetworks/{VNetName}", record.Entries[createIndex + 2].Request.Uri);
    }

    /// <summary>
    /// Like the network RP, the delete polls the Azure-AsyncOperation status and finishes on the
    /// Location result, an empty 204, so a finished delete prints nothing. It must never re-read
    /// the deleted resource.
    /// </summary>
    [Fact]
    public void Delete_PollsTheOperation_AndFinishesOnTheLocationResult()
    {
        var record = RecordFromFakeCli();
        int deleteIndex = record.Entries.FindIndex(e => e.Request.Method == "DELETE");

        Assert.True(deleteIndex >= 0, "the scenario never issued a DELETE");
        Assert.Collection(
            record.Entries.Skip(deleteIndex + 1),
            poll => Assert.Contains("/operations/vnet-delete", poll.Request.Uri),
            result =>
            {
                Assert.Contains("/operationResults/", result.Request.Uri);
                Assert.Equal(204, result.Response.StatusCode);
            });
    }

    /// <summary>
    /// Runs the real cmdlet classes in a runspace, the layer <c>ScenarioHost.RunPowerShell</c>
    /// bypasses: subnet hashtables (including array values) and the tag hashtable must convert into
    /// the tokens the processor binds, Get must route by parameter set and enumerate the list, and
    /// Remove's -Force must skip the High-impact prompt that a host without UI cannot answer. The second
    /// network checks the subnet name and prefix arrays and the encryption switch.
    /// </summary>
    // Spec: network-virtual-networks-tests, T3.
    [Fact]
    [Trait("Category", "Live")]
    [Trait("Module", "Network")]
    public void PowerShellCmdlets_ConvertTheirParameters_AndRouteParameterSets()
    {
        var recording = SessionRecordFiles.OpenSession(
            typeof(VNetScenarioTests),
            nameof(PowerShellCmdlets_ConvertTheirParameters_AndRouteParameterSets),
            new DefaultRequestMatcher(matchBody: true));
        var usesLiveServices = recording.UsesLiveServices;
        var groupName = TestRun.ScopedName(CmdletGroupName, recording.Mode);
        using var host = new ScenarioHost(
            ClientType.PowerShell,
            recording.CreateInterceptor(),
            useLiveAuth: usesLiveServices,
            extensions: [ExtensionUnderTest.Resources, ExtensionUnderTest.Network]);
        var subscriptionId = usesLiveServices ? host.LiveSubscriptionId() : SubscriptionId;

        try
        {
            RunCmdletLifecycle(host, subscriptionId, groupName);
            recording.Save();
        }
        finally
        {
            if (usesLiveServices)
            {
                // After the save, so cleanup never lands in the recording.
                try
                {
                    host.RunPowerShell("Remove-AzResourceGroup", new Dictionary<string, object>
                    {
                        ["SubscriptionId"] = subscriptionId,
                        ["Name"] = groupName,
                    }, extension: "Resources");
                }
                catch { }
            }
        }
    }

    private static void RunCmdletLifecycle(ScenarioHost host, string subscriptionId, string groupName)
    {
        var identity = new Dictionary<string, object>
        {
            ["SubscriptionId"] = subscriptionId,
            ["ResourceGroupName"] = groupName,
            ["ResourceName"] = VNetName,
        };

        var sessionState = InitialSessionState.CreateDefault2();
        sessionState.Commands.Add(new SessionStateCmdletEntry("New-AzVirtualNetwork", typeof(NewVirtualNetworkCmdlet), null));
        sessionState.Commands.Add(new SessionStateCmdletEntry("Get-AzVirtualNetwork", typeof(GetVirtualNetworkCmdlet), null));
        sessionState.Commands.Add(new SessionStateCmdletEntry("Remove-AzVirtualNetwork", typeof(RemoveVirtualNetworkCmdlet), null));
        using var runspace = RunspaceFactory.CreateRunspace(sessionState);
        runspace.Open();

        host.RunPowerShell("New-AzResourceGroup", PsGroupParameters(subscriptionId, groupName), extension: "Resources");
        AssertVNet(Assert.Single(Invoke(runspace, "New-AzVirtualNetwork", new(identity)
        {
            ["Location"] = Location,
            ["AddressPrefix"] = new[] { "10.0.0.0/16" },
            ["DnsServer"] = new[] { "10.0.0.4", "10.0.0.5" },
            ["FlowTimeout"] = 10,
            ["Tag"] = new Hashtable { ["env"] = "scenario" },
            ["Subnet"] = new object[]
            {
                new Hashtable { ["Name"] = "web", ["AddressPrefixes"] = new[] { "10.0.1.0/24" }, ["DefaultOutboundAccess"] = false },
                new Hashtable { ["Name"] = "data", ["AddressPrefixes"] = new[] { "10.0.2.0/24" }, ["ServiceEndpoint"] = "Microsoft.Storage" },
            },
        })));

        // List is the default parameter set and enumerates, so the one VNet is one pipeline object.
        AssertVNet(Assert.Single(Invoke(runspace, "Get-AzVirtualNetwork", PsListParameters(subscriptionId, groupName))));
        AssertVNet(Assert.Single(Invoke(runspace, "Get-AzVirtualNetwork", identity)));

        // The delete itself writes nothing, so -PassThru's true is the only output.
        var removed = Invoke(runspace, "Remove-AzVirtualNetwork", new(identity) { ["Force"] = true, ["PassThru"] = true });
        Assert.True(Assert.IsType<bool>(Assert.Single(removed)));

        var named = new Dictionary<string, object>(identity) { ["ResourceName"] = "scenario-vnet-names" };
        var created = Assert.IsType<VirtualNetwork>(Assert.Single(Invoke(runspace, "New-AzVirtualNetwork", new(named)
        {
            ["Location"] = Location,
            ["AddressPrefix"] = new[] { "10.0.0.0/16" },
            ["SubnetNames"] = new[] { "web", "data" },
            ["SubnetAddressPrefixes"] = new[] { new[] { "10.0.1.0/24" }, new[] { "10.0.2.0/24" } },
            ["EnableEncryption"] = true,
            ["EncryptionEnforcementPolicy"] = "AllowUnencrypted",
        })));
        Assert.Equal("10.0.1.0/24", SubnetPrefix(Subnet(created, "web")));
        Assert.Equal("10.0.2.0/24", SubnetPrefix(Subnet(created, "data")));
        Assert.True(created.EncryptionEnabled);
        Assert.Equal("AllowUnencrypted", created.EncryptionEnforcement);

        removed = Invoke(runspace, "Remove-AzVirtualNetwork", new(named) { ["Force"] = true, ["PassThru"] = true });
        Assert.True(Assert.IsType<bool>(Assert.Single(removed)));
        Assert.Empty(Invoke(runspace, "Get-AzVirtualNetwork", PsListParameters(subscriptionId, groupName)));
    }

    private static List<object> Invoke(Runspace runspace, string command, Dictionary<string, object> parameters)
    {
        using var powerShell = PowerShell.Create();
        powerShell.Runspace = runspace;
        var outputs = powerShell.AddCommand(command).AddParameters(parameters).Invoke();

        Assert.Empty(powerShell.Streams.Error);
        return outputs.Select(output => output.BaseObject).ToList();
    }

    /// <summary>Records the whole lifecycle from the CLI surface against the fake ARM backend.</summary>
    private static SessionRecord RecordFromFakeCli()
    {
        var record = new SessionRecord();
        using var host = new ScenarioHost(
            ClientType.CLI,
            new RecordPlaybackInterceptor(RecorderMode.Record, record),
            new FakeVirtualNetworkArmBackend(SubscriptionId, ResourceGroupName),
            extensions: [ExtensionUnderTest.Network]);

        AssertCreated(host.RunCli(CreateArgs(SubscriptionId)));
        AssertShown(host.RunCli(ShowArgs(SubscriptionId)));
        AssertListed(host.RunCli(ListArgs(SubscriptionId)));
        Assert.Empty(host.RunCli(DeleteArgs(SubscriptionId)));
        return record;
    }

    private static string[] GroupArgs(string subscriptionId, string? groupName = null) =>
    [
        "group", "create",
        "--subscription-id", subscriptionId,
        "--name", groupName ?? ResourceGroupName,
        "--location", Location,
    ];

    private static string[] CreateArgs(string subscriptionId, string? groupName = null) =>
    [
        "network", "vnet", "create",
        "--subscription-id", subscriptionId,
        "--resource-group", groupName ?? ResourceGroupName,
        "--name", VNetName,
        "--location", Location,
        "--address-prefixes", "10.0.0.0/16",
        "--dns-servers", "10.0.0.4", "10.0.0.5",
        "--tags", "env=scenario",
        "--flowtimeout", "10",
        "--subnets", "name=web", "address-prefixes=10.0.1.0/24", "default-outbound-access=false",
        "--subnets", "name=data", "address-prefixes=10.0.2.0/24", "service-endpoints=Microsoft.Storage",
    ];

    private static string[] ShowArgs(string subscriptionId, string? groupName = null) =>
    [
        "network", "vnet", "show",
        "--subscription-id", subscriptionId,
        "--resource-group", groupName ?? ResourceGroupName,
        "--name", VNetName,
    ];

    private static string[] ListArgs(string subscriptionId, string? groupName = null) =>
    [
        "network", "vnet", "list",
        "--subscription-id", subscriptionId,
        "--resource-group", groupName ?? ResourceGroupName,
    ];

    private static string[] DeleteArgs(string subscriptionId, string? groupName = null) =>
    [
        "network", "vnet", "delete",
        "--subscription-id", subscriptionId,
        "--resource-group", groupName ?? ResourceGroupName,
        "--name", VNetName,
    ];

    private static Dictionary<string, object> PsGroupParameters(string subscriptionId = SubscriptionId, string groupName = ResourceGroupName) => new()
    {
        ["SubscriptionId"] = subscriptionId,
        ["Name"] = groupName,
        ["Location"] = Location,
    };

    private static Dictionary<string, object> PsCreateParameters() => new()
    {
        ["SubscriptionId"] = SubscriptionId,
        ["ResourceGroupName"] = ResourceGroupName,
        ["Name"] = VNetName,
        ["Location"] = Location,
        ["AddressPrefix"] = new List<string> { "10.0.0.0/16" },
        ["DnsServer"] = new List<string> { "10.0.0.4", "10.0.0.5" },
        ["Tag"] = new List<string> { "env=scenario" },
        ["FlowTimeout"] = 10,
        ["Subnet"] = new List<List<string>>
        {
            new() { "Name=web", "AddressPrefixes=10.0.1.0/24", "DefaultOutboundAccess=false" },
            new() { "Name=data", "AddressPrefixes=10.0.2.0/24", "ServiceEndpoint=Microsoft.Storage" },
        },
    };

    private static Dictionary<string, object> PsShowParameters() => new()
    {
        ["SubscriptionId"] = SubscriptionId,
        ["ResourceGroupName"] = ResourceGroupName,
        ["Name"] = VNetName,
    };

    private static Dictionary<string, object> PsListParameters(string subscriptionId = SubscriptionId, string groupName = ResourceGroupName) => new()
    {
        ["SubscriptionId"] = subscriptionId,
        ["ResourceGroupName"] = groupName,
    };

    private static void AssertCreated(IReadOnlyList<object> outputs) => AssertVNet(Assert.Single(outputs));

    private static void AssertShown(IReadOnlyList<object> outputs) => AssertVNet(Assert.Single(outputs));

    private static void AssertListed(IReadOnlyList<object> outputs)
    {
        var vnets = Assert.IsType<List<VirtualNetwork>>(Assert.Single(outputs));
        AssertVNet(Assert.Single(vnets));
    }

    private static void AssertVNet(object output)
    {
        var vnet = Assert.IsType<VirtualNetwork>(output);
        Assert.Equal(VNetName, vnet.Name);
        Assert.Equal(Location, vnet.Location);
        Assert.Equal("Succeeded", vnet.ProvisioningState);
        Assert.Equal("scenario", vnet.Tags?["env"]);
        Assert.Equal("10.0.0.0/16", Assert.Single(vnet.AddressSpaceAddressPrefixes ?? []));
        Assert.Equal(10, vnet.FlowTimeoutInMinutes);
        Assert.Equal(["10.0.0.4", "10.0.0.5"], vnet.DhcpOptionsDnsServers ?? []);

        Assert.Collection(
            vnet.Subnets ?? [],
            web =>
            {
                Assert.Equal("web", web.Name);
                Assert.Equal("10.0.1.0/24", web.AddressPrefix);
                Assert.False(web.DefaultOutboundAccess);
            },
            data =>
            {
                Assert.Equal("data", data.Name);
                Assert.Equal("10.0.2.0/24", data.AddressPrefix);
                Assert.Equal("Microsoft.Storage", Assert.Single(data.ServiceEndpoints ?? []).Service);
            });
    }

    private static List<T> ListOf<T>(IReadOnlyList<object> outputs) => Assert.IsType<List<T>>(Assert.Single(outputs));

    private static string[] SubnetNames(IReadOnlyList<object> outputs)
        => [.. ListOf<Subnet>(outputs).Select(subnet => subnet.Name).Order(StringComparer.Ordinal)];

    private static Subnet Subnet(VirtualNetwork vnet, string name)
        => Assert.Single(vnet.Subnets ?? [], subnet => subnet.Name == name);

    // Azure can return a single prefix in the single value or in the list.
    private static string? SubnetPrefix(Subnet subnet) => subnet.AddressPrefix ?? Assert.Single(subnet.AddressPrefixes ?? []);

    private static bool SameId(string? expected, string? actual)
        => expected is not null && string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase);

    private static NetworkSecurityGroup AssertNsg(object output)
    {
        var nsg = Assert.IsType<NetworkSecurityGroup>(output);
        Assert.Equal(NsgName, nsg.Name);
        Assert.Equal(Location, nsg.Location);
        Assert.Equal("Microsoft.Network/networkSecurityGroups", nsg.Type);
        Assert.Equal("Succeeded", nsg.ProvisioningState);
        Assert.Equal("doo", nsg.Tags?["foo"]);
        Assert.Empty(nsg.SecurityRules ?? []);
        Assert.Equal(
            ["AllowAzureLoadBalancerInBound", "AllowInternetOutBound", "AllowVnetInBound", "AllowVnetOutBound", "DenyAllInBound", "DenyAllOutBound"],
            (nsg.DefaultSecurityRules ?? []).Select(rule => rule.Name).Order(StringComparer.Ordinal));
        return nsg;
    }

    private static VirtualNetwork AssertLifecycleVNet(object output, string nsgId)
    {
        var vnet = Assert.IsType<VirtualNetwork>(output);
        Assert.Equal(VNetName, vnet.Name);
        Assert.Equal(Location, vnet.Location);
        Assert.Equal("Succeeded", vnet.ProvisioningState);
        Assert.Equal("scenario", vnet.Tags?["env"]);
        Assert.Equal(["10.0.0.0/16", "10.1.0.0/16"], vnet.AddressSpaceAddressPrefixes ?? []);
        Assert.Equal(["10.0.0.4", "10.0.0.5"], vnet.DhcpOptionsDnsServers ?? []);
        Assert.Equal(10, vnet.FlowTimeoutInMinutes);
        Assert.Equal(2, vnet.Subnets?.Count);

        var web = Subnet(vnet, "web");
        Assert.Equal("10.0.1.0/24", SubnetPrefix(web));
        Assert.False(web.DefaultOutboundAccess);
        Assert.True(SameId(nsgId, web.NetworkSecurityGroupId));
        Assert.Equal("Microsoft.Sql/managedInstances", Assert.Single(web.Delegations ?? []).ServiceName);

        var data = Subnet(vnet, "data");
        Assert.Equal("10.0.2.0/24", SubnetPrefix(data));
        Assert.Equal("Microsoft.Storage", Assert.Single(data.ServiceEndpoints ?? []).Service);
        return vnet;
    }

    private static NetworkInterface AssertNic(object output, string nsgId)
    {
        var nic = Assert.IsType<NetworkInterface>(output);
        Assert.Equal(NicName, nic.Name);
        Assert.True(SameId(nsgId, nic.NetworkSecurityGroupId));
        return nic;
    }

    private static void AssertExpandedNsg(object output, string? subnetId, string? nicId)
    {
        var nsg = Assert.IsType<NetworkSecurityGroup>(output);
        Assert.True(SameId(subnetId, Assert.Single(nsg.Subnets ?? []).Id));
        Assert.True(SameId(nicId, Assert.Single(nsg.NetworkInterfaces ?? []).Id));
    }

    private static void AssertSubnetA(object output)
    {
        var subnet = Assert.IsType<Subnet>(output);
        Assert.Equal("subnet-a", subnet.Name);
        Assert.Equal("Succeeded", subnet.ProvisioningState);
        Assert.Equal("10.0.3.0/24", SubnetPrefix(subnet));
        Assert.EndsWith($"/networkSecurityGroups/{NsgName}", subnet.NetworkSecurityGroupId, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Microsoft.Storage", Assert.Single(subnet.ServiceEndpoints ?? []).Service);
        Assert.Equal("Microsoft.Web/serverFarms", Assert.Single(subnet.Delegations ?? []).ServiceName);
        Assert.False(subnet.DefaultOutboundAccess);
        Assert.Equal("Disabled", subnet.PrivateEndpointNetworkPolicies);
        Assert.Equal("Enabled", subnet.PrivateLinkServiceNetworkPolicies);
    }

    private static void AssertDefaults(object output)
    {
        var vnet = Assert.IsType<VirtualNetwork>(output);
        Assert.Equal(Location, vnet.Location);
        Assert.Equal(["10.0.0.0/16"], vnet.AddressSpaceAddressPrefixes ?? []);
        Assert.Equal("default", Assert.Single(vnet.Subnets ?? []).Name);
        Assert.Equal("Disabled", vnet.PrivateEndpointVNetPolicies);
    }

    private static void AssertEncryptionNeedsPolicy(Action create)
    {
        var error = Assert.IsType<HttpRequestException>(Assert.ThrowsAny<Exception>(create));
        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Contains("MustSpecifyBothEncryptionIntentAndEnforcementPolicy", error.Message);
    }

    // Live mode captures no requests, so the request checks run only in Record and Playback.
    private static CapturedHttpRequest? LastSent(RecordPlaybackInterceptor interceptor, string method)
        => interceptor.Mode == RecorderMode.Live ? null : interceptor.Sent.Last(request => request.Method == method);

    private static void AssertNsgBody(RecordPlaybackInterceptor interceptor)
    {
        if (LastSent(interceptor, "PUT") is { } request)
        {
            using var body = JsonDocument.Parse(request.Body!);
            Assert.Equal(["location", "tags"], body.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        }
    }

    private static void AssertMinimalBody(RecordPlaybackInterceptor interceptor)
    {
        if (LastSent(interceptor, "PUT") is { } request)
        {
            Assert.DoesNotContain("privateEndpointVNetPolicies", request.Body);
            Assert.DoesNotContain("encryption", request.Body);
        }
    }

    private static void AssertSubscriptionListUri(RecordPlaybackInterceptor interceptor)
    {
        if (LastSent(interceptor, "GET") is { } request)
        {
            Assert.DoesNotContain("/resourceGroups/", request.Uri, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void AssertExpandUri(RecordPlaybackInterceptor interceptor)
    {
        if (LastSent(interceptor, "GET") is { } request)
        {
            Assert.Contains("$expand=subnets", Uri.UnescapeDataString(request.Uri));
        }
    }
}
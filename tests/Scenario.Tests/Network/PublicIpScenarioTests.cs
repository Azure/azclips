using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Text.Json;
using Core.Abstractions;
using Tests.Recording;
using Microsoft.Azure.Azclips.Extensions.Network.Models;

namespace Scenario.Tests;

/// <summary>
/// Exercises the public IP lifecycle through the real dispatcher/binder and ARM request pipeline on
/// both client surfaces. Unlike <see cref="VNetScenarioTests"/> this records against
/// <see cref="FakePublicIpArmBackend"/> rather than live Azure, so there is no committed recording
/// and no credentials are needed; the record is built in memory and replayed immediately.
/// <para>
/// The PowerShell replay uses a body-matching matcher, so it fails unless the PS parameter surface
/// produces byte-identical requests to the CLI one. That is the cross-surface parity gate: the
/// <c>ExtensionIndex</c> PS metadata binds arguments to processor properties by string, and a
/// mismatch there builds fine and would otherwise only surface at runtime.
/// </para>
/// <para>
/// Not covered here, exactly as for virtual networks: the thin cmdlet classes under
/// <c>src/PS/Network/Cmdlets</c>. <c>ScenarioHost.RunPowerShell</c> drives the dispatcher with a
/// parameter dictionary rather than instantiating the cmdlet, so their <c>BoundParameters</c> guards
/// and <c>Hashtable</c> flattening have no automated coverage on either command group.
/// </para>
/// </summary>
[Collection("Scenario Tests")]
public class PublicIpScenarioTests
{
    private const string SubscriptionId = "00000000-0000-0000-0000-000000000000";
    private const string ResourceGroupName = "scenario-pip-rg";
    private const string PipName = "scenario-pip";
    private const string Location = "westus2";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AttachedPublicIpAddress_FormatsItsAddressAndConfiguration(bool expanded)
    {
        var configuration = expanded
            ? """{ "id": "/nic/ipConfigurations/ipconfig1", "properties": { "privateIPAddress": "10.0.0.4" } }"""
            : """{ "id": "/nic/ipConfigurations/ipconfig1" }""";
        var pip = JsonSerializer.Deserialize<PublicIPAddress>($$"""
            {
              "name": "my-pip",
              "properties": {
                "ipAddress": "20.1.2.3",
                "ipConfiguration": {{configuration}}
              }
            }
            """, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        using var runspace = RunspaceFactory.CreateRunspace(InitialSessionState.CreateDefault2());
        runspace.Open();
        using var powerShell = PowerShell.Create();
        powerShell.Runspace = runspace;

        var rendered = Assert.Single(powerShell.AddCommand("Format-List").AddParameter("InputObject", pip)
            .AddCommand("Out-String").Invoke<string>());

        Assert.Empty(powerShell.Streams.Error);
        Assert.Matches(@"IpAddress\s+: 20\.1\.2\.3", rendered);
        Assert.Matches(@"IpConfigurationId\s+: /nic/ipConfigurations/ipconfig1", rendered);
        if (expanded)
        {
            Assert.Matches(@"PrivateIPAddress\s+: 10\.0\.0\.4", rendered);
        }
        Assert.DoesNotMatch(@"(?m)^IpConfiguration\s+:", rendered);
        Assert.DoesNotMatch(@"(?m)^Properties\s+:", rendered);
    }

    [Fact]
    public void CreateShowListDelete_ReplaysOnBothSurfaces_FromOneRecording()
    {
        var record = RecordFromCli();

        using (var cli = new ScenarioHost(
            ClientType.CLI,
            new RecordPlaybackInterceptor(RecorderMode.Playback, record),
            extensions: [ExtensionUnderTest.Network]))
        {
            AssertCreated(cli.RunCli(CreateArgs()));
            AssertShown(cli.RunCli(ShowArgs()));
            AssertListed(cli.RunCli(ListArgs()));
            cli.RunCli(DeleteArgs());
        }

        using (var ps = new ScenarioHost(
            ClientType.PowerShell,
            new RecordPlaybackInterceptor(RecorderMode.Playback, record, new DefaultRequestMatcher(matchBody: true)),
            extensions: [ExtensionUnderTest.Network]))
        {
            AssertCreated(ps.RunPowerShell("New-AzPublicIpAddress", PsCreateParameters(), extension: "Network"));
            AssertShown(ps.RunPowerShell("Get-AzPublicIpAddress_Get", PsShowParameters(), extension: "Network"));
            AssertListed(ps.RunPowerShell("Get-AzPublicIpAddress_List", PsListParameters(), extension: "Network"));
            ps.RunPowerShell("Remove-AzPublicIpAddress", PsShowParameters(), extension: "Network");
        }
    }

    /// <summary>
    /// The create must PUT the legacy shape: flattened arguments land in the right envelope slots,
    /// the SKU/version/idle-timeout defaults are applied, and the LRO really is a 202 plus a poll.
    /// </summary>
    [Fact]
    public void Create_PutsTheLegacyBody_AndPollsTheAsyncOperation()
    {
        var record = RecordFromCli();
        var create = record.Entries.First(e => e.Request.Method == "PUT");

        Assert.Contains($"/publicIPAddresses/{PipName}", create.Request.Uri);
        Assert.Contains("api-version=2026-05-01", create.Request.Uri);

        var body = create.Request.Body!;
        Assert.Contains("\"publicIPAllocationMethod\":\"Static\"", body);
        Assert.Contains("\"publicIPAddressVersion\":\"IPv4\"", body);
        Assert.Contains("\"idleTimeoutInMinutes\":10", body);
        Assert.Contains("\"domainNameLabel\":\"scenario-pip-label\"", body);
        Assert.Contains("\"ipTagType\":\"FirstPartyUsage\"", body);
        Assert.Contains("\"tag\":\"/Sql\"", body);
        Assert.Contains("\"name\":\"Standard\"", body);
        Assert.Contains("\"env\":\"scenario\"", body);
        Assert.Contains("\"zones\":[\"1\",\"2\",\"3\"]", body);

        // Nothing the caller did not ask for may reach the wire.
        Assert.DoesNotContain("ddosSettings", body);
        Assert.DoesNotContain("publicIPPrefix", body);
        Assert.DoesNotContain("reverseFqdn", body);

        Assert.Contains(record.Entries, e => e.Request.Uri.Contains("/operations/pip-create"));
    }

    /// <summary>
    /// The delete polls the operation URI from the Location header and must never re-read the
    /// deleted resource: falling back to the DELETE target would GET a resource that is gone.
    /// </summary>
    [Fact]
    public void Delete_PollsTheLocationHeader_AndNeverRereadsTheResource()
    {
        var record = RecordFromCli();
        int deleteIndex = record.Entries.FindIndex(e => e.Request.Method == "DELETE");

        Assert.True(deleteIndex >= 0, "the scenario never issued a DELETE");
        var afterDelete = record.Entries.Skip(deleteIndex + 1).ToList();

        Assert.NotEmpty(afterDelete);
        Assert.All(afterDelete, e => Assert.Contains("/operations/pip-delete", e.Request.Uri));
    }

    /// <summary>
    /// A live run of these inputs needs other resources, special access or a retired SKU, so the test
    /// uses the fake backend.
    /// </summary>
    // Spec: network-public-ip-addresses-tests, T2.
    [Fact]
    public void Create_SendsDependencyAndRestrictedInputs()
    {
        const string networkIds = $"/subscriptions/{SubscriptionId}/resourceGroups/{ResourceGroupName}/providers/Microsoft.Network";

        CreateOnBothSurfaces(["--sku", "Basic"], new() { ["Sku"] = "Basic" }, (body, pip) =>
        {
            Assert.Equal("Basic", body.GetProperty("sku").GetProperty("name").GetString());
            Assert.Equal("Dynamic", body.GetProperty("properties").GetProperty("publicIPAllocationMethod").GetString());
            Assert.Equal("Dynamic", pip.PublicIPAllocationMethod);
        });

        CreateOnBothSurfaces(["--edge-zone", "scenario-edge"], new() { ["EdgeZone"] = "scenario-edge" }, (body, pip) =>
        {
            Assert.Equal("scenario-edge", body.GetProperty("extendedLocation").GetProperty("name").GetString());
            Assert.Equal("EdgeZone", body.GetProperty("extendedLocation").GetProperty("type").GetString());
            Assert.Equal("scenario-edge", pip.ExtendedLocationName);
            Assert.Equal("EdgeZone", pip.ExtendedLocationType);
        });

        CreateOnBothSurfaces(
            ["--public-ip-prefix", "scenario-prefix", "--ip-address", "203.0.113.10"],
            new() { ["PublicIpPrefix"] = "scenario-prefix", ["IpAddress"] = "203.0.113.10" },
            (body, pip) =>
            {
                var properties = body.GetProperty("properties");
                Assert.Equal($"{networkIds}/publicIPPrefixes/scenario-prefix", properties.GetProperty("publicIPPrefix").GetProperty("id").GetString());
                Assert.Equal("203.0.113.10", properties.GetProperty("ipAddress").GetString());
                Assert.Equal($"{networkIds}/publicIPPrefixes/scenario-prefix", pip.PublicIpPrefixId);
            });

        CreateOnBothSurfaces(
            ["--dns-name", "scenario-label", "--reverse-fqdn", "scenario.contoso.com"],
            new() { ["DomainNameLabel"] = "scenario-label", ["ReverseFqdn"] = "scenario.contoso.com" },
            (body, pip) =>
            {
                var dnsSettings = body.GetProperty("properties").GetProperty("dnsSettings");
                Assert.Equal("scenario-label", dnsSettings.GetProperty("domainNameLabel").GetString());
                Assert.Equal("scenario.contoso.com", dnsSettings.GetProperty("reverseFqdn").GetString());
                Assert.Equal("scenario-label", pip.DnsSettingsDomainNameLabel);
                Assert.Equal("scenario.contoso.com", pip.DnsSettingsReverseFqdn);
            });

        CreateOnBothSurfaces(
            ["--protection-mode", "Enabled", "--ddos-protection-plan", "scenario-plan", "--ddos-custom-policy", "scenario-policy"],
            new() { ["DdosProtectionMode"] = "Enabled", ["DdosProtectionPlanId"] = "scenario-plan", ["DdosCustomPolicyId"] = "scenario-policy" },
            (body, pip) =>
            {
                var ddosSettings = body.GetProperty("properties").GetProperty("ddosSettings");
                Assert.Equal("Enabled", ddosSettings.GetProperty("protectionMode").GetString());
                Assert.Equal($"{networkIds}/ddosProtectionPlans/scenario-plan", ddosSettings.GetProperty("ddosProtectionPlan").GetProperty("id").GetString());
                Assert.Equal($"{networkIds}/ddosCustomPolicies/scenario-policy", ddosSettings.GetProperty("ddosCustomPolicy").GetProperty("id").GetString());
                Assert.Equal($"{networkIds}/ddosProtectionPlans/scenario-plan", pip.DdosProtectionPlanId);
                Assert.Equal($"{networkIds}/ddosCustomPolicies/scenario-policy", pip.DdosCustomPolicyId);
            });
    }

    /// <summary>
    /// Each of these inputs needs one more live address, adds cost or is not certain to work in the live
    /// region, so the test uses the fake backend.
    /// </summary>
    // Spec: network-public-ip-addresses-tests, T3.
    [Fact]
    public void Create_SendsOptionsThatAreNotInTheLiveLifecycle()
    {
        CreateOnBothSurfaces(["--version", "IPv6"], new() { ["IpAddressVersion"] = "IPv6" }, (body, pip) =>
        {
            Assert.Equal("IPv6", body.GetProperty("properties").GetProperty("publicIPAddressVersion").GetString());
            Assert.Equal("Static", body.GetProperty("properties").GetProperty("publicIPAllocationMethod").GetString());
            Assert.Equal("IPv6", pip.PublicIPAddressVersion);
            Assert.Equal("Static", pip.PublicIPAllocationMethod);
        });

        CreateOnBothSurfaces(["--sku", "Standard", "--tier", "Global"], new() { ["Sku"] = "Standard", ["Tier"] = "Global" }, (body, pip) =>
        {
            Assert.Equal("Standard", body.GetProperty("sku").GetProperty("name").GetString());
            Assert.Equal("Global", body.GetProperty("sku").GetProperty("tier").GetString());
            Assert.Equal("Standard", pip.SkuName);
            Assert.Equal("Global", pip.SkuTier);
        });

        CreateOnBothSurfaces(["--sku", "StandardV2"], new() { ["Sku"] = "StandardV2" }, (body, pip) =>
        {
            Assert.Equal("StandardV2", body.GetProperty("sku").GetProperty("name").GetString());
            Assert.Equal("StandardV2", pip.SkuName);
        });

        CreateOnBothSurfaces(["--protection-mode", "Enabled"], new() { ["DdosProtectionMode"] = "Enabled" }, (body, pip) =>
        {
            var ddosSettings = body.GetProperty("properties").GetProperty("ddosSettings");
            Assert.Equal("Enabled", ddosSettings.GetProperty("protectionMode").GetString());
            Assert.False(ddosSettings.TryGetProperty("ddosProtectionPlan", out _));
            Assert.Equal("Enabled", pip.DdosSettingsProtectionMode);
            Assert.Null(pip.DdosProtectionPlanId);
        });

        CreateOnBothSurfaces(
            ["--dns-name", "scenario-label", "--dns-name-scope", "TenantReuse", "--ip-tags", "RoutingPreference=Internet"],
            new()
            {
                ["DomainNameLabel"] = "scenario-label",
                ["DomainNameLabelScope"] = "TenantReuse",
                ["IpTag"] = new List<string> { "RoutingPreference=Internet" },
            },
            (body, pip) =>
            {
                var properties = body.GetProperty("properties");
                Assert.Equal("scenario-label", properties.GetProperty("dnsSettings").GetProperty("domainNameLabel").GetString());
                Assert.Equal("TenantReuse", properties.GetProperty("dnsSettings").GetProperty("domainNameLabelScope").GetString());
                var sentTag = Assert.Single(properties.GetProperty("ipTags").EnumerateArray());
                Assert.Equal("RoutingPreference", sentTag.GetProperty("ipTagType").GetString());
                Assert.Equal("Internet", sentTag.GetProperty("tag").GetString());

                Assert.Equal("scenario-label", pip.DnsSettingsDomainNameLabel);
                Assert.Equal("TenantReuse", pip.DnsSettingsDomainNameLabelScope);
                var ipTag = Assert.Single(pip.IpTags ?? []);
                Assert.Equal("RoutingPreference", ipTag.IpTagType);
                Assert.Equal("Internet", ipTag.Tag);
            });
    }

    /// <summary>
    /// Creates the address against a new fake backend on each surface, checks the request body and the
    /// output, and checks that both surfaces send the same body.
    /// </summary>
    private static void CreateOnBothSurfaces(string[] cliOptions, Dictionary<string, object> psParameters, Action<JsonElement, PublicIPAddress> assert)
    {
        string Create(ClientType surface, Func<ScenarioHost, IReadOnlyList<object>> run)
        {
            var record = new SessionRecord();
            using var host = new ScenarioHost(
                surface,
                new RecordPlaybackInterceptor(RecorderMode.Record, record),
                new FakePublicIpArmBackend(SubscriptionId, ResourceGroupName),
                extensions: [ExtensionUnderTest.Network]);
            var pip = Assert.IsType<PublicIPAddress>(Assert.Single(run(host)));

            var body = Assert.Single(record.Entries, entry => entry.Request.Method == "PUT").Request.Body!;
            using var document = JsonDocument.Parse(body);
            assert(document.RootElement, pip);
            return body;
        }

        var cliBody = Create(ClientType.CLI, host => host.RunCli(
        [
            "network", "public-ip", "create",
            "--subscription-id", SubscriptionId,
            "--resource-group", ResourceGroupName,
            "--name", PipName,
            "--location", Location,
            .. cliOptions,
        ]));
        var psBody = Create(ClientType.PowerShell, host => host.RunPowerShell(
            "New-AzPublicIpAddress",
            new Dictionary<string, object>(PsShowParameters().Concat(psParameters)) { ["Location"] = Location },
            extension: "Network"));
        Assert.Equal(cliBody, psBody);
    }

    /// <summary>Records the whole lifecycle from the CLI surface against the fake ARM backend.</summary>
    private static SessionRecord RecordFromCli()
    {
        var record = new SessionRecord();
        using var host = new ScenarioHost(
            ClientType.CLI,
            new RecordPlaybackInterceptor(RecorderMode.Record, record),
            new FakePublicIpArmBackend(SubscriptionId, ResourceGroupName),
            extensions: [ExtensionUnderTest.Network]);

        AssertCreated(host.RunCli(CreateArgs()));
        AssertShown(host.RunCli(ShowArgs()));
        AssertListed(host.RunCli(ListArgs()));
        host.RunCli(DeleteArgs());
        return record;
    }

    private static string[] CreateArgs() =>
    [
        "network", "public-ip", "create",
        "--subscription-id", SubscriptionId,
        "--resource-group", ResourceGroupName,
        "--name", PipName,
        "--location", Location,
        "--sku", "Standard",
        "--idle-timeout", "10",
        "--dns-name", "scenario-pip-label",
        "--zone", "1", "2", "3",
        "--ip-tags", "FirstPartyUsage=/Sql",
        "--tags", "env=scenario",
    ];

    private static string[] ShowArgs() =>
    [
        "network", "public-ip", "show",
        "--subscription-id", SubscriptionId,
        "--resource-group", ResourceGroupName,
        "--name", PipName,
    ];

    private static string[] ListArgs() =>
    [
        "network", "public-ip", "list",
        "--subscription-id", SubscriptionId,
        "--resource-group", ResourceGroupName,
    ];

    private static string[] DeleteArgs() =>
    [
        "network", "public-ip", "delete",
        "--subscription-id", SubscriptionId,
        "--resource-group", ResourceGroupName,
        "--name", PipName,
    ];

    private static Dictionary<string, object> PsCreateParameters() => new()
    {
        ["SubscriptionId"] = SubscriptionId,
        ["ResourceGroupName"] = ResourceGroupName,
        ["Name"] = PipName,
        ["Location"] = Location,
        ["Sku"] = "Standard",
        ["IdleTimeoutInMinutes"] = 10,
        ["DomainNameLabel"] = "scenario-pip-label",
        ["Zone"] = new List<string> { "1", "2", "3" },
        ["IpTag"] = new List<string> { "FirstPartyUsage=/Sql" },
        ["Tag"] = new List<string> { "env=scenario" },
    };

    private static Dictionary<string, object> PsShowParameters() => new()
    {
        ["SubscriptionId"] = SubscriptionId,
        ["ResourceGroupName"] = ResourceGroupName,
        ["Name"] = PipName,
    };

    private static Dictionary<string, object> PsListParameters() => new()
    {
        ["SubscriptionId"] = SubscriptionId,
        ["ResourceGroupName"] = ResourceGroupName,
    };

    private static void AssertCreated(IReadOnlyList<object> outputs) => AssertPip(Assert.Single(outputs));

    private static void AssertShown(IReadOnlyList<object> outputs) => AssertPip(Assert.Single(outputs));

    private static void AssertListed(IReadOnlyList<object> outputs)
    {
        var addresses = Assert.IsType<List<PublicIPAddress>>(Assert.Single(outputs));
        AssertPip(Assert.Single(addresses));
    }

    private static void AssertPip(object output)
    {
        var pip = Assert.IsType<PublicIPAddress>(output);
        Assert.Equal(PipName, pip.Name);
        Assert.Equal(Location, pip.Location);
        Assert.Equal("Succeeded", pip.ProvisioningState);
        Assert.Equal("scenario", pip.Tags?["env"]);
        Assert.Equal(["1", "2", "3"], pip.Zones ?? []);

        // The legacy defaults the customization applies, echoed back by the fake from the PUT body.
        Assert.Equal("Standard", pip.SkuName);
        Assert.Equal("Static", pip.PublicIPAllocationMethod);
        Assert.Equal("IPv4", pip.PublicIPAddressVersion);
        Assert.Equal(10, pip.IdleTimeoutInMinutes);
        Assert.Equal("scenario-pip-label", pip.DnsSettingsDomainNameLabel);

        var ipTag = Assert.Single(pip.IpTags ?? []);
        Assert.Equal("FirstPartyUsage", ipTag.IpTagType);
        Assert.Equal("/Sql", ipTag.Tag);
    }
}

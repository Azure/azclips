// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using Core.Abstractions;
using Microsoft.Azure.Azclips.Cmdlets.Network;
using Tests.Recording;

namespace Scenario.Tests;

/// <summary>The New-Az* Network cmdlets reject bad input before they send a request.</summary>
[Collection("Scenario Tests")]
public class NetworkCmdletInputTests
{
    private const string SubscriptionId = "00000000-0000-0000-0000-000000000000";

    public static TheoryData<Type> CreateCmdlets =>
    [
        typeof(NewVirtualNetworkCmdlet),
        typeof(NewNetworkSecurityGroupCmdlet),
        typeof(NewNetworkInterfaceCmdlet),
        typeof(NewPublicIpAddressCmdlet),
    ];

    [Theory]
    [MemberData(nameof(CreateCmdlets))]
    public void BlankLocation_IsRejected(Type cmdlet)
    {
        var (error, requestCount) = InvokeCreate(cmdlet, location: "  ", tag: null);

        Assert.Equal("Location", Assert.IsAssignableFrom<ParameterBindingException>(error).ParameterName);
        Assert.Equal(0, requestCount);
    }

    /// <summary>The command splits a tag at the first '=', so this key would lose its end.</summary>
    [Theory]
    [MemberData(nameof(CreateCmdlets))]
    public void TagKeyWithEqualsSign_IsRejected(Type cmdlet)
    {
        var (error, requestCount) = InvokeCreate(cmdlet, "eastus", new Hashtable { ["cost=center"] = "42" });

        var cause = Assert.IsType<PSArgumentException>(Assert.IsType<CmdletInvocationException>(error).InnerException);
        Assert.Contains("cost=center", cause.Message);
        Assert.Contains("-Tag", cause.Message);
        Assert.Equal(0, requestCount);
    }

    private static (Exception? Error, int RequestCount) InvokeCreate(Type cmdlet, string location, Hashtable? tag)
    {
        var record = new SessionRecord();
        using var host = new ScenarioHost(
            ClientType.PowerShell,
            new RecordPlaybackInterceptor(RecorderMode.Record, record),
            new FakeNsgArmBackend(SubscriptionId),
            extensions: [ExtensionUnderTest.Network]);
        var sessionState = InitialSessionState.CreateDefault2();
        sessionState.Commands.Add(new SessionStateCmdletEntry("New-Resource", cmdlet, null));
        using var runspace = RunspaceFactory.CreateRunspace(sessionState);
        runspace.Open();
        using var powerShell = PowerShell.Create();
        powerShell.Runspace = runspace;

        powerShell.AddCommand("New-Resource").AddParameters(new Dictionary<string, object?>
        {
            ["SubscriptionId"] = SubscriptionId,
            ["ResourceGroupName"] = "rg",
            ["Name"] = "resource",
            ["Location"] = location,
        });
        if (cmdlet == typeof(NewNetworkInterfaceCmdlet))
        {
            powerShell.AddParameter("SubnetId", "/subscriptions/s/resourceGroups/rg/providers/Microsoft.Network/virtualNetworks/v/subnets/default");
        }

        if (tag is not null)
        {
            powerShell.AddParameter("Tag", tag);
        }

        Exception? error = Record.Exception(() => powerShell.Invoke());
        return (error, record.Entries.Count);
    }
}

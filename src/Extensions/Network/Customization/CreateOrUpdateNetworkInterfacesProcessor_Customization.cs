// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Network.Models;

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>
/// Create behind <c>az network nic create</c> and <c>New-AzNetworkInterface</c>. It builds a network
/// interface with one IP configuration from simple text values, such as resource names and IDs.
/// </summary>
public class CreateOrUpdateNetworkInterfacesProcessor_Customization : CreateOrUpdateNetworkInterfacesProcessor
{
    private const string DefaultIpConfigurationName = "ipconfig1";

    /// <summary>Resource ID of the subnet, or its name together with <see cref="VnetName"/>.</summary>
    public string? Subnet { get; set; }

    /// <summary>Virtual network of a subnet name. Ignored when <see cref="Subnet"/> is an ID.</summary>
    public string? VnetName { get; set; }

    /// <summary>Name or resource ID of the public IP address.</summary>
    public string? PublicIpAddress { get; set; }

    /// <summary>Name or resource ID of the network security group.</summary>
    public string? NetworkSecurityGroup { get; set; }

    /// <summary>Static private IP address. When blank, Azure allocates one.</summary>
    public string? PrivateIpAddress { get; set; }

    /// <summary><c>IPv4</c> or <c>IPv6</c>. When blank, the API default applies.</summary>
    public string? PrivateIpAddressVersion { get; set; }

    /// <summary>Name of the IP configuration. When blank, it is <c>ipconfig1</c>.</summary>
    public string? IpConfigurationName { get; set; }

    /// <summary>Tags as <c>KEY[=VALUE]</c> texts.</summary>
    public List<string>? TagSpecs { get; set; }

    internal override async Task<HttpResponseMessage> SendAsync()
    {
        // The build checks all input, so it must come before the resource group read.
        NetworkInterface networkInterface = BuildNetworkInterface();
        networkInterface.Location = await ResolveLocationAsync(Location, SubscriptionId, ResourceGroupName);
        Body = networkInterface;
        return await base.SendAsync();
    }

    // Starts from a new object because the inherited setters put an empty parent object in Body for a
    // blank value. For the same reason, only values that are given are assigned here.
    private NetworkInterface BuildNetworkInterface()
    {
        NetworkInterface networkInterface = new()
        {
            Tags = NetworkInput.ParseTags(TagSpecs),
            IpConfigurations = [BuildIpConfiguration()],
        };

        if (ResolveId(NetworkSecurityGroup, NetworkResourceId.NetworkSecurityGroups) is { } networkSecurityGroupId)
        {
            networkInterface.NetworkSecurityGroupId = networkSecurityGroupId;
        }

        if (EnableAcceleratedNetworking is { } enableAcceleratedNetworking)
        {
            networkInterface.EnableAcceleratedNetworking = enableAcceleratedNetworking;
        }

        if (EnableIPForwarding is { } enableIPForwarding)
        {
            networkInterface.EnableIPForwarding = enableIPForwarding;
        }

        if (NetworkInput.Values(DnsSettingsDnsServers) is { } dnsServers)
        {
            networkInterface.DnsSettingsDnsServers = dnsServers;
        }

        if (!string.IsNullOrWhiteSpace(DnsSettingsInternalDnsNameLabel))
        {
            networkInterface.DnsSettingsInternalDnsNameLabel = DnsSettingsInternalDnsNameLabel;
        }

        if (!string.IsNullOrWhiteSpace(ExtendedLocationName))
        {
            networkInterface.ExtendedLocationName = ExtendedLocationName;
            networkInterface.ExtendedLocationType = NetworkInput.EdgeZoneType;
        }

        return networkInterface;
    }

    private NetworkInterfaceIPConfiguration BuildIpConfiguration()
    {
        bool isStatic = !string.IsNullOrWhiteSpace(PrivateIpAddress);
        NetworkInterfaceIPConfiguration ipConfiguration = new()
        {
            Name = string.IsNullOrWhiteSpace(IpConfigurationName) ? DefaultIpConfigurationName : IpConfigurationName,
            Subnet = new Subnet { Id = ResolveSubnetId() },
            PrivateIPAllocationMethod = isStatic ? "Static" : "Dynamic",
        };

        if (isStatic)
        {
            ipConfiguration.PrivateIPAddress = PrivateIpAddress;
        }

        if (!string.IsNullOrWhiteSpace(PrivateIpAddressVersion))
        {
            ipConfiguration.PrivateIPAddressVersion = PrivateIpAddressVersion;
        }

        if (ResolveId(PublicIpAddress, NetworkResourceId.PublicIPAddresses) is { } publicIpAddressId)
        {
            ipConfiguration.PublicIPAddress = new PublicIPAddress { Id = publicIpAddressId };
        }

        return ipConfiguration;
    }

    /// <exception cref="InvalidInputException">The subnet is blank, or is a name without a virtual network name.</exception>
    private string ResolveSubnetId()
    {
        string subnet = Subnet ?? string.Empty;
        bool isComplete = NetworkResourceId.IsId(subnet) || !string.IsNullOrWhiteSpace(VnetName);

        return (isComplete ? ResolveId(subnet, NetworkResourceId.SubnetsOf(VnetName ?? string.Empty)) : null)
            ?? throw AzclipsErrorException.InvalidInput(
                $"'{subnet}' is not a subnet ID. Specify a subnet ID. A subnet name also needs the name of its virtual network.");
    }

    private string? ResolveId(string? nameOrId, string resourceType)
        => NetworkResourceId.Resolve(nameOrId, resourceType, SubscriptionId, ResourceGroupName);
}

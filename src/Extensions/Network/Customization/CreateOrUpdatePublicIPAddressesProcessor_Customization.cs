// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Core.Abstractions;
using Microsoft.Azure.Azclips.Extensions.Network.Models;

namespace Microsoft.Azure.Azclips.Extensions.Network.Processors;

/// <summary>
/// Create behind <c>az network public-ip create</c> and <c>New-AzPublicIpAddress</c>. It adds the
/// default values and changes names, tags and IP tags to the form that Azure needs.
/// </summary>
public class CreateOrUpdatePublicIPAddressesProcessor_Customization : CreateOrUpdatePublicIPAddressesProcessor
{
    private const string IpTagsOption = "IP tags";
    private const string IpTagsFormat = "TYPE=VALUE";
    private const int DefaultIdleTimeoutInMinutes = 4;

    /// <summary>Tags as <c>KEY[=VALUE]</c> texts.</summary>
    public List<string>? TagSpecs { get; set; }

    /// <summary>IP tags as <c>TYPE=VALUE</c> texts, for example <c>RoutingPreference=Internet</c>.</summary>
    public List<string>? IpTagSpecs { get; set; }

    /// <summary>Name or resource ID of the public IP prefix.</summary>
    public string? PublicIpPrefix { get; set; }

    /// <summary>Name or resource ID of the DDoS protection plan.</summary>
    public string? DdosProtectionPlan { get; set; }

    /// <summary>Name or resource ID of the DDoS custom policy.</summary>
    public string? DdosCustomPolicy { get; set; }

    internal override async Task<HttpResponseMessage> SendAsync()
    {
        // The body comes first: bad input must also prevent the resource group read.
        PublicIPAddress body = BuildBody();
        body.Location = await ResolveLocationAsync(Location, SubscriptionId, ResourceGroupName);
        Body = body;
        return await base.SendAsync();
    }

    // Builds a new object from the inputs. Only values that are given are assigned, because a null
    // assignment can put an empty object in the body.
    private PublicIPAddress BuildBody()
    {
        string skuName = Given(SkuName) ?? "Standard";
        PublicIPAddress body = new()
        {
            Tags = NetworkInput.ParseTags(TagSpecs),
            Zones = NetworkInput.Values(Zones),
            SkuName = skuName,
            PublicIPAllocationMethod = Given(PublicIPAllocationMethod)
                ?? (skuName.Equals("Basic", StringComparison.OrdinalIgnoreCase) ? "Dynamic" : "Static"),
            PublicIPAddressVersion = Given(PublicIPAddressVersion) ?? "IPv4",
            IdleTimeoutInMinutes = IdleTimeoutInMinutes is null or 0 ? DefaultIdleTimeoutInMinutes : IdleTimeoutInMinutes,
        };

        if (Given(SkuTier) is { } skuTier)
        {
            body.SkuTier = skuTier;
        }

        if (Given(ExtendedLocationName) is { } edgeZone)
        {
            body.ExtendedLocationName = edgeZone;
            body.ExtendedLocationType = NetworkInput.EdgeZoneType;
        }

        if (Given(IpAddress) is { } ipAddress)
        {
            body.IpAddress = ipAddress;
        }

        if (ParseIpTags(IpTagSpecs) is { } ipTags)
        {
            body.IpTags = ipTags;
        }

        if (Given(DnsSettingsDomainNameLabel) is { } domainNameLabel)
        {
            body.DnsSettingsDomainNameLabel = domainNameLabel;
        }

        if (Given(DnsSettingsDomainNameLabelScope) is { } domainNameLabelScope)
        {
            body.DnsSettingsDomainNameLabelScope = domainNameLabelScope;
        }

        if (Given(DnsSettingsReverseFqdn) is { } reverseFqdn)
        {
            body.DnsSettingsReverseFqdn = reverseFqdn;
        }

        if (ResolveId(PublicIpPrefix, NetworkResourceId.PublicIPPrefixes) is { } publicIpPrefixId)
        {
            body.PublicIpPrefixId = publicIpPrefixId;
        }

        if (Given(DdosSettingsProtectionMode) is { } protectionMode)
        {
            body.DdosSettingsProtectionMode = protectionMode;
        }

        if (ResolveId(DdosProtectionPlan, NetworkResourceId.DdosProtectionPlans) is { } ddosProtectionPlanId)
        {
            body.DdosProtectionPlanId = ddosProtectionPlanId;
        }

        if (ResolveId(DdosCustomPolicy, NetworkResourceId.DdosCustomPolicies) is { } ddosCustomPolicyId)
        {
            body.DdosCustomPolicyId = ddosCustomPolicyId;
        }

        return body;
    }

    private string? ResolveId(string? nameOrId, string resourceType)
        => NetworkResourceId.Resolve(nameOrId, resourceType, SubscriptionId, ResourceGroupName);

    private static string? Given(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>Changes <c>TYPE=VALUE</c> texts to IP tags, or returns null when there are none.</summary>
    /// <exception cref="InvalidInputException">The <c>=</c>, the type or the value is missing.</exception>
    private static List<IpTag>? ParseIpTags(List<string>? specs)
        => NetworkInput.Values(specs)?.Select(spec =>
        {
            (string type, string tag) = NetworkInput.SplitKeyValue(spec, IpTagsOption, IpTagsFormat);
            return string.IsNullOrWhiteSpace(tag)
                ? throw AzclipsErrorException.InvalidInput(
                    $"Invalid value '{spec}' in {IpTagsOption}. The value is empty. Expected {IpTagsFormat}.")
                : new IpTag { IpTagType = type, Tag = tag };
        }).ToList();
}

// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Text.Json.Serialization;

namespace Microsoft.Azure.Azclips.Extensions.Network.Models;

/// <summary>
/// Adds the main values of the attached IP configuration, so that PowerShell shows them directly.
/// They are not in the JSON: CLI output and request bodies keep the nested Azure shape.
/// </summary>
public partial class PublicIPAddress
{
    /// <summary>Resource ID of the attached IP configuration.</summary>
    [JsonIgnore]
    public string? IpConfigurationId => Properties?.IpConfiguration?.Id;

    /// <summary>Private IP address of the attached IP configuration. Azure returns it only when expanded.</summary>
    [JsonIgnore]
    public string? PrivateIPAddress => Properties?.IpConfiguration?.Properties?.PrivateIPAddress;

    /// <summary>Subnet ID of the attached IP configuration. Azure returns it only when expanded.</summary>
    [JsonIgnore]
    public string? SubnetId => Properties?.IpConfiguration?.Properties?.Subnet?.Id;
}

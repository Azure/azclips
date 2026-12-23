---
document type: cmdlet
external help file: Microsoft.Azure.Azclips.Cmdlets.Network.dll-Help.xml
HelpUri: https://learn.microsoft.com/powershell/module/az.network/new-azvirtualnetwork?view=azps-preview
Locale: en-US
Module Name: Network
ms.date: 12/23/2026
PlatyPS schema version: 2024-05-01
title: New-AzVirtualNetwork
---

# New-AzVirtualNetwork

## SYNOPSIS

Create a virtual network, or replace an existing one.

## SYNTAX

### __AllParameterSets

```
New-AzVirtualNetwork -Name <string> -Location <string> -ResourceGroupName <string>
 [-SubscriptionId <string>] [-AddressPrefix <string[]>] [-Subnet <Object[]>]
 [-SubnetNames <string[]>] [-SubnetAddressPrefixes <string[][]>] [-DnsServer <string[]>]
 [-Tag <hashtable>] [-EnableDdosProtection] [-DdosProtectionPlanId <string>] [-EnableVmProtection]
 [-FlowTimeout <int>] [-BgpCommunity <string>] [-EnableEncryption]
 [-EncryptionEnforcementPolicy <string>] [-EdgeZone <string>]
 [-PrivateEndpointVNetPoliciesValue <string>] [-IpAllocation <string[]>]
 [-IpamPoolPrefixAllocation <string[]>] [-SummarizedGatewayPrefix <string[]>] [-Profile <string>]
 [-WhatIf] [-Confirm] [<CommonParameters>]
```

## ALIASES

## DESCRIPTION

Creates a virtual network, with or without subnets. `-Location` is required.
If a virtual network with this name exists, the cmdlet replaces it. Settings that you do not give go back to their defaults, and subnets that you do not give are removed.
When both `-AddressPrefix` and `-IpamPoolPrefixAllocation` are omitted, the address space is `10.0.0.0/16`.

There are two ways to give subnets. If you use both, only `-Subnet` is used.
Use `-Subnet` with one hashtable for each subnet when the subnets have settings.
Use `-SubnetNames` and `-SubnetAddressPrefixes` for simple subnets. The first prefix list belongs to the first name, and so on. Prefixes without subnet names, or more prefix lists than names, are an error.

## EXAMPLES

### Create a virtual network with one subnet

```powershell
New-AzVirtualNetwork -ResourceGroupName myrg -Name myvnet -Location eastus -AddressPrefix 10.0.0.0/16 `
    -Subnet @{ Name = 'default'; AddressPrefix = '10.0.0.0/24' }
```

### Create subnets from names and prefixes

The subnet `web` gets `10.0.1.0/24`, and the subnet `data` gets `10.0.2.0/24`.

```powershell
New-AzVirtualNetwork -ResourceGroupName myrg -Name myvnet -Location eastus -AddressPrefix 10.0.0.0/16 `
    -SubnetNames web, data -SubnetAddressPrefixes 10.0.1.0/24, 10.0.2.0/24
```

### Create subnets with different settings

The network security group `mynsg` must be in the same resource group. Give a resource ID for a group in a different resource group.

```powershell
$web = @{ Name = 'web'; AddressPrefix = '10.0.1.0/24'; Nsg = 'mynsg'; DefaultOutboundAccess = $false }
$data = @{ Name = 'data'; AddressPrefix = '10.0.2.0/24'; ServiceEndpoints = 'Microsoft.Storage', 'Microsoft.Sql' }
New-AzVirtualNetwork -ResourceGroupName myrg -Name myvnet -Location eastus -AddressPrefix 10.0.0.0/16 -Subnet $web, $data
```

### Set DNS servers, tags, and a flow timeout

```powershell
New-AzVirtualNetwork -ResourceGroupName myrg -Name myvnet -Location eastus -AddressPrefix 10.0.0.0/16 `
    -DnsServer 10.0.0.4, 10.0.0.5 -Tag @{ owner = 'team-a'; env = 'prod' } -FlowTimeout 10
```

### Enable encryption

```powershell
New-AzVirtualNetwork -ResourceGroupName myrg -Name myvnet -Location eastus -AddressPrefix 10.0.0.0/16 `
    -EnableEncryption -EncryptionEnforcementPolicy AllowUnencrypted
```

### Get the address space from an IPAM pool

```powershell
$poolId = '/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/myrg/providers/Microsoft.Network/networkManagers/mymanager/ipamPools/mypool'
New-AzVirtualNetwork -ResourceGroupName myrg -Name myvnet -Location eastus -IpamPoolPrefixAllocation $poolId
```

## PARAMETERS

### -AddressPrefix

IP address prefixes for the virtual network, for example `10.0.0.0/16`. Defaults to `10.0.0.0/16`, unless an IPAM pool is given.

```yaml
Type: System.String[]
DefaultValue: ''
SupportsWildcards: false
Aliases:
- AddressPrefixes
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -BgpCommunity

BGP community that is sent with the routes of the virtual network, for example `12076:20000`.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Confirm

Prompts you for confirmation before running the cmdlet.

```yaml
Type: System.Management.Automation.SwitchParameter
DefaultValue: ''
SupportsWildcards: false
Aliases:
- cf
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -DdosProtectionPlanId

Name or resource ID of the DDoS protection plan. A value that starts with `/` is a resource ID. Any other value is the name of a resource in the same subscription and resource group.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -DnsServer

IP addresses of the DNS servers for the virtual network.

```yaml
Type: System.String[]
DefaultValue: ''
SupportsWildcards: false
Aliases:
- DnsServers
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -EdgeZone

Name of the edge zone for the virtual network.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -EnableDdosProtection

Enables DDoS protection. It also needs `-DdosProtectionPlanId`.

```yaml
Type: System.Management.Automation.SwitchParameter
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -EnableEncryption

Enables encryption on the virtual network.

```yaml
Type: System.Management.Automation.SwitchParameter
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -EnableVmProtection

Enables VM protection for all subnets in the virtual network.

```yaml
Type: System.Management.Automation.SwitchParameter
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -EncryptionEnforcementPolicy

What to do with traffic of virtual machines that do not support encryption. Accepted values are `DropUnencrypted` and `AllowUnencrypted`. Use it together with `-EnableEncryption`. Without that switch, encryption stays off.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -FlowTimeout

Flow timeout for connections between virtual machines, in minutes from 4 to 30.

```yaml
Type: System.Int32
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -IpAllocation

Resource IDs of the IP allocations for the virtual network. A name is an error.

```yaml
Type: System.String[]
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -IpamPoolPrefixAllocation

Resource IDs of the IPAM pools that give the address space.

```yaml
Type: System.String[]
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Location

Azure region of the virtual network, for example `eastus`. It is required and cannot be blank. The cmdlet does not use the location of the resource group.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: true
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Name

Name of the virtual network. A virtual network that already has this name is replaced, and subnets that you do not give are removed.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases:
- ResourceName
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: true
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -PrivateEndpointVNetPoliciesValue

Private endpoint policies for the virtual network. Accepted values are `Disabled` and `Basic`.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Profile

Name of the saved AzClips profile to use for this command. Defaults to the active profile. Use `Get-AzProfile` to list the saved profiles.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -ResourceGroupName

Name of an existing resource group for the virtual network.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: true
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Subnet

Subnets to create, as hashtables or subnet objects. Subnet objects, such as those from `Get-AzVirtualNetwork`, are sent without changes.

In a hashtable, only `Name` is required. The other keys are `AddressPrefix`, `AddressPrefixes`, `Nsg` (or `NetworkSecurityGroup`), `RouteTable`, `NatGateway`, `DefaultOutboundAccess`, `ServiceEndpoints`, `ServiceEndpointPolicy`, `Delegations`, `IpamPoolPrefixAllocations`, `DisablePrivateEndpointNetworkPolicies`, and `DisablePrivateLinkServiceNetworkPolicies`. An unknown key is an error.

For more than one value, give an array or a text with commas. `Nsg`, `RouteTable`, `NatGateway`, and `ServiceEndpointPolicy` accept a resource ID, or a name in the same resource group. An IPAM pool is `POOL_ID` or `POOL_ID|NUMBER`, where the number is the number of IP addresses.

```yaml
Type: System.Object[]
DefaultValue: ''
SupportsWildcards: false
Aliases:
- Subnets
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -SubnetAddressPrefixes

IP address prefixes for the subnets in `-SubnetNames`, one list for each name, in the same order. Prefixes without subnet names are an error. For one subnet with two prefixes, put a comma before the list: `,@('10.0.1.0/24', '10.0.2.0/24')`.

```yaml
Type: System.String[][]
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -SubnetNames

Names of the subnets to create. Ignored when `-Subnet` is given.

```yaml
Type: System.String[]
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -SubscriptionId

ID of the subscription for the virtual network. Defaults to the subscription of the active profile.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -SummarizedGatewayPrefix

Summarized IP address prefixes that the gateway of the virtual network advertises.

```yaml
Type: System.String[]
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Tag

Tags for the resource, as a hashtable, for example `@{ owner = 'team-a' }`. A key that contains `=` is an error.

```yaml
Type: System.Collections.Hashtable
DefaultValue: ''
SupportsWildcards: false
Aliases:
- Tags
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -WhatIf

Runs the command in a mode that only reports what would happen without performing the actions.

```yaml
Type: System.Management.Automation.SwitchParameter
DefaultValue: ''
SupportsWildcards: false
Aliases:
- wi
ParameterSets:
- Name: (All)
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### CommonParameters

This cmdlet supports the common parameters: -Debug, -ErrorAction, -ErrorVariable,
-InformationAction, -InformationVariable, -OutBuffer, -OutVariable, -PipelineVariable,
-ProgressAction, -Verbose, -WarningAction, and -WarningVariable. For more information, see
[about_CommonParameters](https://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

## OUTPUTS

### Microsoft.Azure.Azclips.Extensions.Network.Models.VirtualNetwork

The new virtual network, with its address space, subnets, and provisioning state.

## NOTES

## RELATED LINKS

[Get-AzVirtualNetwork](./Get-AzVirtualNetwork.md)

[Remove-AzVirtualNetwork](./Remove-AzVirtualNetwork.md)

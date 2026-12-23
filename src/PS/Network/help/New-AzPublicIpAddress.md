---
document type: cmdlet
external help file: Microsoft.Azure.Azclips.Cmdlets.Network.dll-Help.xml
HelpUri: https://learn.microsoft.com/powershell/module/az.network/new-azpublicipaddress?view=azps-preview
Locale: en-US
Module Name: Network
ms.date: 12/23/2026
PlatyPS schema version: 2024-05-01
title: New-AzPublicIpAddress
---

# New-AzPublicIpAddress

## SYNOPSIS

Create a public IP address, or replace an existing one.

## SYNTAX

### __AllParameterSets

```
New-AzPublicIpAddress -Name <string> -Location <string> -ResourceGroupName <string>
 [-SubscriptionId <string>] [-Sku <string>] [-Tier <string>] [-AllocationMethod <string>]
 [-IpAddressVersion <string>] [-DomainNameLabel <string>] [-DomainNameLabelScope <string>]
 [-ReverseFqdn <string>] [-IdleTimeoutInMinutes <int>] [-IpAddress <string>] [-IpTag <hashtable>]
 [-PublicIpPrefix <string>] [-DdosProtectionMode <string>] [-DdosProtectionPlanId <string>]
 [-DdosCustomPolicyId <string>] [-Zone <string[]>] [-EdgeZone <string>] [-Tag <hashtable>]
 [-Profile <string>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

## ALIASES

## DESCRIPTION

Creates a public IP address. `-Location` is required.
If a public IP address with this name exists, the cmdlet replaces it. Settings that you do not give go back to their defaults.
The defaults are SKU `Standard`, version `IPv4`, and an idle timeout of 4 minutes. The allocation method is `Static`, or `Dynamic` for the `Basic` SKU.
When you use a public IP prefix, the SKU and the version must match the prefix.

## EXAMPLES

### Create a public IP address

```powershell
New-AzPublicIpAddress -ResourceGroupName myrg -Name mypip -Location eastus
```

### Create an address in three availability zones

```powershell
New-AzPublicIpAddress -ResourceGroupName myrg -Name mypip -Location eastus -Zone 1, 2, 3
```

### Set a DNS name, tags, and an idle timeout

```powershell
New-AzPublicIpAddress -ResourceGroupName myrg -Name mypip -Location eastus `
    -DomainNameLabel mylabel -Tag @{ owner = 'team-a'; env = 'prod' } -IdleTimeoutInMinutes 10
```

### Create an IPv6 address

```powershell
New-AzPublicIpAddress -ResourceGroupName myrg -Name mypip -Location eastus -IpAddressVersion IPv6
```

### Take the address from a public IP prefix

```powershell
New-AzPublicIpAddress -ResourceGroupName myrg -Name mypip -Location eastus -PublicIpPrefix myprefix
```

### Route traffic through the internet with an IP tag

```powershell
New-AzPublicIpAddress -ResourceGroupName myrg -Name mypip -Location eastus -IpTag @{ RoutingPreference = 'Internet' }
```

### Enable DDoS protection

```powershell
New-AzPublicIpAddress -ResourceGroupName myrg -Name mypip -Location eastus `
    -DdosProtectionMode Enabled -DdosProtectionPlanId myplan
```

## PARAMETERS

### -AllocationMethod

IP address allocation method. Accepted values are `Static` and `Dynamic`. Defaults to `Static`, or to `Dynamic` for the `Basic` SKU.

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

### -DdosCustomPolicyId

Name or resource ID of the DDoS custom policy. A value that starts with `/` is a resource ID. Any other value is the name of a resource in the same subscription and resource group.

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

### -DdosProtectionMode

DDoS protection mode. Accepted values are `VirtualNetworkInherited`, `Enabled`, and `Disabled`.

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

### -DomainNameLabel

Domain name label. It is the first part of the DNS name of the public IP address.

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

### -DomainNameLabelScope

Scope in which the domain name label can be used again. Accepted values are `TenantReuse`, `SubscriptionReuse`, `ResourceGroupReuse`, and `NoReuse`.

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

### -EdgeZone

Name of the edge zone for the public IP address.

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

### -IdleTimeoutInMinutes

Idle timeout in minutes, from 4 to 30. Defaults to 4.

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

### -IpAddress

IP address to use. When omitted, Azure selects the address.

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

### -IpAddressVersion

IP address version. Accepted values are `IPv4` and `IPv6`. Defaults to `IPv4`. It must match the public IP prefix, if one is given.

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

### -IpTag

IP tags, as a hashtable of type and value, for example `@{ RoutingPreference = 'Internet' }`. An empty value, or a key that contains `=`, is an error.

```yaml
Type: System.Collections.Hashtable
DefaultValue: ''
SupportsWildcards: false
Aliases:
- IpTags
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

Azure region of the public IP address, for example `eastus`. It is required and cannot be blank. The cmdlet does not use the location of the resource group.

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

Name of the public IP address. A public IP address that already has this name is replaced.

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

### -PublicIpPrefix

Name or resource ID of the public IP prefix to take the address from. A value that starts with `/` is a resource ID. Any other value is the name of a resource in the same subscription and resource group.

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

Name of an existing resource group for the public IP address.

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

### -ReverseFqdn

Reverse FQDN: a full domain name that resolves to this public IP address.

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

### -Sku

SKU of the public IP address. Accepted values are `Basic`, `Standard`, and `StandardV2`. Defaults to `Standard`. It must match the public IP prefix, if one is given.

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

### -SubscriptionId

ID of the subscription for the public IP address. Defaults to the subscription of the active profile.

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

### -Tier

SKU tier of the public IP address. Accepted values are `Regional` and `Global`.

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

### -Zone

Availability zones for the public IP address, for example `1, 2, 3`.

```yaml
Type: System.String[]
DefaultValue: ''
SupportsWildcards: false
Aliases:
- Zones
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

### Microsoft.Azure.Azclips.Extensions.Network.Models.PublicIPAddress

The new public IP address.

## NOTES

## RELATED LINKS

[Get-AzPublicIpAddress](./Get-AzPublicIpAddress.md)

[Remove-AzPublicIpAddress](./Remove-AzPublicIpAddress.md)

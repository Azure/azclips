---
document type: cmdlet
external help file: Microsoft.Azure.Azclips.Cmdlets.Network.dll-Help.xml
HelpUri: https://learn.microsoft.com/powershell/module/az.network/get-azvirtualnetwork?view=azps-preview
Locale: en-US
Module Name: Network
ms.date: 12/23/2026
PlatyPS schema version: 2024-05-01
title: Get-AzVirtualNetwork
---

# Get-AzVirtualNetwork

## SYNOPSIS

Get one virtual network, or list virtual networks.

## SYNTAX

### List (Default)

```
Get-AzVirtualNetwork [-SubscriptionId <string>] [-ResourceGroupName <string>] [-Profile <string>]
 [<CommonParameters>]
```

### Get

```
Get-AzVirtualNetwork -ResourceGroupName <string> -Name <string> [-SubscriptionId <string>]
 [-ExpandResource <string>] [-Profile <string>] [<CommonParameters>]
```

## ALIASES

## DESCRIPTION

Gets one virtual network when you give `-Name` and `-ResourceGroupName`.
Without `-Name`, the cmdlet lists the virtual networks in the resource group. Without `-ResourceGroupName`, it lists all virtual networks in the subscription.
Wildcards are not supported.

## EXAMPLES

### Get a virtual network

```powershell
Get-AzVirtualNetwork -ResourceGroupName myrg -Name myvnet
```

### Show the IP configurations in the subnets

Use `-ExpandResource` to get the full content of a linked resource instead of only its ID.

```powershell
Get-AzVirtualNetwork -ResourceGroupName myrg -Name myvnet -ExpandResource subnets/ipConfigurations
```

### List the virtual networks in a resource group

```powershell
Get-AzVirtualNetwork -ResourceGroupName myrg
```

### List all virtual networks in the subscription

```powershell
Get-AzVirtualNetwork
```

## PARAMETERS

### -ExpandResource

Linked resources to include in full, for example `subnets/ipConfigurations`. Use it together with `-Name`.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: Get
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Name

Name of the virtual network. It also needs `-ResourceGroupName`.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases:
- ResourceName
ParameterSets:
- Name: Get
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

### -ResourceGroupName

Name of the resource group. It is required with `-Name`. Without it, the cmdlet lists all virtual networks in the subscription.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: List
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
- Name: Get
  Position: Named
  IsRequired: true
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -SubscriptionId

ID of the subscription to read from. Defaults to the subscription of the active profile.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: List
  Position: Named
  IsRequired: false
  ValueFromPipeline: false
  ValueFromPipelineByPropertyName: false
  ValueFromRemainingArguments: false
- Name: Get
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

The virtual network with the given name, or each virtual network in the list.

## NOTES

## RELATED LINKS

[New-AzVirtualNetwork](./New-AzVirtualNetwork.md)

[Remove-AzVirtualNetwork](./Remove-AzVirtualNetwork.md)

---
document type: cmdlet
external help file: Microsoft.Azure.Azclips.Cmdlets.Network.dll-Help.xml
HelpUri: https://learn.microsoft.com/powershell/module/az.network/get-aznetworkinterface?view=azps-preview
Locale: en-US
Module Name: Network
ms.date: 12/23/2026
PlatyPS schema version: 2024-05-01
title: Get-AzNetworkInterface
---

# Get-AzNetworkInterface

## SYNOPSIS

Get one network interface, or list network interfaces.

## SYNTAX

### List (Default)

```
Get-AzNetworkInterface [-SubscriptionId <string>] [-ResourceGroupName <string>] [-Profile <string>]
 [<CommonParameters>]
```

### Get

```
Get-AzNetworkInterface -ResourceGroupName <string> -Name <string> [-SubscriptionId <string>]
 [-ExpandResource <string>] [-Profile <string>] [<CommonParameters>]
```

## ALIASES

## DESCRIPTION

Gets one network interface when you give `-Name` and `-ResourceGroupName`.
Without `-Name`, the cmdlet lists the network interfaces in the resource group. Without `-ResourceGroupName`, it lists all network interfaces in the subscription.
Wildcards are not supported.

## EXAMPLES

### Get a network interface

```powershell
Get-AzNetworkInterface -ResourceGroupName myrg -Name mynic
```

### Show the public IP address of a network interface

Use `-ExpandResource` to get the full content of a linked resource instead of only its ID.

```powershell
Get-AzNetworkInterface -ResourceGroupName myrg -Name mynic -ExpandResource ipConfigurations/publicIPAddress
```

### List the network interfaces in a resource group

```powershell
Get-AzNetworkInterface -ResourceGroupName myrg
```

### List all network interfaces in the subscription

```powershell
Get-AzNetworkInterface
```

## PARAMETERS

### -ExpandResource

Linked resources to include in full, for example `ipConfigurations/publicIPAddress`. Use it together with `-Name`.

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

Name of the network interface. It also needs `-ResourceGroupName`.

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

Name of the resource group. It is required with `-Name`. Without it, the cmdlet lists all network interfaces in the subscription.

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

### Microsoft.Azure.Azclips.Extensions.Network.Models.NetworkInterface

The network interface with the given name, or each network interface in the list.

## NOTES

## RELATED LINKS

[New-AzNetworkInterface](./New-AzNetworkInterface.md)

[Remove-AzNetworkInterface](./Remove-AzNetworkInterface.md)

# network-network-security-groups-tests Specification

## Purpose
Defines the scenario tests that verify the network security group commands of the Network extension in the CLI and PowerShell.

## Requirements

### Requirement: Create a network security group with location and tags only

The scenario tests SHALL verify the behavior requirement "Create a network security group with location and tags only".

#### Scenario: T1 Network security group lifecycle with its virtual network
- **WHEN** the CLI runs `network nsg create` with a tag and no location
- **THEN** the output has the given name and tag, the location of the resource group, the resource type and the state `Succeeded`
- **AND** the output has no security rules and exactly the six default rules of Azure
- **AND** the request body has only the location and the tag
- **WHEN** the CLI runs `network nsg show`
- **THEN** the output has the same values
- **WHEN** the CLI runs `network nsg list` for the resource group
- **THEN** the list has exactly this group, with the same values
- **WHEN** a subnet and a network interface use the group and the CLI runs `network nsg show` with `--expand subnets`
- **THEN** the request URI has `$expand=subnets`
- **AND** the output has exactly that subnet and that network interface
- **WHEN** the CLI runs `network nsg delete`
- **THEN** the command writes no output
- **WHEN** the CLI runs `network nsg list` after the delete
- **THEN** the only output object is an empty list
- **WHEN** PowerShell runs `New-AzNetworkSecurityGroup`, `Get-AzNetworkSecurityGroup` and `Remove-AzNetworkSecurityGroup` with the same values and a location
- **THEN** each command sends the same request body and has the same result as the CLI

### Requirement: NSG list scope

The scenario tests SHALL verify the behavior requirement "NSG list scope".

#### Scenario: T2 List all network security groups in a subscription
- **WHEN** `network nsg list` or `Get-AzNetworkSecurityGroup` runs for the subscription on the fake backend
- **THEN** the list has the groups of both pages
- **AND** each item has the type `Microsoft.Network/networkSecurityGroups`

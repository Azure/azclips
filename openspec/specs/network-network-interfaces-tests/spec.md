# network-network-interfaces-tests Specification

## Purpose
Defines the scenario tests that verify the network interface commands of the Network extension in the CLI and PowerShell.

## Requirements

### Requirement: Create a network interface with one IP configuration

The scenario tests SHALL verify the behavior requirement "Create a network interface with one IP configuration".

#### Scenario: T1 Network interface lifecycle
- **WHEN** the CLI runs `network nic create` with only a virtual network name and a subnet name
- **THEN** the output has the location of the resource group and the state `Succeeded`
- **AND** the output has one IP configuration `ipconfig1` with dynamic allocation and no public IP address
- **AND** the output has no network security group
- **WHEN** the CLI runs `network nic create` again with a public IP address, a network security group, a private IP address, accelerated networking, IP forwarding, DNS values and a tag
- **THEN** the private IP address is static and has the given value
- **AND** the output has each other given value
- **WHEN** the CLI runs `network nic create` again with full IDs and without the other options
- **THEN** the allocation is dynamic and IP forwarding is false, because a create replaces the resource
- **WHEN** the CLI runs `network nic show`
- **THEN** the name of the public IP address is absent
- **WHEN** the CLI runs `network nic show` with the public IP address expanded
- **THEN** the output has the name of the public IP address
- **WHEN** the CLI runs `network nic list` for the resource group
- **THEN** the list has exactly this network interface
- **WHEN** the CLI runs `network nic delete`
- **THEN** the command writes no output
- **WHEN** the CLI runs `network nic list` after the delete
- **THEN** the list is empty
- **WHEN** the CLI runs `network nic show` after the delete
- **THEN** the command fails with status 404
- **WHEN** PowerShell runs `New-AzNetworkInterface`, `Get-AzNetworkInterface` and `Remove-AzNetworkInterface` with the same values as IDs
- **THEN** each command sends the same request body and has the same result as the CLI

### Requirement: List network interfaces by scope

The scenario tests SHALL verify the behavior requirement "List network interfaces by scope".

#### Scenario: T2 List network interfaces in the subscription
- **WHEN** `network nic list` or `Get-AzNetworkInterface` runs without a resource group on the fake backend
- **THEN** the request URI has the subscription and no resource group
- **AND** the list has the one network interface

### Requirement: Create a network interface in an edge zone

The scenario tests SHALL verify the behavior requirement "Create a network interface in an edge zone".

#### Scenario: T3 Create in an edge zone
- **WHEN** `network nic create` or `New-AzNetworkInterface` runs with an edge zone on the fake backend
- **THEN** the request body and the output have the edge zone name and the type `EdgeZone`

### Requirement: Name the IP configuration from PowerShell

The scenario tests SHALL verify the behavior requirement "Name the IP configuration from PowerShell".

#### Scenario: T4 PowerShell create options through the real cmdlet
- **WHEN** the real `New-AzNetworkInterface` cmdlet runs with `-IpConfigurationName`, `-InternalDnsNameLabel` and `-EnableIPForwarding` on the fake backend
- **THEN** the output has one IP configuration with the given name
- **AND** the output has the given DNS name label
- **AND** IP forwarding is true

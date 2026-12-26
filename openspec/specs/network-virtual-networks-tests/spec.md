# network-virtual-networks-tests Specification

## Purpose
Defines the scenario tests that verify the virtual network commands of the Network extension in the CLI and PowerShell.

## Requirements

### Requirement: Virtual network create request and output

The scenario tests SHALL verify the behavior requirement "Virtual network create request and output".

#### Scenario: T1 Full virtual network lifecycle
- **WHEN** the CLI runs `network vnet create` with two address prefixes, two DNS servers, a tag, a flow timeout, and the subnets `web` and `data`
- **THEN** the output has the given name, location, tag, address prefixes, DNS servers and flow timeout, and its state is `Succeeded`
- **AND** subnet `web` has its prefix, the network security group, the delegation `Microsoft.Sql/managedInstances`, and no default outbound access
- **AND** subnet `data` has its prefix and the service endpoint `Microsoft.Storage`
- **WHEN** the CLI runs `network vnet show`
- **THEN** the output has the same values
- **WHEN** the CLI runs `network vnet list` for the resource group
- **THEN** the list has exactly this virtual network, with the same values
- **WHEN** the CLI runs `network vnet list` for the subscription
- **THEN** the list contains this virtual network
- **AND** the request URI has no `resourceGroups` segment
- **WHEN** the CLI runs `network vnet delete`
- **THEN** the command writes no output
- **WHEN** the CLI runs `network vnet list` for the resource group after the delete
- **THEN** the list is empty
- **WHEN** PowerShell runs `New-AzVirtualNetwork`, `Get-AzVirtualNetwork` and `Remove-AzVirtualNetwork` with the same values
- **THEN** each command sends the same request body and has the same result as the CLI

### Requirement: Virtual network address space defaults

The scenario tests SHALL verify the behavior requirement "Virtual network address space defaults".

#### Scenario: T2 Defaults, and encryption without a policy
- **WHEN** the CLI runs `network vnet create` with only a name and one named subnet with its prefix
- **THEN** the location is the location of the resource group
- **AND** the address space is `10.0.0.0/16`
- **AND** the output has one subnet with the given name
- **AND** the private endpoint policy of the virtual network is `Disabled`
- **AND** the request body has no private endpoint policy and no encryption
- **WHEN** the CLI runs `network vnet create` with encryption and no encryption policy
- **THEN** the command fails with status 400 and the code `MustSpecifyBothEncryptionIntentAndEnforcementPolicy`
- **WHEN** PowerShell runs `New-AzVirtualNetwork` with the same values and a location
- **THEN** each command sends the same request body and has the same result as the CLI

### Requirement: Subnets from names and prefixes

The scenario tests SHALL verify the behavior requirement "Subnets from names and prefixes".

#### Scenario: T3 Real cmdlets with subnet name lists and the encryption switch
- **WHEN** the real `New-AzVirtualNetwork` cmdlet runs with subnet hashtables
- **THEN** the output has all the given values
- **WHEN** the real `Get-AzVirtualNetwork` cmdlet runs with and without a name
- **THEN** each output is the same one virtual network
- **WHEN** the real `New-AzVirtualNetwork` cmdlet runs with `-SubnetNames`, `-SubnetAddressPrefixes`, `-EnableEncryption` and the policy `AllowUnencrypted`
- **THEN** each subnet has the prefix at the same position
- **AND** encryption is on with the policy `AllowUnencrypted`
- **WHEN** the real `Remove-AzVirtualNetwork` cmdlet runs with `-Force -PassThru`
- **THEN** the only output is true
- **WHEN** the real `Get-AzVirtualNetwork` cmdlet lists the resource group after both removes
- **THEN** there is no output

### Requirement: DDoS protection plan by name or ID

The scenario tests SHALL verify the behavior requirement "DDoS protection plan by name or ID".

#### Scenario: T4 Edge zone, DDoS plan and IPAM pool on the fake backend
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` runs with an edge zone and a DDoS protection plan
- **THEN** the request body has the edge zone name with the type `EdgeZone`
- **AND** the request body has DDoS protection on and the full ID of the plan
- **AND** the output has the edge zone name
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` runs with an IPAM pool ID and no address prefix
- **THEN** the request body has one IPAM allocation with that pool ID
- **AND** the request body does not contain `10.0.0.0/16`

### Requirement: Optional virtual network values

The scenario tests SHALL verify the behavior requirement "Optional virtual network values".

#### Scenario: T5 Optional values on the fake backend
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` runs with a BGP community, the encryption policy `DropUnencrypted`, the private endpoint policy `Basic`, a summarized gateway prefix, and a subnet with two prefixes
- **THEN** the output has each given value
- **AND** the subnet has both prefixes in the given order
- **AND** both surfaces send the same request body
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` runs with a subnet name and no subnet prefix
- **THEN** the request body has the subnet name and no address prefix for the subnet

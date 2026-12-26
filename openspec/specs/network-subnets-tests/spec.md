# network-subnets-tests Specification

## Purpose
Defines the scenario tests that verify the subnet commands of the Network extension in the CLI and PowerShell.

## Requirements

### Requirement: Subnet create replaces one subnet and returns it

The scenario tests SHALL verify the behavior requirement "Subnet create replaces one subnet and returns it".

#### Scenario: T1 Subnet lifecycle in a virtual network
- **WHEN** the CLI runs `network vnet subnet create` with a prefix, a network security group, a service endpoint, the delegation `Microsoft.Web/serverFarms` and no default outbound access
- **THEN** the output has each given value, and its state is `Succeeded`
- **AND** the private endpoint policy is `Disabled` and the private link service policy is `Enabled`
- **WHEN** the CLI runs `network vnet subnet create` with the delegation `Microsoft.Web.serverFarms`, the deprecated private link service option and default outbound access
- **THEN** the delegation is `Microsoft.Web/serverFarms`
- **AND** both network policies are `Disabled`
- **AND** default outbound access is true
- **WHEN** the CLI runs `network vnet subnet show`
- **THEN** the output has the same values as the first create
- **WHEN** the CLI runs `network vnet subnet list`
- **THEN** the list has the two subnets of the virtual network and the two new subnets
- **WHEN** the CLI runs `network vnet subnet delete` for the first subnet
- **THEN** the command writes no output
- **WHEN** the CLI runs `network vnet subnet list` after the delete
- **THEN** the first subnet is absent and the second subnet is present
- **WHEN** the CLI runs `network vnet subnet show` for the deleted subnet
- **THEN** the command fails with status 404

### Requirement: Subnet create links resources by name or ID

The scenario tests SHALL verify the behavior requirement "Subnet create links resources by name or ID".

#### Scenario: T2 Linked resources by name and by ID
- **WHEN** `network vnet subnet create` runs with the names of a network security group, a route table, a NAT gateway and a service endpoint policy
- **THEN** the request body and the output have the full IDs in the resource group of the command
- **WHEN** `network vnet subnet create` runs with full IDs in a different resource group
- **THEN** the request body and the output have the given IDs

### Requirement: Subnet create prefers IPAM allocations over address prefixes

The scenario tests SHALL verify the behavior requirement "Subnet create prefers IPAM allocations over address prefixes".

#### Scenario: T3 IPAM pool allocation
- **WHEN** `network vnet subnet create` runs with an address prefix and an IPAM allocation
- **THEN** the request body has one allocation with the pool ID and the number of addresses as text
- **AND** the request body has no address prefixes
- **AND** the output has the same allocation

### Requirement: Subnet create accepts the deprecated disable policy options

The scenario tests SHALL verify the behavior requirement "Subnet create accepts the deprecated disable policy options".

#### Scenario: T4 Each private network policy option
- **WHEN** `network vnet subnet create` runs with the deprecated private endpoint option set to false
- **THEN** both policies are `Enabled` in the request body and the output
- **WHEN** `network vnet subnet create` runs with both deprecated options set to true
- **THEN** both policies are `Disabled` in the request body and the output
- **WHEN** `network vnet subnet create` runs with the current options `NetworkSecurityGroupEnabled` and `Disabled`
- **THEN** the request body and the output have the given values

### Requirement: Subnet create sends outbound access and sharing scope only when given

The scenario tests SHALL verify the behavior requirement "Subnet create sends outbound access and sharing scope only when given".

#### Scenario: T5 Sharing scope and many prefixes
- **WHEN** `network vnet subnet create` runs with the sharing scope `Tenant` and no default outbound access
- **THEN** the request body and the output have both values
- **WHEN** `network vnet subnet create` runs with two address prefixes
- **THEN** the request body has `addressPrefixes` with both values in the given order, and no `addressPrefix`
- **AND** the output has both prefixes

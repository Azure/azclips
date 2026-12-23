# network-public-ip-addresses-tests Specification

## Purpose
Defines the scenario tests that verify the public IP address commands of the Network extension in the CLI and PowerShell.

## Requirements

### Requirement: Public IP address create request and output

The scenario tests SHALL verify the behavior requirement "Public IP address create request and output".

#### Scenario: T1 Public IP address lifecycle
- **WHEN** the CLI runs `network public-ip create` with only a name
- **THEN** the output has the location of the resource group and the state `Succeeded`
- **AND** the output is a `Standard` and `Regional` address, with static allocation, IPv4 and an idle timeout of 4 minutes
- **AND** the output has no DNS label
- **WHEN** the CLI runs `network public-ip create` with zones, a DNS label, an idle timeout and a tag
- **THEN** the output has each given value
- **WHEN** the CLI runs `network public-ip show`
- **THEN** the output has the same values as the second create
- **WHEN** the CLI runs `network public-ip list` for the resource group
- **THEN** the list has exactly the two addresses, in any order
- **WHEN** the CLI runs `network public-ip delete` for the first address
- **THEN** the command writes no output
- **WHEN** the CLI runs `network public-ip list` after the delete
- **THEN** the list has only the second address
- **WHEN** the real cmdlets `New-AzPublicIpAddress` and `Get-AzPublicIpAddress` run with the same values
- **THEN** each cmdlet sends the same request body and has the same result as the CLI
- **WHEN** the real `Remove-AzPublicIpAddress` cmdlet runs with `-Force -PassThru`
- **THEN** the only output is true

### Requirement: Public IP prefix reference

The scenario tests SHALL verify the behavior requirement "Public IP prefix reference".

#### Scenario: T2 Dependency and restricted inputs
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with the SKU `Basic` on the fake backend
- **THEN** the request body and the output have dynamic allocation
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with an edge zone
- **THEN** the request body and the output have the edge zone name and the type `EdgeZone`
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with a prefix name and an IP address
- **THEN** the request body has the full ID of the prefix and the given IP address
- **AND** the output has the full ID of the prefix
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with a DNS label and a reverse FQDN
- **THEN** the request body and the output have both values
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with a DDoS mode, a DDoS plan name and a DDoS policy name
- **THEN** the request body has the mode and the full IDs of the plan and the policy
- **AND** the output has both IDs

### Requirement: Public IP address SKU

The scenario tests SHALL verify the behavior requirement "Public IP address SKU".

#### Scenario: T3 Options that are not in the live lifecycle
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with the version `IPv6` on the fake backend
- **THEN** the request body and the output have the version `IPv6` and static allocation
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with the SKU `Standard` and the tier `Global`
- **THEN** the request body and the output have both values
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with the SKU `StandardV2`
- **THEN** the request body and the output have the SKU `StandardV2`
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with the DDoS mode `Enabled` and no plan
- **THEN** the request body and the output have the mode and no plan
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with a DNS label, a label scope and the IP tag `RoutingPreference=Internet`
- **THEN** the request body and the output have the three values

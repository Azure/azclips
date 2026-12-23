# network-network-interfaces Specification

## Purpose
Create, read, list and delete Azure network interfaces from the CLI and PowerShell, including building a network interface with one IP configuration from simple values.

## Requirements

### Requirement: Create a network interface with one IP configuration
Create SHALL send one PUT for the network interface with exactly one item in `ipConfigurations`, wait for the operation to end, and output the plain network interface. The IP configuration SHALL NOT contain `primary`. Create SHALL NOT check first whether the network interface or a referenced resource exists.

#### Scenario: Only required values
- **WHEN** `network nic create` or `New-AzNetworkInterface` runs with a name, resource group, location and subnet ID only
- **THEN** one PUT SHALL be sent whose body has `location` and one IP configuration
- **AND** that IP configuration SHALL have only the name `ipconfig1`, `privateIPAllocationMethod` `Dynamic` and `subnet` with only `id`
- **AND** the IP configuration SHALL NOT contain `primary`

#### Scenario: Long-running create
- **WHEN** Azure accepts the PUT of `network nic create` or `New-AzNetworkInterface` as a long-running operation
- **THEN** the command SHALL wait for the operation to end
- **AND** the output SHALL be the final network interface, not wrapped in another object

#### Scenario: Network interface already exists
- **WHEN** `network nic create` or `New-AzNetworkInterface` runs with the name of an existing network interface
- **THEN** the PUT SHALL be sent without an earlier GET of that network interface and without an overwrite question

#### Scenario: Referenced resource does not exist
- **WHEN** `network nic create` or `New-AzNetworkInterface` refers to a subnet, network security group or public IP address that does not exist
- **THEN** no lookup request SHALL be sent for it
- **AND** the Azure error of the PUT SHALL be shown

### Requirement: Preview or confirm a PowerShell create
`New-AzNetworkInterface` SHALL support `-WhatIf` and `-Confirm` with medium confirmation impact.

#### Scenario: WhatIf on create
- **WHEN** `New-AzNetworkInterface` runs with `-WhatIf`
- **THEN** no request SHALL be sent and there SHALL be no output object

#### Scenario: User declines the create
- **WHEN** `New-AzNetworkInterface` runs with `-Confirm` and the user answers no
- **THEN** no request SHALL be sent and there SHALL be no output object

### Requirement: Resolve the subnet from an ID or a name
Create SHALL send the subnet as `subnet.id` in the IP configuration. A value that starts with `/` SHALL be sent unchanged. Any other value is a name, and SHALL be combined with the virtual network name and the subscription and resource group of the command.

#### Scenario: Subnet ID
- **WHEN** `network nic create` runs with a subnet ID in `--subnet`, or `New-AzNetworkInterface` with one in `-SubnetId`
- **THEN** `subnet.id` SHALL be that ID without a change, also when it is in another resource group

#### Scenario: Subnet ID with a virtual network name
- **WHEN** `network nic create` runs with a subnet ID in `--subnet` and also `--vnet-name`
- **THEN** `subnet.id` SHALL be the given ID and `--vnet-name` SHALL be ignored

#### Scenario: Subnet name with a virtual network name
- **WHEN** `network nic create` runs with `--subnet web --vnet-name vnet1`
- **THEN** `subnet.id` SHALL be `/subscriptions/{sub}/resourceGroups/{group}/providers/Microsoft.Network/virtualNetworks/vnet1/subnets/web` with the subscription and resource group of the command

#### Scenario: Subnet name without a virtual network name
- **WHEN** `network nic create` runs with a subnet name and no `--vnet-name`, or `New-AzNetworkInterface` runs with a subnet name in `-SubnetId`
- **THEN** the command SHALL fail with an invalid-input error that asks for a subnet ID or for the name of the virtual network, and names no option
- **AND** no request SHALL be sent

### Requirement: Resolve the network security group from an ID or a name
Create SHALL send a given network security group as `networkSecurityGroup` on the network interface with only `id`. A value that starts with `/` SHALL be sent unchanged. Any other value is a name in the subscription and resource group of the command.

#### Scenario: Network security group ID
- **WHEN** `network nic create` runs with an ID in `--network-security-group`, or `New-AzNetworkInterface` with one in `-NetworkSecurityGroupId`
- **THEN** `networkSecurityGroup` SHALL contain only `id` with that ID

#### Scenario: Network security group name
- **WHEN** `network nic create` runs with `--network-security-group nsg1`, or `New-AzNetworkInterface` with `-NetworkSecurityGroupId nsg1`
- **THEN** `networkSecurityGroup.id` SHALL be `/subscriptions/{sub}/resourceGroups/{group}/providers/Microsoft.Network/networkSecurityGroups/nsg1`

#### Scenario: No network security group
- **WHEN** `network nic create` or `New-AzNetworkInterface` runs without a network security group
- **THEN** the body SHALL NOT contain `networkSecurityGroup`

### Requirement: Resolve the public IP address from an ID or a name
Create SHALL send a given public IP address as `publicIPAddress` in the IP configuration with only `id`. A value that starts with `/` SHALL be sent unchanged. Any other value is a name in the subscription and resource group of the command.

#### Scenario: Public IP address ID
- **WHEN** `network nic create` runs with an ID in `--public-ip-address`, or `New-AzNetworkInterface` with one in `-PublicIpAddressId`
- **THEN** `publicIPAddress` SHALL contain only `id` with that ID

#### Scenario: Public IP address name
- **WHEN** `network nic create` runs with `--public-ip-address pip1`, or `New-AzNetworkInterface` with `-PublicIpAddressId pip1`
- **THEN** `publicIPAddress.id` SHALL be `/subscriptions/{sub}/resourceGroups/{group}/providers/Microsoft.Network/publicIPAddresses/pip1`

#### Scenario: No public IP address
- **WHEN** `network nic create` or `New-AzNetworkInterface` runs without a public IP address
- **THEN** the IP configuration SHALL NOT contain `publicIPAddress`
- **AND** no public IP address SHALL be created

### Requirement: Select the private IP allocation method
Create SHALL use static allocation when a private IP address is given, and dynamic allocation when it is not.

#### Scenario: Private IP address given
- **WHEN** `network nic create` runs with `--private-ip-address 10.0.0.10`, or `New-AzNetworkInterface` with `-PrivateIpAddress 10.0.0.10`
- **THEN** the IP configuration SHALL have `privateIPAddress` `10.0.0.10` and `privateIPAllocationMethod` `Static`

#### Scenario: No private IP address
- **WHEN** `network nic create` or `New-AzNetworkInterface` runs without a private IP address
- **THEN** `privateIPAllocationMethod` SHALL be `Dynamic`
- **AND** the IP configuration SHALL NOT contain `privateIPAddress`

### Requirement: Set the private IP version from the CLI
`network nic create` SHALL accept `IPv4` or `IPv6` in `--private-ip-address-version` and send it as `privateIPAddressVersion` in the IP configuration only when it is given.

#### Scenario: Private IP version given
- **WHEN** `network nic create` runs with `--private-ip-address-version IPv6`
- **THEN** the IP configuration SHALL have `privateIPAddressVersion` `IPv6`

#### Scenario: Private IP version not given
- **WHEN** `network nic create` runs without `--private-ip-address-version`, or `New-AzNetworkInterface` runs
- **THEN** the IP configuration SHALL NOT contain `privateIPAddressVersion`

### Requirement: Name the IP configuration from PowerShell
`New-AzNetworkInterface` SHALL use the value of `-IpConfigurationName` as the IP configuration name. The name SHALL be `ipconfig1` when no name is given.

#### Scenario: IP configuration name given
- **WHEN** `New-AzNetworkInterface` runs with `-IpConfigurationName web-ip`
- **THEN** the IP configuration name SHALL be `web-ip`

#### Scenario: IP configuration name empty or not given
- **WHEN** `New-AzNetworkInterface` runs with an empty `-IpConfigurationName` or without it, or `network nic create` runs
- **THEN** the IP configuration name SHALL be `ipconfig1`

### Requirement: Select the network interface location
Create SHALL send a given location unchanged and without reading the resource group. When `network nic create` has no location or only spaces, it SHALL read the resource group in the subscription of the command and send its location. `New-AzNetworkInterface` SHALL require `-Location`.

#### Scenario: Location given
- **WHEN** `network nic create` runs with `--location westus2`, or `New-AzNetworkInterface` with `-Location westus2`
- **THEN** the body SHALL have `location` `westus2`
- **AND** the resource group SHALL NOT be read

#### Scenario: Location not given in the CLI
- **WHEN** `network nic create` runs without `--location` or with only spaces, and the resource group is in `eastus`
- **THEN** the resource group SHALL be read before the PUT
- **AND** the body SHALL have `location` `eastus`

#### Scenario: Resource group cannot be read
- **WHEN** `network nic create` runs without `--location` and the resource group GET fails
- **THEN** Azclips SHALL show the Azure error one time, without a change, and the CLI SHALL exit with code 1
- **AND** no PUT SHALL be sent

#### Scenario: Resource group has no location
- **WHEN** `network nic create` runs without `--location` and the resource group response has no location
- **THEN** the command SHALL fail with an invalid-input error that asks for `--location`
- **AND** no PUT SHALL be sent

#### Scenario: Other input is not valid
- **WHEN** `network nic create` runs without `--location` and with a subnet name but no `--vnet-name`
- **THEN** the invalid-input error SHALL be shown and the resource group SHALL NOT be read

### Requirement: Set accelerated networking and IP forwarding
Create SHALL send `enableAcceleratedNetworking` and `enableIPForwarding` with the given value, `true` or `false`. A value that is not given SHALL NOT be in the body.

#### Scenario: Options enabled
- **WHEN** `network nic create` runs with `--accelerated-networking --ip-forwarding`, or `New-AzNetworkInterface` with `-EnableAcceleratedNetworking -EnableIPForwarding`
- **THEN** the body SHALL have `enableAcceleratedNetworking` `true` and `enableIPForwarding` `true`

#### Scenario: Options disabled
- **WHEN** `network nic create` runs with `--accelerated-networking false --ip-forwarding false`, or `New-AzNetworkInterface` with `-EnableAcceleratedNetworking:$false -EnableIPForwarding:$false`
- **THEN** the body SHALL have both properties with the value `false`

#### Scenario: Options not given
- **WHEN** `network nic create` or `New-AzNetworkInterface` runs without these options
- **THEN** the body SHALL NOT contain `enableAcceleratedNetworking` or `enableIPForwarding`

### Requirement: Set network interface tags
Create SHALL send given tags as a map of strings in `tags`, without the spaces around keys and values and without a change to the case of keys. `network nic create` SHALL accept `KEY[=VALUE]` text in `--tags`, where the first `=` splits the key from the value. `New-AzNetworkInterface` SHALL accept a hashtable in `-Tag`.

#### Scenario: Tags from CLI text
- **WHEN** `network nic create` runs with `--tags Env=test rule=a=b`
- **THEN** `tags` SHALL be `{"Env":"test","rule":"a=b"}`

#### Scenario: Tags from a PowerShell hashtable
- **WHEN** `New-AzNetworkInterface` runs with `-Tag @{ Env = 'test'; rule = 'a=b' }`
- **THEN** `tags` SHALL contain `Env` with `test` and `rule` with `a=b`

#### Scenario: Key without a value
- **WHEN** `network nic create` runs with `--tags reviewed`, or `New-AzNetworkInterface` with `-Tag @{ reviewed = '' }`
- **THEN** `tags` SHALL be `{"reviewed":""}`

#### Scenario: Repeated key in the CLI
- **WHEN** `network nic create` runs with `--tags env=dev env=test`
- **THEN** `tags` SHALL be `{"env":"test"}`

#### Scenario: Empty key
- **WHEN** `network nic create` runs with `--tags =dev`, or `New-AzNetworkInterface` with `-Tag @{ '' = 'dev' }`
- **THEN** the command SHALL fail with an invalid-input error that contains the given text and `KEY[=VALUE]` and names no option
- **AND** no request SHALL be sent

#### Scenario: No tags
- **WHEN** `network nic create` or `New-AzNetworkInterface` runs without tags
- **THEN** the body SHALL NOT contain `tags`

### Requirement: Set network interface DNS values
Create SHALL send given DNS servers in `dnsSettings.dnsServers` in the given order, and a given internal DNS name in `dnsSettings.internalDnsNameLabel`. Values that are not given SHALL NOT be sent.

#### Scenario: DNS servers and internal DNS name
- **WHEN** `network nic create` runs with `--dns-servers 10.0.0.4 10.0.0.5 --internal-dns-name web1`, or `New-AzNetworkInterface` with `-DnsServer 10.0.0.4,10.0.0.5 -InternalDnsNameLabel web1`
- **THEN** `dnsSettings.dnsServers` SHALL be `["10.0.0.4","10.0.0.5"]`
- **AND** `dnsSettings.internalDnsNameLabel` SHALL be `web1`

#### Scenario: One DNS value
- **WHEN** `network nic create` runs with `--internal-dns-name web1` and no DNS servers, or `New-AzNetworkInterface` with `-InternalDnsNameLabel web1` and no DNS servers
- **THEN** `dnsSettings` SHALL contain only `internalDnsNameLabel`

#### Scenario: No DNS values
- **WHEN** `network nic create` or `New-AzNetworkInterface` runs without DNS values
- **THEN** the body SHALL NOT contain `dnsSettings`

### Requirement: Create a network interface in an edge zone
Create SHALL send a given edge zone as `extendedLocation` with that name and the type `EdgeZone`.

#### Scenario: Edge zone given
- **WHEN** `network nic create` runs with `--edge-zone zone1`, or `New-AzNetworkInterface` with `-EdgeZone zone1`
- **THEN** `extendedLocation` SHALL be `{"name":"zone1","type":"EdgeZone"}`

#### Scenario: Edge zone not given
- **WHEN** `network nic create` or `New-AzNetworkInterface` runs without an edge zone
- **THEN** the body SHALL NOT contain `extendedLocation`

### Requirement: Read one network interface
Show and get SHALL send one GET for the given name and resource group and output the plain network interface. The name SHALL be used as literal text.

#### Scenario: Network interface exists
- **WHEN** `network nic show` or `Get-AzNetworkInterface_Get` runs with a name and a resource group
- **THEN** one GET SHALL be sent and the network interface SHALL be the output

#### Scenario: Network interface does not exist
- **WHEN** `network nic show` or `Get-AzNetworkInterface_Get` runs for a network interface that does not exist
- **THEN** the Azure not-found error SHALL be shown

#### Scenario: Name without a resource group
- **WHEN** `Get-AzNetworkInterface` runs with `-Name` and without `-ResourceGroupName`
- **THEN** the cmdlet SHALL fail and no request SHALL be sent

#### Scenario: Asterisk in the name
- **WHEN** `Get-AzNetworkInterface_Get` runs with `-Name 'web*'` and a resource group
- **THEN** one GET SHALL be sent for that literal name, and the cmdlet SHALL NOT list or filter network interfaces

### Requirement: Expand linked resources on read
Show and get SHALL send a given expand value as the URL-encoded `$expand` query parameter, and output all fields that Azure returns for the expanded resources.

#### Scenario: Expand value given
- **WHEN** `network nic show` runs with `--expand ipConfigurations/publicIPAddress`, or `Get-AzNetworkInterface_Get` with `-ExpandResource ipConfigurations/publicIPAddress`
- **THEN** the GET SHALL have that value, URL-encoded, in `$expand`
- **AND** the output SHALL keep all returned fields of the expanded resource

#### Scenario: Expand value not given
- **WHEN** `network nic show` or `Get-AzNetworkInterface_Get` runs without an expand value
- **THEN** the GET URL SHALL NOT contain `$expand`

### Requirement: List network interfaces by scope
List SHALL return the network interfaces of the given resource group, or of the subscription when the resource group is empty or not given. It SHALL read all pages and output all items as one list.

#### Scenario: List in a resource group
- **WHEN** `network nic list` or `Get-AzNetworkInterface_List` runs with a resource group
- **THEN** the resource group list route SHALL be used

#### Scenario: List in the subscription
- **WHEN** `network nic list` or `Get-AzNetworkInterface_List` runs with an empty resource group or without one
- **THEN** the subscription list route SHALL be used

#### Scenario: Resource group of only spaces
- **WHEN** `network nic list` or `Get-AzNetworkInterface_List` runs with a resource group of only spaces
- **THEN** Azclips SHALL send that text, URL-encoded, in the resource group URL, and SHALL NOT list the network interfaces of the subscription

#### Scenario: More than one page
- **WHEN** a response to `network nic list` or `Get-AzNetworkInterface_List` has a `nextLink`
- **THEN** the next pages SHALL be read until there is no `nextLink`
- **AND** the items of all pages SHALL be in one list, not in the `value` wrapper

#### Scenario: No network interfaces
- **WHEN** `network nic list` or `Get-AzNetworkInterface_List` finds no network interfaces
- **THEN** the output SHALL be an empty list, `[]` in the CLI, and there SHALL be no error

#### Scenario: Resource group does not exist
- **WHEN** `network nic list` or `Get-AzNetworkInterface_List` runs with a resource group that does not exist
- **THEN** the Azure error SHALL be shown
- **AND** the subscription list route SHALL NOT be used

### Requirement: Delete a network interface
Delete SHALL send one DELETE, wait for the operation to end, and write no output unless `-PassThru` is given. It SHALL NOT read the deleted network interface. `network nic delete` SHALL NOT ask for confirmation.

#### Scenario: Long-running delete
- **WHEN** Azure accepts the DELETE of `network nic delete` or `Remove-AzNetworkInterface -Force` as a long-running operation
- **THEN** the command SHALL wait for the operation to end and SHALL write no output

#### Scenario: Azure returns no content
- **WHEN** Azure returns 204 to `network nic delete` or `Remove-AzNetworkInterface -Force` because the network interface does not exist
- **THEN** the command SHALL succeed without output

#### Scenario: Network interface is in use
- **WHEN** `network nic delete` or `Remove-AzNetworkInterface -Force` runs for a network interface that is in use
- **THEN** the Azure error SHALL be shown

### Requirement: Confirm a PowerShell remove
`Remove-AzNetworkInterface` SHALL have high confirmation impact and ask before the DELETE. `-Force` SHALL stop the question. `-WhatIf` SHALL send no request, also with `-Force`. `-PassThru` SHALL write `true` after a successful delete.

#### Scenario: Confirmation question
- **WHEN** `Remove-AzNetworkInterface` runs without `-Force` and with the default confirmation preference
- **THEN** the cmdlet SHALL ask before the DELETE
- **AND** when the user answers no, no DELETE SHALL be sent and there SHALL be no output

#### Scenario: Force
- **WHEN** `Remove-AzNetworkInterface` runs with `-Force`
- **THEN** the DELETE SHALL be sent without a question

#### Scenario: WhatIf with Force
- **WHEN** `Remove-AzNetworkInterface` runs with `-WhatIf` and `-Force`
- **THEN** no request SHALL be sent and there SHALL be no output object

#### Scenario: PassThru
- **WHEN** `Remove-AzNetworkInterface` runs with `-Force -PassThru` and the delete succeeds
- **THEN** the output SHALL be `true`

#### Scenario: PassThru with a failed delete
- **WHEN** `Remove-AzNetworkInterface` runs with `-Force -PassThru` and the delete fails
- **THEN** the error SHALL be shown and `true` SHALL NOT be written

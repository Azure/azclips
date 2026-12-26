# network-virtual-networks Specification

## Purpose
Defines how Azclips creates, gets, lists and deletes Azure virtual networks from the CLI and PowerShell: request defaults, name and text conversion, inline subnets, list scope, confirmation and output.

## Requirements

### Requirement: Virtual network create request and output
Virtual network create SHALL check its input first, then send one PUT for the virtual network, wait for the operation to end, and write the plain virtual network resource. It SHALL NOT check if the virtual network exists.

#### Scenario: Create output is the plain resource
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` completes
- **THEN** the output SHALL be the virtual network itself, with no wrapper object such as `newVNet`

#### Scenario: Existing virtual network is replaced
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` runs with the name of a virtual network that exists
- **THEN** Azclips SHALL send the PUT with no existence request and no overwrite question

#### Scenario: Input error stops the command
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` gets subnet, tag or IP allocation input that this specification defines as a usage error
- **THEN** Azclips SHALL raise the usage error and send no request, including no resource group GET

#### Scenario: WhatIf on create
- **WHEN** `New-AzVirtualNetwork` runs with `-WhatIf`
- **THEN** no request SHALL be sent

#### Scenario: Confirm on create
- **WHEN** `New-AzVirtualNetwork` runs with `-Confirm` and the user answers no
- **THEN** no request SHALL be sent and no output SHALL be written

### Requirement: Virtual network create location
`network vnet create` SHALL use the location of the resource group when no location is given. `New-AzVirtualNetwork` SHALL require `-Location`.

#### Scenario: Location given
- **WHEN** `network vnet create` runs with `--location`, or `New-AzVirtualNetwork` runs with `-Location`
- **THEN** the PUT body SHALL carry that `location` unchanged
- **AND** Azclips SHALL send no resource group GET

#### Scenario: Location absent or blank on the CLI
- **WHEN** `network vnet create` runs without `--location`, or with only spaces as its value
- **THEN** Azclips SHALL send `GET /subscriptions/{sub}/resourceGroups/{rg}` in the subscription of the command
- **AND** the PUT body SHALL carry the `location` of that resource group

#### Scenario: Resource group cannot be read
- **WHEN** `network vnet create` runs without `--location` and the resource group GET fails
- **THEN** Azclips SHALL show the Azure error one time, without a change, and the CLI SHALL exit with code 1
- **AND** Azclips SHALL send no PUT

#### Scenario: Resource group answer has no location
- **WHEN** `network vnet create` runs without `--location` and the resource group answer has no location
- **THEN** Azclips SHALL raise a usage error that asks for `--location` and send no PUT

### Requirement: Virtual network address space defaults
Virtual network create SHALL send the given address prefixes and IPAM pools in `properties.addressSpace`, and SHALL use the default prefix `10.0.0.0/16` only when neither is given. An empty prefix list without a pool SHALL be the same as not given.

#### Scenario: No address prefix and no IPAM pool
- **WHEN** `network vnet create` runs without `--address-prefixes` and `--ipam-allocations`, or `New-AzVirtualNetwork` runs without `-AddressPrefix` and `-IpamPoolPrefixAllocation`
- **THEN** the PUT body SHALL carry `properties.addressSpace.addressPrefixes` = `["10.0.0.0/16"]`

#### Scenario: Address prefixes given
- **WHEN** `network vnet create` runs with `--address-prefixes`, or `New-AzVirtualNetwork` runs with `-AddressPrefix`
- **THEN** the PUT body SHALL carry exactly the given prefixes in the given order

#### Scenario: Only blank address prefixes given
- **WHEN** `network vnet create` runs with `--address-prefixes ""`, or a prefix list has only blank texts, and no IPAM pool is given
- **THEN** the PUT body SHALL carry the list as given, and SHALL NOT carry the default prefix

#### Scenario: IPAM pool ids given
- **WHEN** `network vnet create` runs with `--ipam-allocations`, or `New-AzVirtualNetwork` runs with `-IpamPoolPrefixAllocation`, and no address prefix is given
- **THEN** the PUT body SHALL carry one `properties.addressSpace.ipamPoolPrefixAllocations` item for each value, with `pool.id` set to that value
- **AND** the PUT body SHALL carry no `properties.addressSpace.addressPrefixes` field

#### Scenario: IPAM pool is not an ID
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` gets an IPAM pool, for the address space or for a subnet, that does not start with `/`
- **THEN** Azclips SHALL raise a usage error that names the value, and send no request

#### Scenario: IPAM pools and address prefixes given
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` runs with both IPAM pools and address prefixes
- **THEN** the PUT body SHALL carry both

### Requirement: Virtual network request references and tags
Virtual network create SHALL convert tags, IP allocation IDs and an edge zone name into their request body fields, and SHALL leave out each field whose input is not given.

#### Scenario: Tag tokens
- **WHEN** `network vnet create` runs with `--tags` and `KEY=VALUE` texts
- **THEN** the PUT body SHALL carry `tags` with each key and value, split at the first `=`, without the spaces around them, and with the letter case of keys unchanged
- **AND** a key without `=` SHALL have an empty value, and the last value of a repeated key SHALL win

#### Scenario: Tag hashtable
- **WHEN** `New-AzVirtualNetwork` runs with a hashtable in `-Tag`, such as `-Tag @{env='test'}`
- **THEN** the PUT body SHALL carry one `tags` entry for each hashtable entry, with the letter case of keys unchanged

#### Scenario: Tag without a key
- **WHEN** `network vnet create` runs with a tag that has an empty key, such as `--tags =x`
- **THEN** Azclips SHALL raise a usage error that contains the given text and `KEY[=VALUE]` and names no option, and send no request

#### Scenario: IP allocation ids
- **WHEN** `network vnet create` runs with `--ip-allocations`, or `New-AzVirtualNetwork` runs with `-IpAllocation`
- **THEN** the PUT body SHALL carry `properties.ipAllocations` with one `{"id": <value>}` for each value

#### Scenario: IP allocation is not an ID
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` gets an IP allocation that does not start with `/`
- **THEN** Azclips SHALL raise a usage error that contains the given value and names no option, and send no request

#### Scenario: Edge zone
- **WHEN** `network vnet create` runs with `--extended-location`, or `New-AzVirtualNetwork` runs with `-EdgeZone`
- **THEN** the PUT body SHALL carry `extendedLocation` = `{"name": <value>, "type": "EdgeZone"}`

### Requirement: DDoS protection plan by name or ID
Virtual network create SHALL accept a DDoS protection plan as a resource ID or as a name, and send it as `properties.ddosProtectionPlan.id`. It SHALL send no lookup request for the plan.

#### Scenario: Plan ID
- **WHEN** `network vnet create` runs with `--ddos-protection-plan`, or `New-AzVirtualNetwork` runs with `-DdosProtectionPlanId`, and the value starts with `/`
- **THEN** the PUT body SHALL carry the value unchanged

#### Scenario: Plan name
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` gets a plan value that does not start with `/`
- **THEN** the PUT body SHALL carry `/subscriptions/{sub}/resourceGroups/{rg}/providers/Microsoft.Network/ddosProtectionPlans/{name}` with the subscription and resource group of the virtual network

#### Scenario: No plan
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` runs without a plan
- **THEN** the PUT body SHALL carry no `ddosProtectionPlan` field

### Requirement: Virtual network encryption
Virtual network create SHALL send `properties.encryption` when the enable input or the encryption policy is given.

#### Scenario: Enable input given
- **WHEN** `network vnet create` runs with `--enable-encryption`, or `New-AzVirtualNetwork` runs with `-EnableEncryption`
- **THEN** the PUT body SHALL carry `properties.encryption.enabled` with the given value, `true` or `false`
- **AND** it SHALL carry `properties.encryption.enforcement` when `--encryption-policy` or `-EncryptionEnforcementPolicy` is also given

#### Scenario: Policy without the enable input
- **WHEN** `network vnet create` runs with `--encryption-policy` and without `--enable-encryption`, or `New-AzVirtualNetwork` runs with `-EncryptionEnforcementPolicy` and without `-EnableEncryption`
- **THEN** the PUT body SHALL carry `properties.encryption.enabled` = `false` and `properties.encryption.enforcement` with the given policy
- **AND** Azclips SHALL show no warning

### Requirement: Optional virtual network values
Virtual network create SHALL send an optional value only when it is given, and SHALL keep `false` different from "not given".

#### Scenario: Values not given
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` runs with only its required values
- **THEN** the PUT body SHALL carry no `tags`, `extendedLocation`, `dhcpOptions`, `enableDdosProtection`, `enableVmProtection`, `flowTimeoutInMinutes`, `bgpCommunities`, `encryption`, `privateEndpointVNetPolicies`, `ipAllocations`, `summarizedGatewayPrefixes` or `subnets` field

#### Scenario: Protection flags
- **WHEN** `network vnet create` runs with `--ddos-protection` or `--vm-protection`, or `New-AzVirtualNetwork` runs with `-EnableDdosProtection` or `-EnableVmProtection`
- **THEN** the PUT body SHALL carry `enableDdosProtection` or `enableVmProtection` with the given value, also when it is `false`

#### Scenario: Flow timeout
- **WHEN** `network vnet create` runs with `--flowtimeout`, or `New-AzVirtualNetwork` runs with `-FlowTimeout`
- **THEN** the PUT body SHALL carry `properties.flowTimeoutInMinutes` with the given value, also when it is `0`

#### Scenario: Flow timeout range in PowerShell
- **WHEN** `New-AzVirtualNetwork` runs with `-FlowTimeout` below 4 or above 30
- **THEN** the cmdlet SHALL reject the value and send no request

#### Scenario: Other direct values
- **WHEN** `network vnet create` runs with `--dns-servers`, `--bgp-community`, `--pe-vnet-policies` or `--sgp`, or `New-AzVirtualNetwork` runs with `-DnsServer`, `-BgpCommunity`, `-PrivateEndpointVNetPoliciesValue` or `-SummarizedGatewayPrefix`
- **THEN** the PUT body SHALL carry the values unchanged in `dhcpOptions.dnsServers`, `bgpCommunities.virtualNetworkCommunity`, `privateEndpointVNetPolicies` or `summarizedGatewayPrefixes.addressPrefixes` under `properties`

### Requirement: Inline subnets on virtual network create
Virtual network create SHALL send the given subnets in `properties.subnets` of the one virtual network PUT, with no separate subnet request. It SHALL use only the first source that is not empty, in this order: `-Subnet`, `--subnets`, then subnet names with prefixes. It SHALL ignore the other sources without an error.

#### Scenario: Subnet hashtables
- **WHEN** `New-AzVirtualNetwork` runs with hashtables such as `-Subnet @{Name='web'; AddressPrefix='10.0.0.0/24'}`
- **THEN** the PUT body SHALL carry one subnet for each hashtable

#### Scenario: Subnet objects pass through
- **WHEN** `New-AzVirtualNetwork` runs with subnet model objects in `-Subnet`, for example from `$vnet.Subnets`
- **THEN** the PUT body SHALL carry those subnets unchanged

#### Scenario: Subnet token lists
- **WHEN** `network vnet create` runs with `--subnets name=web address-prefix=10.0.0.0/24 --subnets name=db address-prefix=10.0.1.0/24`
- **THEN** the PUT body SHALL carry one subnet for each use of `--subnets`, in the given order

#### Scenario: Positional subnet names and prefixes
- **WHEN** `network vnet create` runs with `--subnet-names` and `--subnet-address-prefixes`, or `New-AzVirtualNetwork` runs with `-SubnetNames` and `-SubnetAddressPrefixes`, and no other subnet source is given
- **THEN** the PUT body SHALL carry one subnet for each name, with the prefix list at the same position

#### Scenario: More than one source
- **WHEN** `network vnet create` runs with `--subnets` and `--subnet-names`, or `New-AzVirtualNetwork` runs with `-Subnet` and `-SubnetNames`
- **THEN** the PUT body SHALL carry only the subnets from `--subnets` or `-Subnet`

#### Scenario: First prefix becomes the address prefix
- **WHEN** a subnet of `network vnet create` or `New-AzVirtualNetwork` comes from names, key and value texts or a hashtable, and has a prefix list but no single address prefix
- **THEN** the subnet SHALL carry `addressPrefix` equal to the first prefix and `addressPrefixes` equal to the full list, also when the list has one prefix

#### Scenario: No policy defaults on inline subnets
- **WHEN** an inline subnet of `network vnet create` or `New-AzVirtualNetwork` gives no private endpoint policy, private link service policy or default outbound access
- **THEN** the subnet SHALL carry none of `privateEndpointNetworkPolicies`, `privateLinkServiceNetworkPolicies` and `defaultOutboundAccess`

#### Scenario: No subnet input
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` runs with no subnet source
- **THEN** the PUT body SHALL carry no `subnets` field

### Requirement: Subnets from names and prefixes
Virtual network create SHALL match subnet prefix lists to subnet names by position and SHALL reject prefix lists that have no name.

#### Scenario: Name without a prefix list
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` gets more subnet names than prefix lists
- **THEN** each subnet without a prefix list SHALL be sent with its name and no address prefix

#### Scenario: Prefixes without names
- **WHEN** `network vnet create` runs with `--subnet-address-prefixes` and without `--subnet-names`, or `New-AzVirtualNetwork` runs with `-SubnetAddressPrefixes` and without `-SubnetNames`, and no other subnet source is given
- **THEN** Azclips SHALL raise a usage error and send no request

#### Scenario: More prefix lists than names
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` uses names and prefixes and gets more prefix lists than names
- **THEN** Azclips SHALL raise a usage error and send no request

### Requirement: Inline subnet keys and values
Virtual network create SHALL read `--subnets` items and `-Subnet` hashtables with one set of keys and rules. Key matching SHALL ignore letter case, hyphens, underscores and the spaces around a key, and SHALL accept singular and plural forms of list keys. A comma SHALL separate the values of a list key.

#### Scenario: Key forms
- **WHEN** `network vnet create` or `New-AzVirtualNetwork` gets a key as `service-endpoints`, `service_endpoints`, `ServiceEndpoint` or `ServiceEndpoints`
- **THEN** each form SHALL set the same subnet field

#### Scenario: Unknown subnet key
- **WHEN** a `--subnets` item of `network vnet create` or a `-Subnet` hashtable of `New-AzVirtualNetwork` has a key that is not supported, such as `sharing-scope`, `service-gateway` or `application-gateway-ip-configurations`
- **THEN** Azclips SHALL raise a usage error that names the key and lists only the supported keys
- **AND** Azclips SHALL send no request

#### Scenario: Both prefix keys
- **WHEN** a subnet of `network vnet create` or `New-AzVirtualNetwork` has both `address-prefix` and `address-prefixes`
- **THEN** each value SHALL be sent in its own field, with no error

#### Scenario: Subnet without a prefix
- **WHEN** a subnet of `network vnet create` or `New-AzVirtualNetwork` has no prefix key
- **THEN** the subnet SHALL carry no address prefix

#### Scenario: Missing subnet name
- **WHEN** a `--subnets` item of `network vnet create` or a `-Subnet` hashtable of `New-AzVirtualNetwork` has no `name`
- **THEN** Azclips SHALL raise a usage error that contains `name=` and send no request

#### Scenario: Word without an equals sign
- **WHEN** a `--subnets` item of `network vnet create` has a word without `=`
- **THEN** Azclips SHALL raise a usage error and send no request

#### Scenario: Repeated key
- **WHEN** a `--subnets` item of `network vnet create` has the same key two times
- **THEN** the last value SHALL be used

#### Scenario: References by name or ID
- **WHEN** a subnet of `network vnet create` or `New-AzVirtualNetwork` has `nsg` (or `network-security-group`), `route-table`, `nat-gateway` or `service-endpoint-policy`
- **THEN** the subnet SHALL carry `networkSecurityGroup.id`, `routeTable.id`, `natGateway.id` or one `serviceEndpointPolicies[].id` for each value
- **AND** a value that starts with `/` SHALL be sent unchanged, and any other value SHALL become the ID of the `Microsoft.Network` resource with that name in the subscription and resource group of the virtual network

#### Scenario: Service endpoints
- **WHEN** a subnet of `network vnet create` or `New-AzVirtualNetwork` has `service-endpoints`
- **THEN** the subnet SHALL carry one `serviceEndpoints` item for each value, with `service` set to the value

#### Scenario: Delegations
- **WHEN** a subnet of `network vnet create` or `New-AzVirtualNetwork` has `delegations`
- **THEN** the subnet SHALL carry one `delegations` item for each value, with `name` and `properties.serviceName` set to the value
- **AND** a value with no `/` and exactly three parts between dots, such as `Microsoft.Web.serverFarms`, SHALL keep that text in `name` and SHALL have `properties.serviceName` = `Microsoft.Web/serverFarms`, with `Microsoft` always as the first part

#### Scenario: Subnet IPAM pools
- **WHEN** a subnet of `network vnet create` or `New-AzVirtualNetwork` has `ipam-pool-prefix-allocations` with items `POOL_ID` or `POOL_ID|NUMBER`
- **THEN** the subnet SHALL carry one `ipamPoolPrefixAllocations` item for each value, with the pool ID and, when given, the number of IP addresses

#### Scenario: Subnet policy flags
- **WHEN** a subnet of `network vnet create` or `New-AzVirtualNetwork` has `disable-private-endpoint-network-policies` or `disable-private-link-service-network-policies`
- **THEN** `true` SHALL send `Disabled` and `false` SHALL send `Enabled` in the matching policy field

#### Scenario: Subnet flag without a valid value
- **WHEN** a subnet of `network vnet create` or `New-AzVirtualNetwork` has `default-outbound-access` or one of the two policy flags with an empty value or a value other than `true` or `false`
- **THEN** Azclips SHALL raise a usage error that names the key, and send no request

#### Scenario: Subnet default outbound access
- **WHEN** a subnet of `network vnet create` or `New-AzVirtualNetwork` has `default-outbound-access`
- **THEN** the subnet SHALL carry `defaultOutboundAccess` with the given value, also when it is `false`

### Requirement: PowerShell subnet inputs
`New-AzVirtualNetwork -Subnet` SHALL accept hashtables, subnet objects and key and value texts, and SHALL reject any other type.

#### Scenario: Array and Boolean values in a hashtable
- **WHEN** `New-AzVirtualNetwork` runs with a hashtable that has array values such as `AddressPrefixes=@('10.0.1.0/24','10.0.2.0/24')` or Boolean values such as `$false`
- **THEN** each array item SHALL become one list value, and the Boolean SHALL be read as `true` or `false`

#### Scenario: Subnet as one text
- **WHEN** `New-AzVirtualNetwork` runs with a `-Subnet` text of `key=value` words with a space or `;` between them
- **THEN** the PUT body SHALL carry one subnet with those values

#### Scenario: Wrong subnet type
- **WHEN** `New-AzVirtualNetwork` runs with a `-Subnet` value of another type, such as `42`
- **THEN** Azclips SHALL raise a usage error and send no request

### Requirement: Virtual network get
Virtual network get SHALL read one virtual network by resource group and name with one GET, and write the plain resource.

#### Scenario: Get one virtual network
- **WHEN** `network vnet show` runs with `--resource-group` and `--name`, or `Get-AzVirtualNetwork` (`Get-AzVirtualNetwork_Get`) runs with `-ResourceGroupName` and `-Name`
- **THEN** Azclips SHALL send one GET for that virtual network and write it

#### Scenario: Expand
- **WHEN** `network vnet show` runs with `--expand`, or `Get-AzVirtualNetwork_Get` runs with `-ExpandResource`
- **THEN** the GET SHALL carry the URL-encoded value in `$expand`
- **AND** without the input the URL SHALL carry no `$expand`

#### Scenario: Name without a resource group
- **WHEN** `Get-AzVirtualNetwork` runs with `-Name` and without `-ResourceGroupName`
- **THEN** the cmdlet SHALL NOT search by name and SHALL send no request

#### Scenario: Asterisk in a name
- **WHEN** `network vnet show` or `Get-AzVirtualNetwork_Get` runs with a name that contains `*`
- **THEN** Azclips SHALL send the name to Azure as text and SHALL NOT use it as a wildcard

#### Scenario: Virtual network not found
- **WHEN** Azure answers the GET of `network vnet show` or `Get-AzVirtualNetwork_Get` with an error
- **THEN** Azclips SHALL show the Azure error

### Requirement: Virtual network list scope
Virtual network list SHALL list one resource group when a resource group name is given, and the whole subscription otherwise. It SHALL read all pages and write all virtual networks as one list.

#### Scenario: Resource group given
- **WHEN** `network vnet list` runs with `--resource-group`, or `Get-AzVirtualNetwork` (`Get-AzVirtualNetwork_List`) runs with `-ResourceGroupName`
- **THEN** Azclips SHALL send `GET /subscriptions/{sub}/resourceGroups/{rg}/providers/Microsoft.Network/virtualNetworks` and write every item of every page

#### Scenario: No resource group
- **WHEN** `network vnet list` or `Get-AzVirtualNetwork_List` runs with an empty resource group name or without one
- **THEN** Azclips SHALL send `GET /subscriptions/{sub}/providers/Microsoft.Network/virtualNetworks` and write every item of every page

#### Scenario: Resource group of only spaces
- **WHEN** `network vnet list` or `Get-AzVirtualNetwork_List` runs with a resource group of only spaces
- **THEN** Azclips SHALL send that text, URL-encoded, in the resource group URL, and SHALL NOT list the virtual networks of the subscription

#### Scenario: No virtual networks
- **WHEN** the list of `network vnet list` or `Get-AzVirtualNetwork_List` has no items
- **THEN** Azclips SHALL write an empty list and no error

#### Scenario: Unknown resource group
- **WHEN** `network vnet list` or `Get-AzVirtualNetwork_List` runs with a resource group that does not exist
- **THEN** Azclips SHALL show the Azure error and SHALL NOT list the subscription

### Requirement: Virtual network delete
Virtual network delete SHALL send one DELETE, wait for the operation to end, and write no resource.

#### Scenario: Delete completes
- **WHEN** the operation of `network vnet delete` or `Remove-AzVirtualNetwork` ends with success
- **THEN** Azclips SHALL write no response body and send no GET for the deleted virtual network

#### Scenario: CLI delete does not ask
- **WHEN** `network vnet delete` runs
- **THEN** Azclips SHALL send the DELETE without a question

#### Scenario: Delete is rejected
- **WHEN** Azure rejects the DELETE of `network vnet delete` or `Remove-AzVirtualNetwork`, for example because the virtual network is in use
- **THEN** Azclips SHALL show the Azure error

### Requirement: PowerShell confirmation on virtual network remove
`Remove-AzVirtualNetwork` SHALL ask for confirmation before the DELETE unless `-Force` is given.

#### Scenario: Remove without Force
- **WHEN** `Remove-AzVirtualNetwork` runs without `-Force` at the default confirmation preference
- **THEN** the cmdlet SHALL ask before it sends the DELETE
- **AND** when the user answers no, no DELETE SHALL be sent and no output SHALL be written

#### Scenario: Remove with Force
- **WHEN** `Remove-AzVirtualNetwork` runs with `-Force` and without `-WhatIf`
- **THEN** the DELETE SHALL be sent without a question

#### Scenario: WhatIf wins over Force
- **WHEN** `Remove-AzVirtualNetwork` runs with `-WhatIf`, with or without `-Force`
- **THEN** no DELETE SHALL be sent

### Requirement: PowerShell remove PassThru
`Remove-AzVirtualNetwork` SHALL write `true` after a successful delete only when `-PassThru` is given.

#### Scenario: Remove with PassThru
- **WHEN** `Remove-AzVirtualNetwork` runs with `-PassThru` and the delete is successful
- **THEN** the cmdlet SHALL write `true`

#### Scenario: Remove without PassThru
- **WHEN** `Remove-AzVirtualNetwork` runs without `-PassThru` and the delete is successful
- **THEN** the cmdlet SHALL write nothing

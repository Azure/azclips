# network-subnets Specification

## Purpose
Defines how the Network module's CLI commands create, show, list and delete subnets of a virtual network, including how simple text options become the subnet request.

## Requirements

### Requirement: Subnet create replaces one subnet and returns it
Subnet create SHALL send one PUT to the URL of the named subnet, wait until the operation ends, and output the plain subnet. It SHALL NOT check first if the subnet exists.

#### Scenario: Create a subnet
- **WHEN** `network vnet subnet create` runs with a resource group, a virtual network name and a subnet name
- **THEN** Azclips SHALL send one PUT to `.../virtualNetworks/{vnet}/subnets/{name}`
- **AND** Azclips SHALL wait until the operation ends
- **AND** the output SHALL be the subnet, without a wrapper object

#### Scenario: Subnet already exists
- **WHEN** `network vnet subnet create` runs with the name of an existing subnet
- **THEN** the PUT SHALL replace that subnet
- **AND** Azclips SHALL send no existence check and ask no question

#### Scenario: Virtual network does not exist
- **WHEN** `network vnet subnet create` runs with a virtual network that does not exist
- **THEN** Azclips SHALL show the Azure error

#### Scenario: Optional values not given
- **WHEN** `network vnet subnet create` runs with only the required options
- **THEN** the PUT body SHALL contain only the two network policies with their default values
- **AND** it SHALL contain no other optional subnet property, not as `null` and not as an empty value

### Requirement: Subnet create links resources by name or ID
Subnet create SHALL accept a resource name or a full resource ID for the network security group, the route table and the NAT gateway. A value that starts with `/` is an ID. Any other value is a name in the subscription and resource group of the command. Azclips SHALL NOT send a lookup request.

#### Scenario: Resource names
- **WHEN** `network vnet subnet create` runs with `--network-security-group my-nsg --route-table my-rt --nat-gateway my-nat`
- **THEN** the PUT body SHALL contain `networkSecurityGroup.id`, `routeTable.id` and `natGateway.id`
- **AND** each ID SHALL be `/subscriptions/{subscription}/resourceGroups/{resource-group}/providers/Microsoft.Network/{type}/{name}`, with the type `networkSecurityGroups`, `routeTables` or `natGateways`

#### Scenario: Resource IDs
- **WHEN** `network vnet subnet create` runs with a value that starts with `/` for one of these options
- **THEN** the PUT body SHALL contain that ID without a change

#### Scenario: Linked resource does not exist
- **WHEN** `network vnet subnet create` runs with the name of a resource that does not exist
- **THEN** Azclips SHALL send the PUT and show the Azure error

### Requirement: Subnet create sends address prefixes as a list
Subnet create SHALL send the given address prefixes in `properties.addressPrefixes`, in the given order. It SHALL never send `properties.addressPrefix`.

#### Scenario: One prefix
- **WHEN** `network vnet subnet create` runs with `--address-prefixes 10.0.0.0/24`
- **THEN** the PUT body SHALL contain `properties.addressPrefixes` = `["10.0.0.0/24"]`
- **AND** the body SHALL NOT contain `addressPrefix`

#### Scenario: More than one prefix
- **WHEN** `network vnet subnet create` runs with two or more values for `--address-prefixes`
- **THEN** `properties.addressPrefixes` SHALL contain all values in the same order
- **AND** the body SHALL NOT contain `addressPrefix`

#### Scenario: No prefix
- **WHEN** `network vnet subnet create` runs without `--address-prefixes` and without `--ipam-allocations`
- **THEN** the PUT body SHALL contain neither `addressPrefix` nor `addressPrefixes`
- **AND** Azclips SHALL show the Azure error if Azure needs a prefix

### Requirement: Subnet create builds service endpoints from service names
Subnet create SHALL send one `properties.serviceEndpoints` item for each given service name, in the given order, with only `service` set.

#### Scenario: Service names
- **WHEN** `network vnet subnet create` runs with `--service-endpoints Microsoft.Storage Microsoft.Sql`
- **THEN** the PUT body SHALL contain `properties.serviceEndpoints` = `[{"service":"Microsoft.Storage"},{"service":"Microsoft.Sql"}]`

### Requirement: Subnet create applies service endpoint policies by name or ID
Subnet create SHALL send one `properties.serviceEndpointPolicies` item with an `id` for each given policy, in the given order. It SHALL accept a policy name or a full resource ID.

#### Scenario: Policy names
- **WHEN** `network vnet subnet create` runs with policy names for `--service-endpoint-policy`
- **THEN** each item SHALL contain an `id` of the type `Microsoft.Network/serviceEndpointPolicies` in the subscription and resource group of the command

#### Scenario: Policy IDs
- **WHEN** `network vnet subnet create` runs with a policy value that starts with `/`
- **THEN** the item SHALL contain that ID without a change

### Requirement: Subnet create builds delegations from service names
Subnet create SHALL send one `properties.delegations` item for each given service name, in the given order. The `name` of each item SHALL be the given text. In `serviceName`, a text without `/` that has exactly three parts between dots SHALL become `Microsoft.<second part>/<third part>`.

#### Scenario: Service names with a slash
- **WHEN** `network vnet subnet create` runs with `--delegations Microsoft.Web/serverFarms Microsoft.Sql/managedInstances`
- **THEN** the PUT body SHALL contain two delegations in the same order
- **AND** the `name` and the `properties.serviceName` of each one SHALL be the given value without a change

#### Scenario: Dotted service name
- **WHEN** `network vnet subnet create` runs with `--delegations Microsoft.Web.serverFarms`
- **THEN** `properties.serviceName` SHALL be `Microsoft.Web/serverFarms`
- **AND** `name` SHALL be `Microsoft.Web.serverFarms`

#### Scenario: Other name without a slash
- **WHEN** `network vnet subnet create` runs with a delegation that has no `/` and does not have exactly three parts between dots
- **THEN** `properties.serviceName` SHALL be the given value without a change

### Requirement: Subnet create reads IPAM pool allocations
Subnet create SHALL build `properties.ipamPoolPrefixAllocations` from the words of `--ipam-allocations`. A pool ID, as `id=<pool ID>` or as a word that starts with `/`, SHALL start a new allocation. `number-of-ip-addresses=<number>` SHALL set the optional number of an allocation, sent as text. Letter case, hyphens and underscores in keys, and spaces around keys and values, SHALL NOT matter.

#### Scenario: One allocation with a number
- **WHEN** `network vnet subnet create` runs with `--ipam-allocations id=<pool ID> number-of-ip-addresses=256`
- **THEN** the PUT body SHALL contain one allocation with `pool.id` equal to the pool ID and `numberOfIpAddresses` equal to `"256"`

#### Scenario: Pool ID without a key
- **WHEN** `network vnet subnet create` runs with `--ipam-allocations <pool ID>`, where the pool ID starts with `/`
- **THEN** the PUT body SHALL contain one allocation with that `pool.id`
- **AND** the allocation SHALL NOT contain `numberOfIpAddresses`

#### Scenario: More than one pool in one option
- **WHEN** `network vnet subnet create` runs with `--ipam-allocations id=<pool A> number-of-ip-addresses=256 id=<pool B>`
- **THEN** the PUT body SHALL contain two allocations in the same order
- **AND** only the allocation of pool A SHALL contain `numberOfIpAddresses`

#### Scenario: Option used more than one time
- **WHEN** `network vnet subnet create` runs with `--ipam-allocations id=<pool A> --ipam-allocations id=<pool B>`
- **THEN** the PUT body SHALL contain one allocation for each pool, in the same order

### Requirement: Subnet create matches IPAM numbers to pool IDs
A `number-of-ip-addresses` word in `--ipam-allocations` SHALL belong to the pool ID before it. If that pool already has a number, or there is no pool ID before it, the number SHALL belong to the next pool ID in the same use of the option. Without a next pool ID, the last number SHALL win.

#### Scenario: Number before the pool ID
- **WHEN** `network vnet subnet create` runs with `--ipam-allocations number-of-ip-addresses=256 id=<pool A> number-of-ip-addresses=128 id=<pool B>`
- **THEN** the PUT body SHALL contain the number `"256"` for pool A and `"128"` for pool B

#### Scenario: Repeated number after the last pool ID
- **WHEN** `network vnet subnet create` runs with `--ipam-allocations id=<pool A> number-of-ip-addresses=256 number-of-ip-addresses=128`
- **THEN** the PUT body SHALL contain one allocation for pool A with the number `"128"`

### Requirement: Subnet create rejects invalid IPAM allocation words
Subnet create SHALL stop with an invalid input error, and send no request, when a word of `--ipam-allocations` has an unknown key, has no `=` and does not start with `/`, has an `id` value that does not start with `/`, or when one use of the option has a number but no pool ID.

#### Scenario: Unknown key
- **WHEN** `network vnet subnet create` runs with `--ipam-allocations id=<pool ID> size=256`
- **THEN** Azclips SHALL stop with an invalid input error that names `size` and lists the supported keys
- **AND** Azclips SHALL send no request

#### Scenario: Word without an equals sign
- **WHEN** `network vnet subnet create` runs with `--ipam-allocations my-pool`
- **THEN** Azclips SHALL stop with an invalid input error
- **AND** Azclips SHALL send no request

#### Scenario: Pool name in place of an ID
- **WHEN** `network vnet subnet create` runs with `--ipam-allocations id=my-pool`
- **THEN** Azclips SHALL stop with an invalid input error that names `my-pool`
- **AND** Azclips SHALL send no request

#### Scenario: Number without a pool
- **WHEN** `network vnet subnet create` runs with `--ipam-allocations number-of-ip-addresses=256`
- **THEN** Azclips SHALL stop with an invalid input error
- **AND** Azclips SHALL send no request

### Requirement: Subnet create prefers IPAM allocations over address prefixes
When at least one IPAM allocation is given, subnet create SHALL send only the IPAM allocations and SHALL NOT send address prefixes.

#### Scenario: IPAM allocation and prefixes
- **WHEN** `network vnet subnet create` runs with both `--ipam-allocations` and `--address-prefixes`
- **THEN** the PUT body SHALL contain `properties.ipamPoolPrefixAllocations`
- **AND** the body SHALL contain neither `addressPrefix` nor `addressPrefixes`

### Requirement: Subnet create always sends network policies
Subnet create SHALL send `properties.privateEndpointNetworkPolicies` and `properties.privateLinkServiceNetworkPolicies` with the given value. When no value is given, it SHALL send `Disabled` for private endpoints and `Enabled` for private link services. Inline subnets of virtual network create do not get these defaults.

#### Scenario: Policy values given
- **WHEN** `network vnet subnet create` runs with `--private-endpoint-network-policies RouteTableEnabled --private-link-service-network-policies Disabled`
- **THEN** the PUT body SHALL contain those two values

#### Scenario: Policy values not given
- **WHEN** `network vnet subnet create` runs without a policy option
- **THEN** the PUT body SHALL contain `privateEndpointNetworkPolicies` = `Disabled` and `privateLinkServiceNetworkPolicies` = `Enabled`

### Requirement: Subnet create accepts the deprecated disable policy options
Subnet create SHALL convert `--disable-private-endpoint-network-policies` and `--disable-private-link-service-network-policies` to the matching policy property: `true` to `Disabled` and `false` to `Enabled`. It SHALL show a warning that names the replacement option. The disable option SHALL win over the replacement option.

#### Scenario: Disable option is true
- **WHEN** `network vnet subnet create` runs with one of the disable options as `true` or without a value
- **THEN** the PUT body SHALL contain `Disabled` for the matching policy

#### Scenario: Disable option is false
- **WHEN** `network vnet subnet create` runs with one of the disable options as `false`
- **THEN** the PUT body SHALL contain `Enabled` for the matching policy

#### Scenario: Deprecation warning
- **WHEN** `network vnet subnet create` runs with `--disable-private-endpoint-network-policies` or `--disable-private-link-service-network-policies`, as `true` or `false`
- **THEN** Azclips SHALL show a warning to use `--private-endpoint-network-policies` or `--private-link-service-network-policies`
- **AND** the warning SHALL NOT be part of the command output

#### Scenario: Old and new option together
- **WHEN** `network vnet subnet create` runs with `--disable-private-endpoint-network-policies true --private-endpoint-network-policies Enabled`
- **THEN** the PUT body SHALL contain `privateEndpointNetworkPolicies` = `Disabled`

### Requirement: Subnet create sends outbound access and sharing scope only when given
Subnet create SHALL send `properties.defaultOutboundAccess` and `properties.sharingScope` with the given value. When a value is not given, it SHALL NOT send the property. It SHALL NOT check if the two values are valid together.

#### Scenario: Values given
- **WHEN** `network vnet subnet create` runs with `--default-outbound-access false --sharing-scope Tenant`
- **THEN** the PUT body SHALL contain `defaultOutboundAccess` = `false` and `sharingScope` = `Tenant`

#### Scenario: Default outbound access not given
- **WHEN** `network vnet subnet create` runs without `--default-outbound-access`
- **THEN** the PUT body SHALL NOT contain `defaultOutboundAccess`

### Requirement: Subnet commands accept the released option aliases
The subnet commands SHALL accept each released alias with the same result as the full option name.

#### Scenario: Common aliases
- **WHEN** `network vnet subnet create`, `network vnet subnet show` or `network vnet subnet delete` runs with `-g` and `-n`
- **THEN** the result SHALL be the same as with `--resource-group` and `--name`

#### Scenario: List alias
- **WHEN** `network vnet subnet list` runs with `-g`
- **THEN** the result SHALL be the same as with `--resource-group`

#### Scenario: Create aliases
- **WHEN** `network vnet subnet create` runs with an alias from this list
- **THEN** the result SHALL be the same as with the full name:
  - `--nsg` for `--network-security-group`
  - `--endpoints` for `--service-endpoints`
  - `--service-endpoint-policies` or `--policies` for `--service-endpoint-policy`
  - `--delegated-services` for `--delegations`
  - `--ipam-pool-prefix-allocations` for `--ipam-allocations`
  - `--ple-network-policies` for `--private-endpoint-network-policies`
  - `--pls-network-policies` for `--private-link-service-network-policies`
  - `--default-outbound` for `--default-outbound-access`

### Requirement: Show one subnet
Subnet show SHALL send one GET for the named subnet and output the plain subnet.

#### Scenario: Show a subnet
- **WHEN** `network vnet subnet show` runs with a resource group, a virtual network name and a subnet name
- **THEN** Azclips SHALL send one GET without `$expand`
- **AND** the output SHALL be the subnet

#### Scenario: Show with expand
- **WHEN** `network vnet subnet show` runs with `--expand <value>`
- **THEN** the GET SHALL contain `$expand` with the URL-encoded value
- **AND** the output SHALL keep all fields that Azure returns for the expanded resource

#### Scenario: Subnet not found
- **WHEN** `network vnet subnet show` runs with a subnet that does not exist
- **THEN** Azclips SHALL show the Azure error

### Requirement: List the subnets of a virtual network
Subnet list SHALL read all pages of the subnets of the named virtual network and output them as one list.

#### Scenario: More than one page
- **WHEN** `network vnet subnet list` runs and Azure returns more than one page
- **THEN** the output SHALL be one list with the subnets of all pages, without the `value` wrapper

#### Scenario: No subnets
- **WHEN** `network vnet subnet list` runs for a virtual network without subnets
- **THEN** the output SHALL be an empty list and no error SHALL occur

#### Scenario: Virtual network not found
- **WHEN** `network vnet subnet list` runs with a virtual network that does not exist
- **THEN** Azclips SHALL show the Azure error

### Requirement: Delete one subnet
Subnet delete SHALL send one DELETE for the named subnet without a question, wait until the operation ends, and write no output.

#### Scenario: Delete a subnet
- **WHEN** `network vnet subnet delete` runs with a resource group, a virtual network name and a subnet name
- **THEN** Azclips SHALL send one DELETE without a question and wait until the operation ends
- **AND** Azclips SHALL write no output and send no GET for the deleted subnet

#### Scenario: Subnet does not exist
- **WHEN** `network vnet subnet delete` runs and Azure answers with status 204
- **THEN** the command SHALL succeed

#### Scenario: Subnet is in use
- **WHEN** `network vnet subnet delete` runs for a subnet that is in use
- **THEN** Azclips SHALL show the Azure error

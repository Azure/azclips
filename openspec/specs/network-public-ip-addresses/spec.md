# network-public-ip-addresses Specification

## Purpose
Defines how the Azclips CLI and PowerShell commands create, show, list and delete Azure public IP addresses, including default values, input conversion, output and confirmation.

## Requirements

### Requirement: Public IP address create request and output
Public IP address create SHALL send one PUT for the public IP address, wait for the operation to end, and write the public IP address without a wrapper object. Values that the user does not give, and that have no default in this spec, SHALL NOT be in the body.

#### Scenario: Create with required values only
- **WHEN** `network public-ip create` runs with a name, a resource group and a location, or `New-AzPublicIpAddress` runs with `-Name`, `-ResourceGroupName` and `-Location`
- **THEN** the PUT body SHALL have the location, `sku.name` = `Standard`, `publicIPAllocationMethod` = `Static`, `publicIPAddressVersion` = `IPv4` and `idleTimeoutInMinutes` = `4`
- **AND** the body SHALL NOT have `tags`, `zones`, `extendedLocation`, `sku.tier`, `ipAddress`, `ipTags`, `dnsSettings`, `ddosSettings` or `publicIPPrefix`

#### Scenario: Create output
- **WHEN** the create operation of `network public-ip create` or `New-AzPublicIpAddress` succeeds
- **THEN** the output SHALL be the final public IP address itself, with no `publicIp` wrapper

#### Scenario: Create with WhatIf
- **WHEN** `New-AzPublicIpAddress` runs with `-WhatIf`
- **THEN** Azclips SHALL send no request

### Requirement: Public IP address SKU
Public IP address create SHALL send the given SKU name and tier. It SHALL send the SKU name `Standard` when no SKU is given, and no tier when no tier is given.

#### Scenario: No SKU
- **WHEN** `network public-ip create` runs without `--sku`, or `New-AzPublicIpAddress` runs without `-Sku`
- **THEN** the PUT body SHALL have `sku.name` = `Standard`

#### Scenario: SKU and tier given
- **WHEN** `network public-ip create` runs with `--sku Standard --tier Global`, or `New-AzPublicIpAddress` runs with `-Sku Standard -Tier Global`
- **THEN** the PUT body SHALL have `sku.name` = `Standard` and `sku.tier` = `Global`

### Requirement: Public IP address allocation method
Public IP address create SHALL send the given allocation method. When none is given, it SHALL send `Dynamic` for the `Basic` SKU and `Static` for every other SKU.

#### Scenario: Default for the Standard SKUs
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs without an allocation method, and the SKU is `Standard`, `StandardV2` or not given
- **THEN** the PUT body SHALL have `publicIPAllocationMethod` = `Static`

#### Scenario: Default for the Basic SKU
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs without an allocation method, and the SKU is `Basic`
- **THEN** the PUT body SHALL have `publicIPAllocationMethod` = `Dynamic`

#### Scenario: Allocation method given
- **WHEN** `network public-ip create` runs with `--sku Basic --allocation-method Static`, or `New-AzPublicIpAddress` runs with `-Sku Basic -AllocationMethod Static`
- **THEN** the PUT body SHALL have `publicIPAllocationMethod` = `Static`

### Requirement: Public IP address version
Public IP address create SHALL send the given IP version, and `IPv4` when none is given.

#### Scenario: No version
- **WHEN** `network public-ip create` runs without `--version`, or `New-AzPublicIpAddress` runs without `-IpAddressVersion`
- **THEN** the PUT body SHALL have `publicIPAddressVersion` = `IPv4`

#### Scenario: Version given
- **WHEN** `network public-ip create` runs with `--version IPv6`, or `New-AzPublicIpAddress` runs with `-IpAddressVersion IPv6`
- **THEN** the PUT body SHALL have `publicIPAddressVersion` = `IPv6`

### Requirement: Public IP address idle timeout
Public IP address create SHALL send the given idle timeout in minutes, and `4` when the timeout is not given or is `0`.

#### Scenario: No idle timeout
- **WHEN** `network public-ip create` runs without `--idle-timeout` or with `--idle-timeout 0`, or `New-AzPublicIpAddress` runs without `-IdleTimeoutInMinutes`
- **THEN** the PUT body SHALL have `idleTimeoutInMinutes` = `4`

#### Scenario: Idle timeout given
- **WHEN** `network public-ip create` runs with `--idle-timeout 10`, or `New-AzPublicIpAddress` runs with `-IdleTimeoutInMinutes 10`
- **THEN** the PUT body SHALL have `idleTimeoutInMinutes` = `10`

#### Scenario: PowerShell range
- **WHEN** `New-AzPublicIpAddress` runs with an `-IdleTimeoutInMinutes` value below 4 or above 30
- **THEN** PowerShell SHALL reject the value and Azclips SHALL send no request

### Requirement: Public IP address location
Public IP address create SHALL send the given location. When the CLI command has no location, it SHALL send the location of the resource group. The PowerShell command SHALL require a location.

#### Scenario: Location given
- **WHEN** `network public-ip create` runs with `--location`, or `New-AzPublicIpAddress` runs with `-Location`
- **THEN** the PUT body SHALL have that location without a change
- **AND** Azclips SHALL send no resource group GET

#### Scenario: CLI without a location
- **WHEN** `network public-ip create` runs without `--location`, or with only spaces as the location
- **THEN** Azclips SHALL send a GET for the resource group in the subscription of the command
- **AND** the PUT body SHALL have the location of that resource group

#### Scenario: Location cannot be found
- **WHEN** `network public-ip create` runs without `--location`, and the resource group GET fails
- **THEN** Azclips SHALL show the Azure error one time, without a change, and the CLI SHALL exit with code 1
- **AND** Azclips SHALL send no PUT

#### Scenario: Resource group answer has no location
- **WHEN** `network public-ip create` runs without `--location`, and the resource group answer has no location
- **THEN** Azclips SHALL raise a usage error that asks for `--location`, and send no PUT

#### Scenario: Usage error before the location lookup
- **WHEN** `network public-ip create` runs without `--location` and with a tag or an IP tag that is not valid
- **THEN** Azclips SHALL raise the usage error for that value and send no request, including no resource group GET

### Requirement: Public IP address tags
Public IP address create SHALL convert tag input into the `tags` map of the body. The CLI accepts `KEY[=VALUE]` texts. PowerShell accepts a hashtable only.

#### Scenario: Tag texts
- **WHEN** `network public-ip create` runs with `--tags env=test Owner=a=b`
- **THEN** the PUT body SHALL have `tags` = `{"env":"test","Owner":"a=b"}`, with the case of each key unchanged

#### Scenario: Tag hashtable
- **WHEN** `New-AzPublicIpAddress` runs with `-Tag @{env='test'; Owner='a=b'}`
- **THEN** the PUT body SHALL have `tags` = `{"env":"test","Owner":"a=b"}`, with the case of each key unchanged

#### Scenario: Tag key without a value
- **WHEN** `network public-ip create` runs with `--tags env`, or `New-AzPublicIpAddress` runs with `-Tag @{env=''}`
- **THEN** the PUT body SHALL have `tags` = `{"env":""}`

#### Scenario: Repeated tag key
- **WHEN** `network public-ip create` runs with `--tags env=a env=b`
- **THEN** the PUT body SHALL have `tags` = `{"env":"b"}`

#### Scenario: Empty tag key
- **WHEN** `network public-ip create` runs with `--tags =x`, or `New-AzPublicIpAddress` runs with `-Tag @{''='x'}`
- **THEN** Azclips SHALL raise a usage error whose message contains the given text and `KEY[=VALUE]` and names no option
- **AND** Azclips SHALL send no request

### Requirement: Public IP address DNS settings
Public IP address create SHALL send each given DNS value in `dnsSettings`: the domain name label, the label scope and the reverse FQDN. It SHALL NOT need a label to send the other values.

#### Scenario: All DNS values
- **WHEN** `network public-ip create` runs with `--dns-name`, `--dns-name-scope` and `--reverse-fqdn`, or `New-AzPublicIpAddress` runs with `-DomainNameLabel`, `-DomainNameLabelScope` and `-ReverseFqdn`
- **THEN** the PUT body SHALL have those values in `dnsSettings.domainNameLabel`, `dnsSettings.domainNameLabelScope` and `dnsSettings.reverseFqdn`

#### Scenario: Reverse FQDN without a label
- **WHEN** `network public-ip create` runs with only `--reverse-fqdn`, or `New-AzPublicIpAddress` runs with only `-ReverseFqdn`, of the DNS values
- **THEN** the PUT body SHALL have `dnsSettings` with only `reverseFqdn`

#### Scenario: No DNS value
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs without a DNS value
- **THEN** the PUT body SHALL NOT have `dnsSettings`

### Requirement: Public IP address zones
Public IP address create SHALL send the given availability zones in the given order, and no `zones` when none is given.

#### Scenario: Zones given
- **WHEN** `network public-ip create` runs with `--zone 1 2 3`, or `New-AzPublicIpAddress` runs with `-Zone 1,2,3`
- **THEN** the PUT body SHALL have `zones` = `["1","2","3"]`

#### Scenario: No zone
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs without a zone
- **THEN** the PUT body SHALL NOT have `zones`

### Requirement: Public IP address edge zone
Public IP address create SHALL send a given edge zone name as an extended location of the type `EdgeZone`.

#### Scenario: Edge zone given
- **WHEN** `network public-ip create` runs with `--edge-zone <edgeZone>`, or `New-AzPublicIpAddress` runs with `-EdgeZone <edgeZone>`
- **THEN** the PUT body SHALL have `extendedLocation` = `{"name":"<edgeZone>","type":"EdgeZone"}`

#### Scenario: No edge zone
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs without an edge zone
- **THEN** the PUT body SHALL NOT have `extendedLocation`

### Requirement: Specific IP address on create
Public IP address create SHALL send a given IP address value without a change.

#### Scenario: IP address given
- **WHEN** `network public-ip create` runs with `--ip-address <ip>`, or `New-AzPublicIpAddress` runs with `-IpAddress <ip>`
- **THEN** the PUT body SHALL have `ipAddress` = `<ip>`

### Requirement: Public IP address IP tags
Public IP address create SHALL convert each `TYPE=VALUE` text or hashtable entry into one `ipTags` item with `ipTagType` and `tag`. The first `=` splits the type from the value.

#### Scenario: IP tag texts
- **WHEN** `network public-ip create` runs with `--ip-tags FirstPartyUsage=/NonProd RoutingPreference=Internet`
- **THEN** the PUT body SHALL have `ipTags` = `[{"ipTagType":"FirstPartyUsage","tag":"/NonProd"},{"ipTagType":"RoutingPreference","tag":"Internet"}]`

#### Scenario: IP tag hashtable
- **WHEN** `New-AzPublicIpAddress` runs with `-IpTag @{RoutingPreference='Internet'}`
- **THEN** the PUT body SHALL have `ipTags` = `[{"ipTagType":"RoutingPreference","tag":"Internet"}]`

#### Scenario: IP tag that is not valid
- **WHEN** `network public-ip create` runs with an `--ip-tags` item that has no `=`, an empty type or an empty value, or `New-AzPublicIpAddress` runs with an `-IpTag` entry that has an empty type or an empty value
- **THEN** Azclips SHALL raise a usage error whose message contains the given text and `TYPE=VALUE` and names no option
- **AND** Azclips SHALL send no request

### Requirement: Public IP prefix reference
Public IP address create SHALL send a given public IP prefix, by name or by resource ID, as `publicIPPrefix.id`. It SHALL NOT read the prefix, and SHALL NOT copy values from it.

#### Scenario: Prefix ID
- **WHEN** `network public-ip create` runs with `--public-ip-prefix <prefixId>`, or `New-AzPublicIpAddress` runs with `-PublicIpPrefix <prefixId>`, and the value starts with `/`
- **THEN** the PUT body SHALL have `publicIPPrefix.id` = `<prefixId>` without a change

#### Scenario: Prefix name
- **WHEN** `network public-ip create` runs with `--public-ip-prefix <prefixName>`, or `New-AzPublicIpAddress` runs with `-PublicIpPrefix <prefixName>`
- **THEN** the PUT body SHALL have `publicIPPrefix.id` = `/subscriptions/{sub}/resourceGroups/{rg}/providers/Microsoft.Network/publicIPPrefixes/<prefixName>`, with the subscription and resource group of the command

#### Scenario: Prefix does not change other values
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with a prefix and without a SKU or an IP version
- **THEN** Azclips SHALL send no GET for the prefix
- **AND** the PUT body SHALL have the normal defaults `Standard` and `IPv4`

### Requirement: Public IP address DDoS settings
Public IP address create SHALL send each given DDoS value in `ddosSettings`: the protection mode, the protection plan and the custom policy. It SHALL accept a name or a resource ID for the plan and the policy, and SHALL NOT need a mode to send them.

#### Scenario: Mode with a plan ID and a policy ID
- **WHEN** `network public-ip create` runs with `--protection-mode Enabled --ddos-protection-plan <planId> --ddos-custom-policy <policyId>`, or `New-AzPublicIpAddress` runs with `-DdosProtectionMode Enabled -DdosProtectionPlanId <planId> -DdosCustomPolicyId <policyId>`
- **THEN** the PUT body SHALL have `ddosSettings.protectionMode` = `Enabled`, `ddosSettings.ddosProtectionPlan.id` = `<planId>` and `ddosSettings.ddosCustomPolicy.id` = `<policyId>`

#### Scenario: Plan name and policy name
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with a plan value and a policy value that do not start with `/`
- **THEN** the PUT body SHALL have IDs of the types `Microsoft.Network/ddosProtectionPlans` and `Microsoft.Network/ddosCustomPolicies`, built from the subscription and resource group of the command and the given names

#### Scenario: Plan without a mode
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs with a plan and without a protection mode
- **THEN** the PUT body SHALL have `ddosSettings` with the plan and without `protectionMode`

#### Scenario: No DDoS value
- **WHEN** `network public-ip create` or `New-AzPublicIpAddress` runs without a DDoS value
- **THEN** the PUT body SHALL NOT have `ddosSettings`

### Requirement: Show one public IP address
Public IP address show SHALL send one GET for the given name and resource group, and write that public IP address. A given expand value SHALL be sent as the `$expand` query value.

#### Scenario: Show
- **WHEN** `network public-ip show` runs with a name and a resource group, or `Get-AzPublicIpAddress_Get` runs with `-Name` and `-ResourceGroupName`
- **THEN** Azclips SHALL send one GET, with no `$expand` in the URL, and write one public IP address

#### Scenario: Expand value given
- **WHEN** `network public-ip show` runs with `--expand <value>`, or `Get-AzPublicIpAddress_Get` runs with `-ExpandResource <value>`
- **THEN** the GET URL SHALL have `$expand` with the URL-encoded value
- **AND** the output SHALL keep every field that Azure returns for the expanded resource

#### Scenario: PowerShell name without a resource group
- **WHEN** `Get-AzPublicIpAddress` runs with `-Name` and without `-ResourceGroupName`
- **THEN** the command SHALL fail and Azclips SHALL send no request

### Requirement: Public IP address list scope
Public IP address list SHALL list one resource group when a resource group is given, and the whole subscription otherwise. It SHALL read all pages and write all items as one list.

#### Scenario: Resource group given
- **WHEN** `network public-ip list` runs with a resource group, or `Get-AzPublicIpAddress_List` runs with `-ResourceGroupName`
- **THEN** Azclips SHALL send `GET /subscriptions/{sub}/resourceGroups/{rg}/providers/Microsoft.Network/publicIPAddresses`
- **AND** the output SHALL be one list with the items of all pages

#### Scenario: No resource group
- **WHEN** `network public-ip list` or `Get-AzPublicIpAddress_List` runs without a resource group or with an empty one
- **THEN** Azclips SHALL send `GET /subscriptions/{sub}/providers/Microsoft.Network/publicIPAddresses`
- **AND** the output SHALL be one list with the items of all pages

#### Scenario: Resource group of only spaces
- **WHEN** `network public-ip list` or `Get-AzPublicIpAddress_List` runs with a resource group of only spaces
- **THEN** Azclips SHALL send that text, URL-encoded, in the resource group URL, and SHALL NOT list the public IP addresses of the subscription

#### Scenario: No items
- **WHEN** `network public-ip list` or `Get-AzPublicIpAddress_List` runs and Azure returns no items
- **THEN** the output SHALL be an empty list, with no error

#### Scenario: Unknown resource group
- **WHEN** `network public-ip list` or `Get-AzPublicIpAddress_List` runs with a resource group that does not exist
- **THEN** Azclips SHALL show the Azure error and SHALL NOT send the subscription list request

### Requirement: Public IP address output properties
PowerShell output SHALL have the values of a public IP address directly on the object. It SHALL NOT have a public property that leads back to a single public IP address. CLI JSON SHALL keep the nested Azure shape.

#### Scenario: PowerShell properties
- **WHEN** `New-AzPublicIpAddress`, `Get-AzPublicIpAddress_Get` or `Get-AzPublicIpAddress_List` writes a public IP address
- **THEN** the object SHALL have `IpAddress`, `ProvisioningState`, `IpConfigurationId`, `PrivateIPAddress` and `SubnetId` directly, with the values that Azure returns
- **AND** the object SHALL NOT show `Properties`, `IpConfiguration`, `ServicePublicIPAddress`, `LinkedPublicIPAddress` or any other single public IP address

#### Scenario: CLI JSON
- **WHEN** `network public-ip create`, `network public-ip show` or `network public-ip list` writes JSON
- **THEN** values such as `ipAddress` and `ipConfiguration` SHALL be under `properties`, as in the Azure response, and not also on the top level

### Requirement: Public IP address delete
Public IP address delete SHALL send one DELETE, wait for the operation to end, and write nothing by default. The CLI command SHALL NOT ask for confirmation.

#### Scenario: CLI delete
- **WHEN** `network public-ip delete` runs with a name and a resource group
- **THEN** Azclips SHALL send one DELETE without a question
- **AND** the output SHALL be empty, and Azclips SHALL NOT read the deleted resource again

#### Scenario: Resource does not exist
- **WHEN** `network public-ip delete` runs, or `Remove-AzPublicIpAddress` runs with `-Force`, and Azure answers the DELETE with 204
- **THEN** the command SHALL succeed

### Requirement: PowerShell confirmation and PassThru on delete
`Remove-AzPublicIpAddress` SHALL ask for confirmation by default before the DELETE. `-Force` SHALL stop the question, `-WhatIf` SHALL stop the request, and `-PassThru` SHALL write `true` after a successful delete.

#### Scenario: User says no
- **WHEN** `Remove-AzPublicIpAddress` runs without `-Force` and the user does not confirm
- **THEN** Azclips SHALL send no DELETE and write no output

#### Scenario: Force
- **WHEN** `Remove-AzPublicIpAddress` runs with `-Force`
- **THEN** Azclips SHALL send the DELETE without a question

#### Scenario: WhatIf with Force
- **WHEN** `Remove-AzPublicIpAddress` runs with `-WhatIf`, with or without `-Force`
- **THEN** Azclips SHALL send no DELETE

#### Scenario: PassThru
- **WHEN** `Remove-AzPublicIpAddress` runs with `-Force -PassThru` and the DELETE succeeds
- **THEN** the output SHALL be `true`

#### Scenario: PassThru after a failure
- **WHEN** `Remove-AzPublicIpAddress` runs with `-Force -PassThru` and the DELETE fails
- **THEN** Azclips SHALL show the Azure error and SHALL NOT write `true`

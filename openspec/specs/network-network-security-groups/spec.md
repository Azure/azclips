# network-network-security-groups Specification

## Purpose
Defines how the Network extension creates, shows, lists and deletes network security groups (NSGs) in the CLI and PowerShell, beyond the plain REST operations.

## Requirements

### Requirement: NSG location defaults to the resource group location
CLI network security group create SHALL use the resource group's location when no location is given. It SHALL read the resource group before the NSG PUT, and SHALL send no NSG PUT when that read fails or returns no location. PowerShell create SHALL require a location.

#### Scenario: Location given
- **WHEN** `network nsg create` runs with `--location`, or `New-AzNetworkSecurityGroup` runs with `-Location`
- **THEN** Azclips SHALL send no resource group read
- **AND** the NSG PUT body SHALL carry the given location without a change

#### Scenario: Location omitted or blank
- **WHEN** `network nsg create` runs without `--location`, or with a value that has only spaces
- **THEN** Azclips SHALL first send `GET /subscriptions/{sub}/resourcegroups/{rg}` in the subscription of the command
- **AND** the NSG PUT body SHALL carry `location` equal to the resource group's `location`

#### Scenario: Resource group read fails
- **WHEN** `network nsg create` runs without `--location` and the resource group read fails
- **THEN** Azclips SHALL show the Azure error one time, without a change, and the CLI SHALL exit with code 1
- **AND** Azclips SHALL send no NSG PUT

#### Scenario: Resource group has no location
- **WHEN** `network nsg create` runs without `--location` and the resource group answer has no location
- **THEN** Azclips SHALL raise an `InvalidInputException` that asks for `--location`
- **AND** Azclips SHALL send no NSG PUT

#### Scenario: PowerShell location is mandatory
- **WHEN** a caller inspects the parameters of `New-AzNetworkSecurityGroup`
- **THEN** `-Location` SHALL be mandatory

### Requirement: NSG create tags
Network security group create SHALL convert tag input into the `tags` map of the PUT body. The CLI SHALL accept `KEY=VALUE` text, and PowerShell SHALL accept a hashtable only. Create SHALL remove the spaces around keys and values. Create SHALL reject an empty tag key before it sends any request.

#### Scenario: Tag text
- **WHEN** `network nsg create` runs with `--tags` and `KEY=VALUE` text
- **THEN** the body SHALL carry `tags` with one entry for each key
- **AND** the first `=` SHALL split the key from the value, so `a=b=c` gives key `a` and value `b=c`
- **AND** upper and lower case in keys SHALL not change

#### Scenario: Bare key
- **WHEN** `network nsg create` runs with a tag text `KEY` that has no `=`
- **THEN** the body SHALL carry that key with an empty value

#### Scenario: Repeated key
- **WHEN** `network nsg create` runs with the same tag key two or more times
- **THEN** the body SHALL carry the last value of that key

#### Scenario: Empty key
- **WHEN** `network nsg create` runs with a tag that has an empty key, such as `=x`, or `New-AzNetworkSecurityGroup` runs with a hashtable that has an empty key
- **THEN** Azclips SHALL raise an `InvalidInputException` whose message contains the given text and `KEY[=VALUE]` and names no option
- **AND** Azclips SHALL send no request, including no resource group read

#### Scenario: PowerShell hashtable
- **WHEN** `New-AzNetworkSecurityGroup` runs with `-Tag @{env='test'}`
- **THEN** the body SHALL carry `tags` with each key and value of the hashtable as text
- **AND** a null value SHALL become an empty value

#### Scenario: PowerShell tag text
- **WHEN** `New-AzNetworkSecurityGroup` runs with `-Tag` and text such as `env=test`
- **THEN** PowerShell SHALL raise a parameter error
- **AND** Azclips SHALL send no request

#### Scenario: No tags
- **WHEN** `network nsg create` runs without `--tags`, or `New-AzNetworkSecurityGroup` runs without `-Tag`, or the tag input is empty
- **THEN** the body SHALL have no `tags` field

### Requirement: Create a network security group with location and tags only
Network security group create SHALL send one PUT whose body has only `location` and, when tags are given, `tags`. It SHALL wait until the operation ends and SHALL output the created NSG as the plain resource.

#### Scenario: Request body
- **WHEN** `network nsg create` or `New-AzNetworkSecurityGroup` runs
- **THEN** Azclips SHALL send one PUT to `/subscriptions/{sub}/resourceGroups/{rg}/providers/Microsoft.Network/networkSecurityGroups/{name}`
- **AND** the body SHALL have no `id` field and no `properties` field

#### Scenario: Plain output
- **WHEN** the create operation of `network nsg create` or `New-AzNetworkSecurityGroup` ends with success
- **THEN** Azclips SHALL output the final NSG without a `NewNSG` wrapper
- **AND** CLI JSON SHALL keep the nested Azure shape, and the PowerShell object SHALL have the NSG properties on the object itself

#### Scenario: NSG already exists
- **WHEN** `network nsg create` or `New-AzNetworkSecurityGroup` runs and an NSG with that name exists
- **THEN** Azclips SHALL send the same PUT without an existence check and without an overwrite question

#### Scenario: Create fails
- **WHEN** the PUT or the long-running operation of `network nsg create` or `New-AzNetworkSecurityGroup` fails
- **THEN** Azclips SHALL raise the Azure error

### Requirement: PowerShell NSG create supports ShouldProcess and pipeline input
`New-AzNetworkSecurityGroup` SHALL support `-WhatIf` and `-Confirm` with `ConfirmImpact` `Medium`, and SHALL take the name, resource group, location and tags from the pipeline by property name.

#### Scenario: WhatIf sends no request
- **WHEN** `New-AzNetworkSecurityGroup` runs with `-WhatIf`
- **THEN** Azclips SHALL send no request

#### Scenario: Confirm is declined
- **WHEN** `New-AzNetworkSecurityGroup` runs with `-Confirm` and the user says no
- **THEN** Azclips SHALL send no request

#### Scenario: Values from the pipeline
- **WHEN** an object with `Name`, `ResourceGroupName`, `Location` and `Tag` properties is piped to `New-AzNetworkSecurityGroup`
- **THEN** Azclips SHALL use these values for the create

### Requirement: Show one NSG with optional expand
Network security group show SHALL send one GET for the given name and resource group, and SHALL send the expand value only when it is given.

#### Scenario: Expand given
- **WHEN** `network nsg show` runs with `--expand`, or `Get-AzNetworkSecurityGroup` (`Get-AzNetworkSecurityGroup_Get`) runs with `-ExpandResource`
- **THEN** the GET SHALL carry the URL-encoded value in `$expand`

#### Scenario: Expand omitted
- **WHEN** `network nsg show` or `Get-AzNetworkSecurityGroup_Get` runs without an expand value
- **THEN** the GET SHALL have no `$expand`

#### Scenario: NSG not found
- **WHEN** `network nsg show` or `Get-AzNetworkSecurityGroup_Get` names an NSG that does not exist
- **THEN** Azclips SHALL raise the Azure error

#### Scenario: Asterisk in a name
- **WHEN** the name given to `network nsg show` or `Get-AzNetworkSecurityGroup_Get` contains `*`
- **THEN** Azclips SHALL send the name as text and SHALL not expand it

#### Scenario: PowerShell name without a resource group
- **WHEN** `Get-AzNetworkSecurityGroup` runs with `-Name` and without `-ResourceGroupName`
- **THEN** PowerShell SHALL raise a parameter error
- **AND** Azclips SHALL send no request

### Requirement: NSG list scope
Network security group list SHALL list one resource group when a resource group name is given, and the whole subscription otherwise. It SHALL follow `nextLink` until there are no more pages, and SHALL write all items as one list.

#### Scenario: Resource group given
- **WHEN** `network nsg list` runs with `--resource-group`, or `Get-AzNetworkSecurityGroup` (`Get-AzNetworkSecurityGroup_List`) runs with `-ResourceGroupName` and no `-Name`
- **THEN** Azclips SHALL send `GET /subscriptions/{sub}/resourceGroups/{rg}/providers/Microsoft.Network/networkSecurityGroups`
- **AND** Azclips SHALL send no subscription list request

#### Scenario: No resource group
- **WHEN** `network nsg list` or `Get-AzNetworkSecurityGroup_List` runs with an empty resource group or without one
- **THEN** Azclips SHALL send `GET /subscriptions/{sub}/providers/Microsoft.Network/networkSecurityGroups`

#### Scenario: Resource group of only spaces
- **WHEN** `network nsg list` or `Get-AzNetworkSecurityGroup_List` runs with a resource group of only spaces
- **THEN** Azclips SHALL send that text, URL-encoded, in the resource group URL, and SHALL NOT list the network security groups of the subscription

#### Scenario: Several pages
- **WHEN** an answer to `network nsg list` or `Get-AzNetworkSecurityGroup_List` has a `nextLink`
- **THEN** Azclips SHALL read every page
- **AND** Azclips SHALL write the items of all pages one time, as one list without the `value` wrapper

#### Scenario: No items
- **WHEN** `network nsg list` or `Get-AzNetworkSecurityGroup_List` finds no NSGs
- **THEN** Azclips SHALL write an empty list, which is `[]` in the CLI, and SHALL raise no error

#### Scenario: Resource group not found
- **WHEN** `network nsg list` or `Get-AzNetworkSecurityGroup_List` names a resource group that does not exist
- **THEN** Azclips SHALL raise the Azure error
- **AND** Azclips SHALL send no subscription list request

### Requirement: NSG delete writes no resource
Network security group delete SHALL send one DELETE, SHALL wait until the operation ends, and SHALL write no response body to the output.

#### Scenario: Delete succeeds
- **WHEN** `network nsg delete` or `Remove-AzNetworkSecurityGroup` sends the DELETE and the operation ends with 200, 202 or 204
- **THEN** Azclips SHALL write no response body, also when the last answer has one
- **AND** Azclips SHALL not read the deleted NSG

#### Scenario: Delete fails
- **WHEN** Azure rejects the delete from `network nsg delete` or `Remove-AzNetworkSecurityGroup`, for example because the NSG is in use
- **THEN** Azclips SHALL raise the Azure error

### Requirement: Confirm before removing a network security group in PowerShell
`Remove-AzNetworkSecurityGroup` SHALL have `ConfirmImpact` `High` and SHALL ask for confirmation before the DELETE unless `-Force` is given. `-WhatIf` SHALL prevent the DELETE in all cases. The CLI delete command SHALL NOT ask.

#### Scenario: Prompt without Force
- **WHEN** `Remove-AzNetworkSecurityGroup` runs without `-Force`
- **THEN** Azclips SHALL ask for confirmation
- **AND** Azclips SHALL send the DELETE only if the user says yes

#### Scenario: User says no
- **WHEN** the user says no to the question of `Remove-AzNetworkSecurityGroup`
- **THEN** Azclips SHALL send no DELETE and SHALL write no output, also with `-PassThru`

#### Scenario: Force skips the prompt
- **WHEN** `Remove-AzNetworkSecurityGroup` runs with `-Force`
- **THEN** Azclips SHALL send the DELETE without a question

#### Scenario: WhatIf sends no delete
- **WHEN** `Remove-AzNetworkSecurityGroup` runs with `-WhatIf`, with or without `-Force`
- **THEN** Azclips SHALL send no DELETE

#### Scenario: CLI does not ask
- **WHEN** `network nsg delete` runs
- **THEN** Azclips SHALL send the DELETE without a question

### Requirement: Write true after removal with PassThru in PowerShell
`Remove-AzNetworkSecurityGroup` SHALL write `$true` after a successful delete when `-PassThru` is given, and SHALL write nothing otherwise.

#### Scenario: PassThru after a successful delete
- **WHEN** `Remove-AzNetworkSecurityGroup -PassThru` completes the delete
- **THEN** Azclips SHALL write only `$true`

#### Scenario: No PassThru
- **WHEN** `Remove-AzNetworkSecurityGroup` completes the delete without `-PassThru`
- **THEN** Azclips SHALL write nothing

#### Scenario: PassThru after a failed delete
- **WHEN** the delete of `Remove-AzNetworkSecurityGroup -PassThru` fails
- **THEN** Azclips SHALL raise the Azure error and SHALL not write `$true`

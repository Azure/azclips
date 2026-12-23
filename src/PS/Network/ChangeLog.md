<!-- markdownlint-disable MD022 MD032 MD041 -->

<!--
    Please leave this section at the top of the change log.

    Changes for the upcoming release should go under the section titled "Upcoming Release", and should adhere to the following format:

    ## Upcoming Release
    * Overview of change #1
        - Additional information about change #1
    * Overview of change #2
        - Additional information about change #2

    ## Version X.Y.Z
    * Overview of change #1
        - Additional information about change #1
-->
## Upcoming Release
* Updated all cmdlets and all `az network` commands to use the Azure Network API version `2026-05-01`.
* Updated `az network vnet create`, `az network nic create` and `az network public-ip create`
    - `--location` is optional. The default is the location of the resource group.
* Updated `New-AzVirtualNetwork`, `New-AzNetworkSecurityGroup`, `New-AzNetworkInterface` and `New-AzPublicIpAddress`
    - `-Location` rejects a blank value before any request.
    - `-Tag` and `-IpTag` keys that contain `=` give an error. Before, the key was cut at the `=`.
* Updated `New-AzVirtualNetwork`
    - `-DdosProtectionPlanId` also accepts the name of a plan in the same resource group.
    - `-SubnetAddressPrefixes` without `-SubnetNames` gives an error.
    - `-IpamPoolPrefixAllocation` and the IPAM pools of `-Subnet` need full resource IDs. Other values give an error before any request.
* Changed the PowerShell output of the network resources
    - Some details of linked resources are no longer separate properties. Read them from the linked object, for example `Subnet.SecurityRules`. IDs and names such as `SubnetId` are still available.

## Version 0.1.3
* Removed `New-AzVirtualNetworkSubnetConfig`
    - Pass hashtables to `New-AzVirtualNetwork -Subnet` instead.
* Fixed `Get-AzPublicIpAddress` output exposing a blank `Properties` value instead of the assigned IP address.
    - Resource properties are available at the top level.
    - The attached IP configuration is flattened into `IpConfigurationId`, `PrivateIPAddress` and `SubnetId` (the last two with `-ExpandResource`); the nested `IpConfiguration` object is no longer exposed.
    - `ServicePublicIPAddress` and `LinkedPublicIPAddress` are no longer exposed.
* Updated `New-AzVirtualNetwork`, `Get-AzVirtualNetwork` and `Remove-AzVirtualNetwork`
    - `-Name` accepts the `ResourceName` alias.
    - `-Subnet` hashtables accept array values for multi-valued keys such as `AddressPrefixes`.
    - Subnets no longer send private endpoint / private link service network policies unless requested.
* Virtual network, subnet, network security group, network interface and public IP address outputs now use the TypeSpec-generated models
    - Resource properties are exposed directly on the output object (for example `$vnet.Subnets`, `$subnet.AddressPrefixes`) instead of under `.Properties`.
    - The public IP address output type is now `PublicIPAddress`.

## Version 0.1.2
* Added `New-AzVirtualNetworkSubnetConfig`.
* Added `New-AzNetworkInterface`, `Get-AzNetworkInterface` and `Remove-AzNetworkInterface`
    - `New-AzNetworkInterface` creates a network interface with a single IP configuration bound to `-SubnetId`, optionally associating a public IP address (`-PublicIpAddressId`) and a network security group (`-NetworkSecurityGroupId`).
    - `Get-AzNetworkInterface` serves both the single-interface `Get` set and the `List` set; omitting `-ResourceGroupName` lists every network interface in the subscription.
* Added `New-AzNetworkSecurityGroup`, `Get-AzNetworkSecurityGroup` and `Remove-AzNetworkSecurityGroup`
    - `Get-AzNetworkSecurityGroup` serves both the single-group `Get` set and the `List` set; omitting `-ResourceGroupName` lists every network security group in the subscription.

## Version 0.1.0
* Added `New-AzPublicIpAddress`, `Get-AzPublicIpAddress` and `Remove-AzPublicIpAddress`
    - `Get-AzPublicIpAddress` serves both the single-address `Get` set and the `List` set; omitting `-ResourceGroupName` lists every public IP address in the subscription.

## Version 0.1.0

* First preview

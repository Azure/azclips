// Generated from verified source-aware normalized-body bindings.
targetScope = 'resourceGroup'

param nic_location resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.location

param nic_tags resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.tags

param nic_properties_networkSecurityGroup resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.properties.networkSecurityGroup

param nic_properties_ipConfigurations resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.properties.ipConfigurations

param nic_properties_enableAcceleratedNetworking resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.properties.enableAcceleratedNetworking

param nic_properties_enableIPForwarding resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.properties.enableIPForwarding

param nic_name resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.name

param nsg_location resourceInput<'Microsoft.Network/networkSecurityGroups@2025-05-01'>.location

param nsg_tags resourceInput<'Microsoft.Network/networkSecurityGroups@2025-05-01'>.tags

param nsg_properties_flushConnection resourceInput<'Microsoft.Network/networkSecurityGroups@2025-05-01'>.properties.flushConnection

param nsg_properties_securityRules resourceInput<'Microsoft.Network/networkSecurityGroups@2025-05-01'>.properties.securityRules

param nsg_name resourceInput<'Microsoft.Network/networkSecurityGroups@2025-05-01'>.name

param publicIp_location resourceInput<'Microsoft.Network/publicIPAddresses@2025-05-01'>.location

param publicIp_tags resourceInput<'Microsoft.Network/publicIPAddresses@2025-05-01'>.tags

param publicIp_sku resourceInput<'Microsoft.Network/publicIPAddresses@2025-05-01'>.sku

param publicIp_properties_publicIPAllocationMethod resourceInput<'Microsoft.Network/publicIPAddresses@2025-05-01'>.properties.publicIPAllocationMethod

param publicIp_name resourceInput<'Microsoft.Network/publicIPAddresses@2025-05-01'>.name

param vm_location resourceInput<'Microsoft.Compute/virtualMachines@2025-11-01'>.location

param vm_tags resourceInput<'Microsoft.Compute/virtualMachines@2025-11-01'>.tags

param vm_properties_hardwareProfile resourceInput<'Microsoft.Compute/virtualMachines@2025-11-01'>.properties.hardwareProfile

param vm_properties_storageProfile resourceInput<'Microsoft.Compute/virtualMachines@2025-11-01'>.properties.storageProfile

@secure()
param vm_properties_osProfile resourceInput<'Microsoft.Compute/virtualMachines@2025-11-01'>.properties.osProfile

param vm_properties_networkProfile resourceInput<'Microsoft.Compute/virtualMachines@2025-11-01'>.properties.networkProfile

param vm_properties_securityProfile resourceInput<'Microsoft.Compute/virtualMachines@2025-11-01'>.properties.securityProfile

param vm_properties_diagnosticsProfile resourceInput<'Microsoft.Compute/virtualMachines@2025-11-01'>.properties.diagnosticsProfile

param vm_name resourceInput<'Microsoft.Compute/virtualMachines@2025-11-01'>.name

param vnet_properties_addressSpace resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.properties.addressSpace

param vnet_properties_subnets resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.properties.subnets

param vnet_properties_virtualNetworkPeerings resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.properties.virtualNetworkPeerings

param vnet_properties_enableDdosProtection resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.properties.enableDdosProtection

param vnet_properties_ipAllocations resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.properties.ipAllocations

param vnet_location resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.location

param vnet_tags resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.tags

param vnet_name resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.name

resource nic 'Microsoft.Network/networkInterfaces@2025-05-01' = {
name: nic_name
location: nic_location
tags: nic_tags
properties: {
networkSecurityGroup: {
...nic_properties_networkSecurityGroup
id: nsg.id
}
ipConfigurations: [
{
...nic_properties_ipConfigurations[0]
properties: {
...nic_properties_ipConfigurations[0].properties
subnet: {
...nic_properties_ipConfigurations[0].properties.subnet
id: '${vnet.id}/subnets/${vnet_properties_subnets[0].name}'
}
publicIPAddress: {
...nic_properties_ipConfigurations[0].properties.publicIPAddress
id: publicIp.id
}
}
}
]
enableAcceleratedNetworking: nic_properties_enableAcceleratedNetworking
enableIPForwarding: nic_properties_enableIPForwarding
}
}
resource nsg 'Microsoft.Network/networkSecurityGroups@2025-05-01' = {
name: nsg_name
location: nsg_location
tags: nsg_tags
properties: {
flushConnection: nsg_properties_flushConnection
securityRules: nsg_properties_securityRules
}
}
resource publicIp 'Microsoft.Network/publicIPAddresses@2025-05-01' = {
name: publicIp_name
location: publicIp_location
tags: publicIp_tags
sku: publicIp_sku
properties: {
publicIPAllocationMethod: publicIp_properties_publicIPAllocationMethod
}
}
resource vm 'Microsoft.Compute/virtualMachines@2025-11-01' = {
name: vm_name
location: vm_location
tags: vm_tags
properties: {
hardwareProfile: vm_properties_hardwareProfile
storageProfile: vm_properties_storageProfile
osProfile: vm_properties_osProfile
networkProfile: {
...vm_properties_networkProfile
networkInterfaces: [
{
...vm_properties_networkProfile.networkInterfaces[0]
id: nic.id
}
]
}
securityProfile: vm_properties_securityProfile
diagnosticsProfile: vm_properties_diagnosticsProfile
}
}
resource vnet 'Microsoft.Network/virtualNetworks@2025-05-01' = {
name: vnet_name
properties: {
addressSpace: vnet_properties_addressSpace
subnets: vnet_properties_subnets
virtualNetworkPeerings: vnet_properties_virtualNetworkPeerings
enableDdosProtection: vnet_properties_enableDdosProtection
ipAllocations: vnet_properties_ipAllocations
}
location: vnet_location
tags: vnet_tags
}

// Generated from verified source-aware normalized-body bindings.
targetScope = 'resourceGroup'

param nic_location resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.location

param nic_tags resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.tags

param nic_properties_networkSecurityGroup resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.properties.networkSecurityGroup

param nic_properties_ipConfigurations resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.properties.ipConfigurations

param nic_properties_enableAcceleratedNetworking resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.properties.enableAcceleratedNetworking

param nic_properties_enableIPForwarding resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.properties.enableIPForwarding

param nic_name resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.name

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

resource nic 'Microsoft.Network/networkInterfaces@2025-05-01' = {
name: nic_name
location: nic_location
tags: nic_tags
properties: {
networkSecurityGroup: nic_properties_networkSecurityGroup
ipConfigurations: nic_properties_ipConfigurations
enableAcceleratedNetworking: nic_properties_enableAcceleratedNetworking
enableIPForwarding: nic_properties_enableIPForwarding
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

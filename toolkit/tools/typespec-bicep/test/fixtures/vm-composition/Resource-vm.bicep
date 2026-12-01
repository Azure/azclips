// Generated from verified source-aware normalized-body bindings.
targetScope = 'resourceGroup'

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

resource vm 'Microsoft.Compute/virtualMachines@2025-11-01' = {
name: vm_name
location: vm_location
tags: vm_tags
properties: {
hardwareProfile: vm_properties_hardwareProfile
storageProfile: vm_properties_storageProfile
osProfile: vm_properties_osProfile
networkProfile: vm_properties_networkProfile
securityProfile: vm_properties_securityProfile
diagnosticsProfile: vm_properties_diagnosticsProfile
}
}

// Generated from verified source-aware normalized-body bindings.
targetScope = 'resourceGroup'

param nic_location resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.location

param nic_tags resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.tags

param nic_properties_networkSecurityGroup resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.properties.networkSecurityGroup

param nic_properties_ipConfigurations resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.properties.ipConfigurations

param nic_properties_enableAcceleratedNetworking resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.properties.enableAcceleratedNetworking

param nic_properties_enableIPForwarding resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.properties.enableIPForwarding

param nic_name resourceInput<'Microsoft.Network/networkInterfaces@2025-05-01'>.name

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

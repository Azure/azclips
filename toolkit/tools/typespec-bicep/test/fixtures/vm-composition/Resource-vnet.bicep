// Generated from verified source-aware normalized-body bindings.
targetScope = 'resourceGroup'

param vnet_properties_addressSpace resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.properties.addressSpace

param vnet_properties_subnets resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.properties.subnets

param vnet_properties_virtualNetworkPeerings resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.properties.virtualNetworkPeerings

param vnet_properties_enableDdosProtection resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.properties.enableDdosProtection

param vnet_properties_ipAllocations resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.properties.ipAllocations

param vnet_location resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.location

param vnet_tags resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.tags

param vnet_name resourceInput<'Microsoft.Network/virtualNetworks@2025-05-01'>.name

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

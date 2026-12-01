// Generated from verified source-aware normalized-body bindings.
targetScope = 'resourceGroup'

param publicIp_location resourceInput<'Microsoft.Network/publicIPAddresses@2025-05-01'>.location

param publicIp_tags resourceInput<'Microsoft.Network/publicIPAddresses@2025-05-01'>.tags

param publicIp_sku resourceInput<'Microsoft.Network/publicIPAddresses@2025-05-01'>.sku

param publicIp_properties_publicIPAllocationMethod resourceInput<'Microsoft.Network/publicIPAddresses@2025-05-01'>.properties.publicIPAllocationMethod

param publicIp_name resourceInput<'Microsoft.Network/publicIPAddresses@2025-05-01'>.name

resource publicIp 'Microsoft.Network/publicIPAddresses@2025-05-01' = {
name: publicIp_name
location: publicIp_location
tags: publicIp_tags
sku: publicIp_sku
properties: {
publicIPAllocationMethod: publicIp_properties_publicIPAllocationMethod
}
}

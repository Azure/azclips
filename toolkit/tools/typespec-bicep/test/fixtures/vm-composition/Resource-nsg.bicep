// Generated from verified source-aware normalized-body bindings.
targetScope = 'resourceGroup'

param nsg_location resourceInput<'Microsoft.Network/networkSecurityGroups@2025-05-01'>.location

param nsg_tags resourceInput<'Microsoft.Network/networkSecurityGroups@2025-05-01'>.tags

param nsg_properties_flushConnection resourceInput<'Microsoft.Network/networkSecurityGroups@2025-05-01'>.properties.flushConnection

param nsg_properties_securityRules resourceInput<'Microsoft.Network/networkSecurityGroups@2025-05-01'>.properties.securityRules

param nsg_name resourceInput<'Microsoft.Network/networkSecurityGroups@2025-05-01'>.name

resource nsg 'Microsoft.Network/networkSecurityGroups@2025-05-01' = {
name: nsg_name
location: nsg_location
tags: nsg_tags
properties: {
flushConnection: nsg_properties_flushConnection
securityRules: nsg_properties_securityRules
}
}

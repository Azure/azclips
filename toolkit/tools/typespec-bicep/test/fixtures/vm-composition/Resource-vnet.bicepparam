using './Resource-vnet.json'

param vnet_properties_addressSpace = {
  'addressPrefixes': [
    '10.0.0.0/16'
  ]
  'ipamPoolPrefixAllocations': []
}

param vnet_properties_subnets = [
  {
    'name': 'default'
    'id': null
    'properties': {
      'addressPrefix': '10.0.0.0/24'
      'addressPrefixes': [
        '10.0.0.0/24'
      ]
      'serviceEndpoints': []
      'serviceEndpointPolicies': []
      'ipAllocations': []
      'delegations': []
      'privateEndpointNetworkPolicies': 'Disabled'
      'privateLinkServiceNetworkPolicies': 'Enabled'
      'applicationGatewayIPConfigurations': []
      'ipamPoolPrefixAllocations': []
    }
  }
]

param vnet_properties_virtualNetworkPeerings = []

param vnet_properties_enableDdosProtection = false

param vnet_properties_ipAllocations = []

param vnet_location = 'australiaeast'

param vnet_tags = {
  'Owner': 'offline-poc'
}

param vnet_name = 'poc-vnet'

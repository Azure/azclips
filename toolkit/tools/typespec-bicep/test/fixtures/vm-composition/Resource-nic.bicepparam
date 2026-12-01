using './Resource-nic.json'

param nic_location = 'australiaeast'

param nic_tags = {
  'Owner': 'offline-poc'
}

param nic_properties_networkSecurityGroup = {
  'id': '/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/vm-template-poc/providers/Microsoft.Network/networkSecurityGroups/poc-vmNSG'
  'location': null
  'tags': null
  'properties': {
    'flushConnection': false
    'securityRules': []
  }
}

param nic_properties_ipConfigurations = [
  {
    'name': 'ipconfig0'
    'properties': {
      'subnet': {
        'name': null
        'id': '/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/vm-template-poc/providers/Microsoft.Network/virtualNetworks/poc-vnet/subnets/default'
        'properties': {
          'addressPrefix': ''
          'addressPrefixes': []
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
      'virtualNetworkTaps': []
      'applicationGatewayBackendAddressPools': []
      'loadBalancerBackendAddressPools': []
      'loadBalancerInboundNatRules': []
      'privateIPAllocationMethod': 'Dynamic'
      'primary': true
      'publicIPAddress': {
        'id': '/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/vm-template-poc/providers/Microsoft.Network/publicIPAddresses/poc-vmPublicIP'
      }
    }
  }
]

param nic_properties_enableAcceleratedNetworking = false

param nic_properties_enableIPForwarding = false

param nic_name = 'poc-vmVMNic'

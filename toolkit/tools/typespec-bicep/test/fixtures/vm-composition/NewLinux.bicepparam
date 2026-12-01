using './NewLinux.json'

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

param nsg_location = 'australiaeast'

param nsg_tags = {
  'Owner': 'offline-poc'
}

param nsg_properties_flushConnection = false

param nsg_properties_securityRules = [
  {
    'name': 'default-allow-ssh'
    'properties': {
      'protocol': 'Tcp'
      'sourcePortRange': '*'
      'destinationPortRange': '22'
      'sourceAddressPrefix': '*'
      'destinationAddressPrefix': '*'
      'access': 'Allow'
      'priority': 1000
      'direction': 'Inbound'
    }
  }
]

param nsg_name = 'poc-vmNSG'

param publicIp_location = 'australiaeast'

param publicIp_tags = {
  'Owner': 'offline-poc'
}

param publicIp_sku = {
  'name': 'Standard'
}

param publicIp_properties_publicIPAllocationMethod = 'Static'

param publicIp_name = 'poc-vmPublicIP'

param vm_location = 'australiaeast'

param vm_tags = {
  'Owner': 'offline-poc'
}

param vm_properties_hardwareProfile = {
  'vmSize': 'Standard_D2s_v5'
}

param vm_properties_storageProfile = {
  'osDisk': {
    'createOption': 'FromImage'
    'deleteOption': 'Delete'
    'managedDisk': {
      'storageAccountType': 'Premium_LRS'
    }
  }
  'imageReference': {
    'publisher': 'Canonical'
    'offer': '0001-com-ubuntu-server-jammy'
    'sku': '22_04-lts-gen2'
    'version': '1.0.0'
  }
}

param vm_properties_osProfile = {
  'computerName': 'poc-vm'
  'adminUsername': 'pocuser'
  'linuxConfiguration': {
    'disablePasswordAuthentication': true
    'ssh': {
      'publicKeys': [
        {
          'path': '/home/pocuser/.ssh/authorized_keys'
          'keyData': 'ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA offline-poc'
        }
      ]
    }
  }
}

param vm_properties_networkProfile = {
  'networkInterfaces': [
    {
      'id': '/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/vm-template-poc/providers/Microsoft.Network/networkInterfaces/poc-vmVMNic'
    }
  ]
}

param vm_properties_securityProfile = {
  'uefiSettings': {
    'secureBootEnabled': true
    'vTpmEnabled': true
  }
  'securityType': 'TrustedLaunch'
}

param vm_properties_diagnosticsProfile = {
  'bootDiagnostics': {
    'enabled': false
  }
}

param vm_name = 'poc-vm'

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

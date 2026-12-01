using './ExistingNic.json'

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
    'publisher': 'MicrosoftWindowsServer'
    'offer': 'WindowsServer'
    'sku': '2022-datacenter-azure-edition'
    'version': 'latest'
  }
}

param vm_properties_osProfile = {
  'computerName': 'poc-vm'
  'adminUsername': 'pocuser'
  'adminPassword': 'Synthetic-Offline-Only!42'
  'windowsConfiguration': {}
}

param vm_properties_networkProfile = {
  'networkInterfaces': [
    {
      'id': '/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/vm-template-poc/providers/Microsoft.Network/networkInterfaces/existing-nic'
      'properties': {
        'primary': true
      }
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

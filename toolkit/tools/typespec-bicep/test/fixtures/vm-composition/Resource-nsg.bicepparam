using './Resource-nsg.json'

param nsg_location = 'australiaeast'

param nsg_tags = {
  'Owner': 'offline-poc'
}

param nsg_properties_flushConnection = false

param nsg_properties_securityRules = [
  {
    'name': 'rdp'
    'properties': {
      'protocol': 'Tcp'
      'sourcePortRange': '*'
      'destinationPortRange': '3389'
      'sourceAddressPrefix': '*'
      'destinationAddressPrefix': '*'
      'access': 'Allow'
      'priority': 1000
      'direction': 'Inbound'
    }
  }
]

param nsg_name = 'poc-vmNSG'

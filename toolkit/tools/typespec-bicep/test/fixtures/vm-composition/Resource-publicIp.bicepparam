using './Resource-publicIp.json'

param publicIp_location = 'australiaeast'

param publicIp_tags = {
  'Owner': 'offline-poc'
}

param publicIp_sku = {
  'name': 'Standard'
}

param publicIp_properties_publicIPAllocationMethod = 'Static'

param publicIp_name = 'poc-vmPublicIP'

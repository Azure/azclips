---
summary: Delete a virtual network.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/vnet?view=azure-cli-preview#az-network-vnet-delete
---

Description: Delete a virtual network and its subnets. The command does not ask for confirmation, and it writes no output. Azure rejects the request while a resource, such as a network interface or a gateway, uses the virtual network.

### Delete a virtual network

```bash
az network vnet delete --name myvnet --resource-group myrg
```

### Delete using shell variables

```bash
az network vnet delete --name $vnetName --resource-group $rg --subscription-id $subId
```

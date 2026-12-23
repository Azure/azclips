---
summary: Show details for a virtual network.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/vnet?view=azure-cli-preview#az-network-vnet-show
---

Description: Show one virtual network, with its address space, subnets, and provisioning state. Use `--expand` to show the full content of linked resources instead of only their IDs.

### Show a virtual network

```bash
az network vnet show --name myvnet --resource-group myrg
```

### Show using shell variables

```bash
az network vnet show --name $vnetName --resource-group $rg --subscription-id $subId
```

### Show the IP configurations in the subnets

```bash
az network vnet show --name myvnet --resource-group myrg --expand subnets/ipConfigurations
```

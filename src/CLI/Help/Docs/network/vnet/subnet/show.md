---
summary: Show details for a subnet.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/vnet/subnet?view=azure-cli-preview#az-network-vnet-subnet-show
---

Description: Show one subnet of a virtual network, with its address prefixes, linked resources, and provisioning state. Use `--expand` to show the full content of linked resources instead of only their IDs.

### Show a subnet

```bash
az network vnet subnet show --resource-group myrg --vnet-name myvnet --name web
```

### Show the IP configurations in a subnet

```bash
az network vnet subnet show --resource-group myrg --vnet-name myvnet --name web --expand ipConfigurations
```

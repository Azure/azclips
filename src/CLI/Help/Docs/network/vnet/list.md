---
summary: List virtual networks.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/vnet?view=azure-cli-preview#az-network-vnet-list
---

Description: List the virtual networks in a resource group. When `--resource-group` is omitted, the command lists all virtual networks in the subscription.

### List the virtual networks in a resource group

```bash
az network vnet list --resource-group myrg
```

### List all virtual networks in a subscription

```bash
az network vnet list --subscription-id 00000000-0000-0000-0000-000000000000
```

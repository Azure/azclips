---
summary: List network security groups.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/nsg?view=azure-cli-preview#az-network-nsg-list
---

Description: List the network security groups in a resource group. When `--resource-group` is omitted, the command lists all network security groups in the subscription.

### List the network security groups in a resource group

```bash
az network nsg list --resource-group myrg
```

### List all network security groups in a subscription

```bash
az network nsg list --subscription-id 00000000-0000-0000-0000-000000000000
```

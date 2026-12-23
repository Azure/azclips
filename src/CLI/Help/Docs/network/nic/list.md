---
summary: List network interfaces.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/nic?view=azure-cli-preview#az-network-nic-list
---

Description: List the network interfaces in a resource group. When `--resource-group` is omitted, the command lists all network interfaces in the subscription.

### List the network interfaces in a resource group

```bash
az network nic list --resource-group myrg
```

### List all network interfaces in a subscription

```bash
az network nic list --subscription-id 00000000-0000-0000-0000-000000000000
```

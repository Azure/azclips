---
summary: List public IP addresses.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/public-ip?view=azure-cli-preview#az-network-public-ip-list
---

Description: List the public IP addresses in a resource group. When `--resource-group` is omitted, the command lists all public IP addresses in the subscription.

### List the public IP addresses in a resource group

```bash
az network public-ip list --resource-group myrg
```

### List all public IP addresses in a subscription

```bash
az network public-ip list --subscription-id 00000000-0000-0000-0000-000000000000
```

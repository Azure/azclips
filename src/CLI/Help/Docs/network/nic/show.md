---
summary: Show details for a network interface.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/nic?view=azure-cli-preview#az-network-nic-show
---

Description: Show one network interface, with its IP configurations, DNS settings, and provisioning state. Use `--expand` to show the full content of linked resources instead of only their IDs.

### Show a network interface

```bash
az network nic show --name mynic --resource-group myrg
```

### Show using shell variables

```bash
az network nic show --name $nicName --resource-group $rg --subscription-id $subId
```

### Show the public IP address of a network interface

```bash
az network nic show --name mynic --resource-group myrg --expand ipConfigurations/publicIPAddress
```

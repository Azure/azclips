---
summary: Show details for a public IP address.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/public-ip?view=azure-cli-preview#az-network-public-ip-show
---

Description: Show one public IP address, with its IP address, SKU, DNS settings, and provisioning state. Use `--expand` to show the full content of linked resources instead of only their IDs.

### Show a public IP address

```bash
az network public-ip show --name mypip --resource-group myrg
```

### Show using shell variables

```bash
az network public-ip show --name $pipName --resource-group $rg --subscription-id $subId
```

### Show the IP configuration that uses the address

```bash
az network public-ip show --name mypip --resource-group myrg --expand ipConfiguration
```

---
summary: Show details for a network security group.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/nsg?view=azure-cli-preview#az-network-nsg-show
---

Description: Show one network security group, with its security rules and provisioning state. Use `--expand` to show the full content of linked resources instead of only their IDs.

### Show a network security group

```bash
az network nsg show --name mynsg --resource-group myrg
```

### Show the network interfaces that use the group

```bash
az network nsg show --name mynsg --resource-group myrg --expand networkInterfaces
```

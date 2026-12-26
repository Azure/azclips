---
summary: Delete a subnet.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/vnet/subnet?view=azure-cli-preview#az-network-vnet-subnet-delete
---

Description: Delete a subnet from a virtual network. The command does not ask for confirmation, and it writes no output. Azure rejects the request while a resource, such as a network interface, uses the subnet.

### Delete a subnet

```bash
az network vnet subnet delete --resource-group myrg --vnet-name myvnet --name web
```

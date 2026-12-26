---
summary: Delete a network security group.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/nsg?view=azure-cli-preview#az-network-nsg-delete
---

Description: Delete a network security group and its rules. The command does not ask for confirmation, and it writes no output. Azure rejects the request while a subnet or a network interface uses the network security group.

### Delete a network security group

```bash
az network nsg delete --name mynsg --resource-group myrg
```

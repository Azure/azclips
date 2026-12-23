---
summary: Delete a network interface.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/nic?view=azure-cli-preview#az-network-nic-delete
---

Description: Delete a network interface. The command does not ask for confirmation, and it writes no output. Azure rejects the request while the network interface is attached to a virtual machine.

### Delete a network interface

```bash
az network nic delete --name mynic --resource-group myrg
```

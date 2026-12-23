---
summary: Delete a public IP address.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/public-ip?view=azure-cli-preview#az-network-public-ip-delete
---

Description: Delete a public IP address. The command does not ask for confirmation, and it writes no output. Azure rejects the request while a resource, such as a network interface or a load balancer, uses the address.

### Delete a public IP address

```bash
az network public-ip delete --name mypip --resource-group myrg
```

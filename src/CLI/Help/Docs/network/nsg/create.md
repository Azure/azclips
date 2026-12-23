---
summary: Create a network security group, or replace an existing one.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/nsg?view=azure-cli-preview#az-network-nsg-create
---

Description: Create a network security group with the default security rules of Azure. If a network security group with this name exists, the command replaces it without a question, and its custom security rules are removed.

When `--location` is omitted, the location of the resource group is used. Give tags as `KEY[=VALUE]` words. A key without a value gets an empty value.

### Create a network security group

```bash
az network nsg create --name mynsg --resource-group myrg
```

### Create a network security group with a location and tags

```bash
az network nsg create --name mynsg --resource-group myrg --location eastus --tags owner=network env=test
```

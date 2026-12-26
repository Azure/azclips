---
summary: Create a network interface, or replace an existing one.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/nic?view=azure-cli-preview#az-network-nic-create
---

Description: Create a network interface with one IP configuration in an existing subnet. If a network interface with this name exists, the command replaces it without a question, and settings that you do not give go back to their defaults.

When `--location` is omitted, the location of the resource group is used. The network interface must be in the same location as its virtual network.

Give `--subnet` as a resource ID, or as a subnet name together with `--vnet-name`. A subnet name without `--vnet-name` is an error. For `--public-ip-address` and `--network-security-group`, a value that starts with `/` is a resource ID, and any other value is the name of a resource in the same subscription and resource group.

The IP configuration has the name `ipconfig1`. Its private IP address is static when you give `--private-ip-address`. Otherwise, Azure allocates a dynamic address. Give tags as `KEY[=VALUE]` words. A key without a value gets an empty value.

### Create a network interface in a subnet

```bash
az network nic create --name mynic --resource-group myrg --vnet-name myvnet --subnet default
```

### Create a network interface from a subnet ID

```bash
az network nic create --name mynic --resource-group myrg --location eastus --subnet /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/myrg/providers/Microsoft.Network/virtualNetworks/myvnet/subnets/default
```

### Add a public IP address and a network security group

```bash
az network nic create --name mynic --resource-group myrg --vnet-name myvnet --subnet default \
  --public-ip-address mypip --network-security-group mynsg
```

### Use a static private IP address

```bash
az network nic create --name mynic --resource-group myrg --vnet-name myvnet --subnet default \
  --private-ip-address 10.0.0.10
```

### Enable accelerated networking and IP forwarding

```bash
az network nic create --name mynic --resource-group myrg --vnet-name myvnet --subnet default \
  --accelerated-networking --ip-forwarding
```

### Set DNS servers and tags

```bash
az network nic create --name mynic --resource-group myrg --vnet-name myvnet --subnet default \
  --dns-servers 10.0.0.4 10.0.0.5 --tags owner=team-a env=prod
```

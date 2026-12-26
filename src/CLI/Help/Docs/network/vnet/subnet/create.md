---
summary: Create a subnet, or replace an existing one.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/vnet/subnet?view=azure-cli-preview#az-network-vnet-subnet-create
---

Description: Create a subnet in an existing virtual network. If a subnet with this name exists, the command replaces it without a question, and settings that you do not give go back to their defaults. A subnet has no location of its own.

Give the address range with `--address-prefixes`, or take it from an IPAM pool with `--ipam-allocations`. When you give an IPAM pool, the address prefixes are ignored. The format is `id=POOL_ID [number-of-ip-addresses=NUMBER]`, and the pool must be a resource ID. Repeat the option for each pool.

For `--network-security-group`, `--route-table`, `--nat-gateway`, and `--service-endpoint-policy`, a value that starts with `/` is a resource ID, and any other value is the name of a resource in the same subscription and resource group.

When `--private-endpoint-network-policies` is omitted, it is `Disabled`. When `--private-link-service-network-policies` is omitted, it is `Enabled`. The options `--disable-private-endpoint-network-policies` and `--disable-private-link-service-network-policies` are deprecated. They give a warning, and they win over the new options.

### Create a subnet

```bash
az network vnet subnet create --resource-group myrg --vnet-name myvnet --name web --address-prefixes 10.0.1.0/24
```

### Create a subnet with a network security group and a route table

```bash
az network vnet subnet create --resource-group myrg --vnet-name myvnet --name web \
  --address-prefixes 10.0.1.0/24 --network-security-group mynsg --route-table myroutes
```

### Create a subnet with a NAT gateway and no default outbound access

```bash
az network vnet subnet create --resource-group myrg --vnet-name myvnet --name web \
  --address-prefixes 10.0.1.0/24 --nat-gateway mygateway --default-outbound-access false
```

### Add service endpoints

```bash
az network vnet subnet create --resource-group myrg --vnet-name myvnet --name data \
  --address-prefixes 10.0.2.0/24 --service-endpoints Microsoft.Storage Microsoft.Sql
```

### Create a delegated subnet

```bash
az network vnet subnet create --resource-group myrg --vnet-name myvnet --name apps \
  --address-prefixes 10.0.3.0/24 --delegations Microsoft.Web/serverFarms
```

### Apply network policies to private endpoints

```bash
az network vnet subnet create --resource-group myrg --vnet-name myvnet --name endpoints \
  --address-prefixes 10.0.4.0/24 --private-endpoint-network-policies Enabled
```

### Get 256 addresses from an IPAM pool

```bash
az network vnet subnet create --resource-group myrg --vnet-name myvnet --name web \
  --ipam-allocations id=/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/myrg/providers/Microsoft.Network/networkManagers/mymanager/ipamPools/mypool number-of-ip-addresses=256
```

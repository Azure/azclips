---
summary: Create a virtual network, or replace an existing one.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/vnet?view=azure-cli-preview#az-network-vnet-create
---

Description: Create a virtual network, with or without subnets. If a virtual network with this name exists, the command replaces it without a question. Settings that you do not give go back to their defaults, and subnets that you do not give are removed. To add one subnet to an existing virtual network, use `az network vnet subnet create`.

When `--location` is omitted, the location of the resource group is used. When both `--address-prefixes` and `--ipam-allocations` are omitted, the address space is `10.0.0.0/16`.

There are two ways to give subnets. If you use both, only `--subnets` is used.

Use `--subnets` for subnets with settings. Repeat the option for each subnet and give `KEY=VALUE` words. Only `name` is required. The other keys are `address-prefix`, `address-prefixes`, `nsg` (or `network-security-group`), `route-table`, `nat-gateway`, `default-outbound-access`, `service-endpoints`, `service-endpoint-policy`, `delegations`, `ipam-pool-prefix-allocations`, `disable-private-endpoint-network-policies`, and `disable-private-link-service-network-policies`. Put commas between the values of one key. An IPAM pool is `POOL_ID` or `"POOL_ID|NUMBER"`, where the number is the number of IP addresses. An unknown key is an error.

Use `--subnet-names` for simple subnets, and repeat `--subnet-address-prefixes` for each name, in the same order. Prefixes without subnet names, or more prefix lists than names, are an error.

For `--ddos-protection-plan` and for the network security group, route table, NAT gateway, and service endpoint policy of a subnet, a value that starts with `/` is a resource ID, and any other value is the name of a resource in the same subscription and resource group. `--ip-allocations` and IPAM pools need resource IDs. Give tags as `KEY[=VALUE]` words. A key without a value gets an empty value.

### Create a virtual network with the default address space

```bash
az network vnet create --name myvnet --resource-group myrg
```

### Create a virtual network with one subnet

```bash
az network vnet create --name myvnet --resource-group myrg --location eastus --address-prefixes 10.0.0.0/16 --subnet-names default --subnet-address-prefixes 10.0.0.0/24
```

### Create two subnets from names and prefixes

```bash
az network vnet create --name myvnet --resource-group myrg --address-prefixes 10.0.0.0/16 \
  --subnet-names web data --subnet-address-prefixes 10.0.1.0/24 --subnet-address-prefixes 10.0.2.0/24
```

### Create subnets with different settings

```bash
az network vnet create --name myvnet --resource-group myrg --address-prefixes 10.0.0.0/16 \
  --subnets name=web address-prefix=10.0.1.0/24 nsg=mynsg default-outbound-access=false \
  --subnets name=data address-prefix=10.0.2.0/24 service-endpoints=Microsoft.Storage,Microsoft.Sql
```

### Delegate a subnet to a service

```bash
az network vnet create --name myvnet --resource-group myrg --address-prefixes 10.0.0.0/16 \
  --subnets name=apps address-prefix=10.0.3.0/24 delegations=Microsoft.Web/serverFarms
```

### Set DNS servers, tags, and a flow timeout

```bash
az network vnet create --name myvnet --resource-group myrg --address-prefixes 10.0.0.0/16 \
  --dns-servers 10.0.0.4 10.0.0.5 --tags owner=team-a env=prod --flowtimeout 10
```

### Enable encryption

```bash
az network vnet create --name myvnet --resource-group myrg --address-prefixes 10.0.0.0/16 \
  --enable-encryption --encryption-policy AllowUnencrypted
```

### Enable DDoS protection

```bash
az network vnet create --name myvnet --resource-group myrg --address-prefixes 10.0.0.0/16 \
  --ddos-protection --ddos-protection-plan myplan
```

### Get the address space from an IPAM pool

```bash
az network vnet create --name myvnet --resource-group myrg \
  --ipam-allocations /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/myrg/providers/Microsoft.Network/networkManagers/mymanager/ipamPools/mypool
```

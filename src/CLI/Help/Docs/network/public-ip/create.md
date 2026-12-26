---
summary: Create a public IP address, or replace an existing one.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/network/public-ip?view=azure-cli-preview#az-network-public-ip-create
---

Description: Create a public IP address. If a public IP address with this name exists, the command replaces it without a question, and settings that you do not give go back to their defaults.

When `--location` is omitted, the location of the resource group is used. The other defaults are SKU `Standard`, version `IPv4`, and an idle timeout of 4 minutes. The allocation method is `Static`, or `Dynamic` for the `Basic` SKU.

For `--public-ip-prefix`, `--ddos-protection-plan`, and `--ddos-custom-policy`, a value that starts with `/` is a resource ID, and any other value is the name of a resource in the same subscription and resource group. When you use a public IP prefix, the SKU and the version must match the prefix.

Give tags as `KEY[=VALUE]` words. A key without a value gets an empty value. Give IP tags as `TYPE=VALUE` words. An IP tag must have a value.

### Create a public IP address

```bash
az network public-ip create --name mypip --resource-group myrg
```

### Create an address in three availability zones

```bash
az network public-ip create --name mypip --resource-group myrg --location eastus --zone 1 2 3
```

### Set a DNS name, tags, and an idle timeout

```bash
az network public-ip create --name mypip --resource-group myrg \
  --dns-name mylabel --tags owner=team-a env=prod --idle-timeout 10
```

### Create an IPv6 address

```bash
az network public-ip create --name mypip --resource-group myrg --version IPv6
```

### Take the address from a public IP prefix

```bash
az network public-ip create --name mypip --resource-group myrg --public-ip-prefix myprefix
```

### Route traffic through the internet with an IP tag

```bash
az network public-ip create --name mypip --resource-group myrg --ip-tags RoutingPreference=Internet
```

### Enable DDoS protection

```bash
az network public-ip create --name mypip --resource-group myrg \
  --protection-mode Enabled --ddos-protection-plan myplan
```

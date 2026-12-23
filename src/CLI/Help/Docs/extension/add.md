---
summary: Install an extension package from a feed or local file.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/extension?view=azure-cli-preview#az-extension-add
---

Description: Install an extension package into the user extension directory. Use `--name` and `--feed-url` to install from a single NuGet feed, or `--path` to install a local `.nupkg`. The feed URL applies only to the current command. After installation, the package is discoverable by subsequent `az` commands without any manual registry edits.

### Install from an explicit feed

```bash
az extension add --name MyExtension --version 1.0.0 --feed-url https://packages.example.com/nuget/v3/index.json
```

### Install from local file

```bash
az extension add --path ./MyExtension.1.0.0.nupkg
```

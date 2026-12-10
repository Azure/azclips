---
summary: Remove an installed extension package.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/extension?view=azure-cli-preview#az-extension-remove
---

Description: Remove a specific Installed version with --version, or every Installed version of a package with --all. Exactly one is required. Removing a pinned target requires --force and clears its preference; preferences for unaffected versions remain unchanged. Only the user's Installed extension directory is modified; Bundled copies are never deleted. The extension is identified by its package id (full or short suffix); verb and namespace tokens are not accepted. The result reports the removed versions, not the next dispatch selection.

### Remove one installed version, retaining other versions

```bash
az extension remove --name Compute --version 0.1.5
```

### Remove all installed versions by package id

```bash
az extension remove --name Microsoft.Azure.Azclips.Extensions.Compute --all
```

### Remove a pinned installed version and clear its preference

```bash
az extension remove --name Compute --version 0.1.5 --force
```

### Remove all installed versions, including a pinned target

```bash
az extension remove --name Compute --all --force
```

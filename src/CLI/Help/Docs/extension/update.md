---
summary: Update an installed extension to a newer version.
status: ga
schema: 1.0.0
online version: https://learn.microsoft.com/cli/azure/extension?view=azure-cli-preview#az-extension-update
---

Description: Resolve the currently selected extension through discovery and install the requested version, or the latest available from the specified feed, alongside existing versions. Pass `--feed-url` on each update; the CLI does not reuse an earlier feed. Bundled-only packages can be updated into the user's Installed directory; Bundled files are never modified. Pinned extensions require --force, which moves the pin to the newly installed version after successful validation. An already available target is a no-op, even with --force; use extension pin --version to select it. Failed updates preserve existing payloads and preferences. Normal unpinned updates do not write installation records to the registry. The extension is identified by its package id (full or short suffix); verb and namespace tokens are not accepted as selectors.

### Install the latest available version alongside existing versions, including when currently Bundled

```bash
az extension update --name Compute --feed-url https://example.com/nuget/v3/index.json
```

### Install a specific version while retaining previous versions for rollback

```bash
az extension update --name Compute --version 2.1.0 --feed-url https://example.com/nuget/v3/index.json
```

### Update a pinned extension and move the pin to the newly installed version

```bash
az extension update --name Compute --force --feed-url https://example.com/nuget/v3/index.json
```

### An already available target is unchanged; use pin to select it for rollback

```bash
az extension update --name Compute --version 0.1.5 --feed-url https://example.com/nuget/v3/index.json
az extension pin --name Compute --version 0.1.5
```

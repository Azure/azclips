# Extension Management

How to install, list, update, pin, and remove Azclips extensions, plus what to do when something goes wrong.

For extension **authoring**, see [Extension-Development-Guide.md](./Extension-Development-Guide.md). For the full design, see [eng-docs/spec/extension-management.md](../spec/extension-management.md).

## What is an extension?

An extension is a NuGet package that contributes one or more top-level command **namespaces** to `az`. For example, the Compute extension contributes `vm` and `disk`, so installing it makes `az vm list` and `az disk create` work.

Multiple extensions can share a namespace as long as each complete command leaf has only one owner. Group and command help combine the contributions from all installed extensions serving that namespace. The build-time install-hint catalog likewise allows shared namespace declarations: it keeps precise command-to-package hints, but omits an ambiguous bare-group hint rather than suggesting an arbitrary package. Duplicate command leaves still fail validation.

When no contributor is installed, command help checks the most specific command hint first, then shorter prefixes and the bare group. If installed command metadata conflicts, help remains available: it prefers the root-command contributor, then package-id order, and reports ignored duplicates in debug output. This help-only fallback does not relax execution-routing collision validation.

Installed extensions live under `~/.azclips/extensions/<packageId>/<version>/`. Azclips **discovers** them automatically at runtime by walking the extensions directory — no install manifest is required. User preferences (pinning, version selection) are stored in `~/.azclips/extensions/registry.json` as an optional overlay on top of discovered extensions.

Extensions can also ship in the **Bundled** tier under `<install>/Extensions/` as part of the azcli install artifact. `extension`, `login`, and `config` are shipped this way in every packaging profile, so they're always present. Bundled extensions are managed by the OS-level install/uninstall of azcli itself — `az extension add/remove/update` only touch the Installed tier under `~/.azclips/extensions/`. See [extension-framework.md §2.3](../spec/extension-framework.md#23-extension-tiers) for the full write boundary.

## Discovery-First Model

Azclips uses a **discovery-first** approach to extension management:

1. **Discovery** (source of truth): At runtime, Azclips walks `~/.azclips/extensions/` to find all installed packages and versions. This is what determines which extensions are available for dispatch, help, and listing.
2. **Registry** (preferences layer): `registry.json` records user preferences — pinned versions, active-version overrides, install timestamps — but is **not** the authoritative source of installed state. If an extension is present on disk but has no registry entry, it is still discovered and available.
3. **Resilience**: If `registry.json` is missing or corrupted, Azclips continues to work with discovered extensions. Users only lose their pinning preferences.

## Quick start

```bash
# Discover what provides a verb you don't have
az vm list
# → Error: 'vm list' is provided by extension 'Microsoft.Azure.Azclips.Extensions.Compute',
#   which is not installed. Install it with:
#     az extension add --name Compute

# Install
az extension add --name Compute

# Use it
az vm list

# See what you have
az extension list
```

## Installing — `extension add`

```bash
az extension add --name <token> [--version <v>] [--feed-url <url>] [--pin]
az extension add --path <path-to.nupkg> [--pin]
```

| Flag         | Purpose                                                                                                                                                                                                                                                                                                                                                    |
| ------------ | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `--name`     | Package identifier. Accepts the full id (`Microsoft.Azure.Azclips.Extensions.Compute`) or its short suffix (`Compute`). Verbs and namespaces (e.g. `vm`, `disk`) are **not** accepted — typing one returns a usage error pointing at the owning package id. The unit of install is a package, not a verb (the Compute package ships both `vm` and `disk`). |
| `--version`  | Specific version. Defaults to feed's latest.                                                                                                                                                                                                                                                                                                               |
| `--feed-url` | Override the configured NuGet feed.                                                                                                                                                                                                                                                                                                                        |
| `--path`     | Install from a local `.nupkg` (skips feed lookup entirely).                                                                                                                                                                                                                                                                                                |
| `--pin`      | Pin the newly installed version, replacing any existing pin. Already-installed versions are unchanged. |

Adding a new version retains all previously installed versions. A normal add preserves an
existing pin; without a pin, dispatch selects the highest discovered NuGet version, not
necessarily the version just added. Use `--pin` to select and pin a newly added version.

Without `--pin`, add does not create or modify `registry.json`, even when no entry exists.
Discovery makes the new version available without an install record. Only adding a new
version with `--pin` persists preferences.

Update also resolves packages through discovery and does not require an install record.

Adding an already-installed version is a no-op, including with `--pin`: files and preferences
are unchanged. `extension add` does not accept `--force`; `extension update --force` moves
an existing pin only when a new version is successfully installed.

Package IDs are matched case-insensitively, including on Linux. Add reuses the existing
package directory's casing both for same-version detection and when adding another version.

An existing version directory without a usable conventional extension index declaring
`[ExtensionVerb]` is not a successful no-op. Add and update share contract validation,
report an incomplete or invalid installation, and leave files and preferences untouched.
Move only that version directory aside and retry the command.

New payloads are extracted and validated in a discovery-excluded staging directory before
publication. Failed adds clean up only the new payload and preserve existing versions and preferences.

### Resolving `--name`

Both of these install the same package:

```bash
az extension add --name Compute                                      # short suffix
az extension add --name Microsoft.Azure.Azclips.Extensions.Compute    # full id
```

Third-party packages must use the dotted form: `az extension add --name Contoso.Foo`.

A verb token is rejected with a usage error:

```
> az extension add --name vm
ERROR: [UsageError] '--name vm' is a verb, not a package identifier.
  Use '--name Compute' to install the package that provides 'vm'.
```

The same rule applies to `remove`, `show`, `update`, `pin`, and `unpin` — only package identifiers are valid `--name` selectors. Misses are enriched with a `Did you mean '--name <Package>'?` hint when the token unambiguously identifies an installed package.

### Local development install

When `--name` misses every configured feed and you're inside the repo root, the error message includes a `--path` hint pointing at your most recent local build:

```
ERROR: [ExtensionNotFound] ...
A local build artifact was found. Try:
  az extension add --path "C:\src\azclips\artifacts\Debug\Microsoft.Azure.Azclips.Extensions.Compute\Microsoft.Azure.Azclips.Extensions.Compute.1.0.0-alpha.nupkg"
```

The probe walks up from cwd looking for the repo root, then globs `artifacts/Debug/<packageId>/`. It's suggestion-only — Azclips never auto-installs from local builds.

### What `add` validates

1. Compatibility metadata (extension compatibility attribute) — hard fail if the candidate excludes the current `core` version.
2. Per-leaf `(verb, path)` collisions against the discovery-backed registry (Bundled + Installed) — see [Conflicts](#conflicts-on-install). Collisions against Bundled extensions fail on the same terms as collisions against another Installed extension.

## Listing — `extension list`

```bash
az extension list                  # default: one row per package
az extension list --by-verb        # regrouped by namespace
az extension list --output json    # structured output
```

`az extension list` runs a **discovery pass** to enumerate every extension it can load across both tiers (Bundled + Installed), then overlays user preferences (pins, version selections) from the registry. Extensions appear in the output even if they have no registry entry — a fresh directory discovery at runtime is always authoritative.

Each row surfaces every discovered candidate under a `candidates` array plus a `selectedVersion` field naming the one dispatch will route to:

```jsonc
{
    "packageId": "Microsoft.Azure.Azclips.Extensions.Compute",
    "version": "0.1.2",
    "selectedVersion": "0.1.2",
    "pinned": false,
    "location": "<install>/Extensions/.../Compute.dll",
    "candidates": [
        {
            "version": "0.1.2",
            "tier": "Bundled",
            "location": "<install>/Extensions/.../Compute.dll",
        },
        {
            "version": "0.1.1",
            "tier": "Installed",
            "location": "~/.azclips/extensions/.../0.1.1/Compute.dll",
        },
    ],
}
```

The `candidates` array is sorted by SemVer descending across both tiers. `tier` is `"Bundled"` (part of the install artifact — see [extension-framework.md §2.3](../spec/extension-framework.md#23-extension-tiers)) or `"Installed"` (under `~/.azclips/extensions/`). When both tiers ship the exact same version, discovery collapses them to a single candidate before rendering (no meaningful choice to expose).

`--by-verb` is useful when multiple packages contribute to the same namespace — each contributor row under a verb carries the same `candidates` array as the default projection:

```
vm
  Microsoft.Azure.Azclips.Extensions.Compute      0.1.2
  Contoso.VmPreviewExt                            0.3.0-preview
group
  Microsoft.Azure.Azclips.Extensions.Resources    1.0.0
```

JSON output reflects the union of discovered extensions. **Note:** `installed-at` is metadata from the registry if available; if missing (for example, an extension copied to disk without an install record), runtime discovery defaults it to the current UTC timestamp for that invocation.

> **Bundled version reporting.** Packaged installs strip the `.nupkg` at inject time, so Bundled entries used to report an empty `version`. The loader now falls back to reading `AssemblyInformationalVersion` off the DLL so packaged installs report a real version. Local builds keep the `.nupkg` — the primary path is unchanged.

## Inspecting — `extension show`

```bash
az extension show <name>
```

Shows full path, version, pin state, source feed, install date, declared namespaces, and the full `contributions` list (every `(verb, path)` the extension owns).

## Updating — `extension update`

```bash
az extension update <name> [--version <v>] [--feed-url <url>] [--force]
```

Resolves the package and current selection through discovery, including when no registry
entry exists or an unpinned entry records a stale version. Installs the requested version,
or the latest available from the feed, **alongside previous Installed versions**.
Bundled-only packages can be updated into the user's Installed directory; Bundled files
are never modified. Existing discovery rules determine which version runs.

Pinned extensions require `--force`. On successful installation of a new version,
**move the pin to that version**, preserving protection against subsequent updates and
retaining the previous payload for rollback. Failed updates preserve payloads and pins.

An already available target is a no-op, including with `--force`: no files or preferences
change and the result has `updated: false`. Pin protection still applies before target
resolution. Use `extension pin --name <name> --version <v>` to select an already
available version rather than using update as a rollback command.
The result's `verb` and `verbs` describe the target version, even when another version
remains selected.

Feed precedence is explicit `--feed-url`, an existing source preference when available,
then configured NuGet feeds. Normal updates do not create or rewrite unpinned registry
entries. Missing source/install-date metadata does not require an invented installation
record. A moved pin records the new installation's timestamp and the supplied or existing
source if known; otherwise its source remains null. Discovery's display-time timestamp
fallback is unchanged.

Add and update read verbs and command leaves from the conventional
`<assembly name>.ExtensionIndex` used by runtime discovery; declarations on other types
do not contribute to that contract.
New payloads are staged and checked for compatibility, namespaces, and leaf conflicts
before publication. Failure removes only this attempt's staging/new payload; existing
versions and persisted preferences remain unchanged.

**Namespace rule:** the new version's `[ExtensionVerb]` set must match the
discovery-selected version's namespaces exactly, not stale registry fields. Use
`extension add` for a deliberate namespace change.

## Pinning — `extension pin` / `extension unpin`

```bash
az extension pin --name <name>                    # pin the discovery-selected version
az extension pin --name <name> --version 1.2.0    # pin an already available version
az extension unpin --name <name>                  # remove the package preference
```

Pinning stores a **user preference** in the registry that freezes a known-good version against future `update` commands (unless you pass `--force`). Useful for freezing a known-good version while you upgrade other parts of the toolchain.

The pinned state is persisted in `registry.json` and consulted at runtime. Both Bundled and
Installed discovered versions can be pinned; no package is downloaded or reinstalled.
Use `--version` to switch an existing pin directly to another available version, including
an older version for rollback. NuGet release equality applies (build metadata is ignored).
An unavailable version returns `ExtensionNotFound` with available versions and leaves
preferences unchanged. Invalid version syntax returns `UsageError`.

Without `--version`, pin captures the version dispatch currently selects, regardless of
stale unpinned registry bookkeeping or a missing registry entry. Already-installed
`add --pin` remains a no-op; use `extension pin --version` to select an existing version.

Unpin removes only the package's registry entry, including a legacy `pinned: false` entry.
Installed payloads and unrelated preferences remain unchanged. Selection falls back to
the highest discovered NuGet version; the unpin result reports that resulting selection.

## Removing — `extension remove`

```bash
az extension remove --name <name> --version 1.2.0
az extension remove --name <name> --all
az extension remove --name <name> --version 1.2.0 --force
```

Exactly one of `--version` or `--all` is required. `--version` deletes only the matching
Installed version (using NuGet release equality); `--all` deletes the Installed package
directory and all its versions. Unavailable Installed versions return `ExtensionNotFound`
without changing payloads or preferences.

Removing a pinned target fails with `PinViolation` unless `--force` is supplied.
After successful deletion, its package preference is removed if it referred to a removed
version, including legacy unpinned entries. Preferences for unaffected versions and other
packages are preserved, including a pin to a different Bundled version. Deletion failures
are reported; preferences are not cleared on failure. Results identify removed versions,
not the next dispatch selection.

Only the user's Installed extension directory is modified. Bundled copies (including
`extension`, `login`, `config`, and anything shipped by the packaging profile) are never
deleted. A Bundled-only target returns `ExtensionNotFound`. To change Bundled payloads,
reinstall azcli with a different packaging profile.

## Compatibility metadata

Extensions can declare a supported `core` version range:

```csharp
[assembly: AzclipsCompatibility(MinCoreVersion = "1.0.0", MaxCoreVersion = "2.0.0")]
```

- Both bounds optional. Missing attribute = assumed compatible.
- Read via `MetadataLoadContext` — never executes extension code.
- Enforced as a **hard fail** at install (exit code 7).
- Enforced as **warn-and-skip** at dispatch — an incompatible installed extension is dropped from the live index for the current invocation, other extensions keep working.

## Troubleshooting

### `ExtensionNotFound` (exit 4)

You typed a verb whose owning package isn't installed. The error names the package and gives an `extension add` command. If it's a local dev build, see [Local development install](#local-development-install).

### `CommandNotFound` (exit 4)

You typed a verb that IS owned by an installed extension, but the specific command you invoked doesn't exist under it — e.g. `az vm --list` (meant `az vm list`) or `az group foobar` (typo). Run `az <verb> --help` for the group's actual command list. Distinct from `ExtensionNotFound` so scripts can tell "install this" apart from "you typed it wrong".

### `LeafConflict` (exit 3)

A `(verb, path)` you're trying to add is already owned by another installed extension. The error enumerates **every** colliding leaf in one shot:

```
ERROR: [LeafConflict] Extension 'Contoso.Foo' has 2 leaf conflicts with already-installed extensions.
  - leaf 'vm contoso-magic' is already owned by 'Microsoft.Azure.Azclips.Extensions.Compute'
  - leaf 'disk contoso-extra' is already owned by 'Microsoft.Azure.Azclips.Extensions.Compute'
Remove the conflicting extension(s) first or rename the offending leaves.
```

There's no `--force` for collisions. Either `remove` the conflicting extension first, or have the extension author rename the colliding leaves. Multiple extensions sharing a namespace (same `[ExtensionVerb]`) is fine — only per-leaf collisions fail.

### `PinViolation` (exit 6)

`update` on a pinned installation without `--force`. Either `extension unpin <name>` first,
or rerun update with `--force`. Adding another version does not violate an existing pin;
it leaves that pin unchanged unless `--pin` explicitly selects the newly installed version.

### `CompatibilityViolation` (exit 7)

The extension's compatibility range excludes your `core` version. Either upgrade Azclips, or install a different version of the extension.

### `RegistryConcurrency` (exit 8)

Two `az` invocations modified the registry simultaneously. The mtime guard rejected the second writer. Just retry.

### `RegistryInvalid` (exit 9)

The on-disk `registry.json` violates the leaf-uniqueness invariant — usually from a hand-edit. The error names both offending packages. Restore from a backup or `extension remove` one of them by editing the file directly, then rerun.

### Force a fresh assembly load — `--no-cache`

Azclips caches loaded extension assemblies per `(packageId, version)` for the life of the process. Long-running hosts (TUI) benefit; one-shot CLI invocations are unaffected. To force a fresh load (debugging, benchmarking):

```bash
az --no-cache vm list
```

Or set the config / env var to disable caching globally:

```bash
az config set --key assemblyLoading.bypassExtensionCache --value true
# or
$env:AZCLIPS_NO_EXTENSION_CACHE = "true"
```

## Where things live

| Path                                                | Contents                                                                                                                                      |
| --------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------- |
| `~/.azclips/extensions/<packageId>/<version>/`      | Extracted DLLs for one installed version. **Authoritative source** for installed extensions.                                                  |
| `~/.azclips/extensions/registry.json`               | User preferences (pinning, active version override, install metadata). Optional; discovery works even if missing.                             |
| `az.dll` (embedded resource `extension-hints.json`) | Build-time catalog of first-party verb → package mappings. Used for the unknown-verb suggestion in case no installed extension owns the verb. |

## Exit code reference

| Code | Meaning                                  |
| ---- | ---------------------------------------- |
| 0    | Success                                  |
| 1    | Generic error or `NotSignedIn` (missing sign-in or profile) |
| 2    | Usage error (bad args, unknown flag) or `InvalidInput` (malformed value) |
| 3    | `LeafConflict`                           |
| 4    | `ExtensionNotFound` or `CommandNotFound` |
| 5    | `FeedUnavailable`                        |
| 6    | `PinViolation`                           |
| 7    | `CompatibilityViolation`                 |
| 8    | `RegistryConcurrency`                    |
| 9    | `RegistryInvalid`                        |

Programmatic callers should assert on the JSON `error.code` field, not the human-readable message.

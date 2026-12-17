---
title: Install the Next-Generation Azure PowerShell public preview release
description: Learn how to install and select the Az modules from the Next-Generation Azure PowerShell public preview release.
---

# Install the Next-Generation Azure PowerShell public preview release

> This page covers **azps** (the Az PowerShell modules), the PowerShell surface of
> Next-Generation Azure CLI & Azure PowerShell. For the CLI, see the
> [installation overview](../../azure-cli/docs-conceptual/install-overview.md).

The Az PowerShell cmdlets ship as NuGet module packages (`Az.*.nupkg`). Each release includes `azps-cmdlets-<version>.tar.gz`, which contains:

- the `Az.<version>.nupkg` roll-up (meta) package,
- every `Az.*` dependency package it requires,
- an `InstallModule.ps1` helper, and
- `NOTICE` / `LICENSE`.

## Requirements

| Requirement | Why |
| --- | --- |
| **PowerShell 7.6 or later** | The binary cmdlets are built on `System.Management.Automation` 7.6 (.NET 10). PowerShell 7.5 and Windows PowerShell 5.1 cannot load them. |

Check your version with `$PSVersionTable.PSVersion`. Install or update PowerShell from <https://aka.ms/powershell> if needed.

## Install with the bootstrap

All steps below run in **PowerShell 7.6+**.

The bootstrap checks the GitHub release URL and SHA256 digest, extracts only expected files, and invokes the bundled module installer. It doesn't require a separate `tar` command.

```powershell
# Linux / macOS / WSL / Windows (PowerShell 7.6+)
irm https://raw.githubusercontent.com/Azure/azclips/main/install/azps-install.ps1 -ErrorAction Stop | iex
```

The bootstrap installs the `Az` roll-up and its dependencies for the current user by default. It uses a unique temporary local PSRepository and removes that repository and the extracted files afterward.

### Alternative: download and run

Use this optional workflow to inspect the script before running it or to pass installer parameters.
Download the script:

```powershell
# Linux / macOS / WSL / Windows (PowerShell 7.6+)
Invoke-WebRequest https://raw.githubusercontent.com/Azure/azclips/main/install/azps-install.ps1 -OutFile ./azps-install.ps1 -ErrorAction Stop
```

After a successful download, review the script, then run:

```powershell
./azps-install.ps1
```

### Bootstrap options

| Parameter | Default | Purpose |
| --- | --- | --- |
| `-ModuleName` | `Az` | Install a single module instead of the roll-up, e.g. `-ModuleName Az.Compute`. |
| `-RequiredVersion` | highest packaged version of the module selected by `-ModuleName` | Pin a specific version. |
| `-Scope` | `CurrentUser` | Use `AllUsers` for a machine-wide install (needs elevation). |
| `-RepositoryName` | unique `AzclipsInstall-...` name | Name of the temporary local PSRepository; must not already exist. |

Example — install just the Compute module for all users:

```powershell
./azps-install.ps1 -ModuleName Az.Compute -Scope AllUsers
```

## Manual / offline installation

Download `azps-cmdlets-<version>.tar.gz` from [GitHub Releases](https://github.com/Azure/azclips/releases). Copy the asset's SHA256 digest from the release page (without `sha256:`) and replace `<sha256>` below. Use a fresh extraction directory for each release:

```powershell
$bundle = Get-Item -LiteralPath './azps-cmdlets-<version>.tar.gz' -ErrorAction Stop
if ((Get-FileHash -LiteralPath $bundle.FullName -Algorithm SHA256).Hash -ne '<sha256>') { throw 'Bundle SHA256 mismatch.' }
New-Item -ItemType Directory -Path azps-cmdlets -ErrorAction Stop | Out-Null
tar -xzf $bundle.FullName -C azps-cmdlets
if ($LASTEXITCODE -ne 0) { throw 'PowerShell bundle extraction failed.' }
./azps-cmdlets/InstallModule.ps1
```

Replace `<version>` with the downloaded filename's version. The checksum covers the archive, not changes made after extraction. Run the bundled helper only from the fresh, unmodified directory. It accepts the same module/version/scope parameters and removes its temporary repository automatically. You can then remove the extraction directory.

## Verify

After installing the roll-up, start a fresh PowerShell 7.6+ session and explicitly load the preview:

```powershell
Import-Module Az -MinimumVersion 0.1.0 -MaximumVersion 0.1.9999
Get-Module Az, Az.Accounts | Select-Object Name, Version, ModuleBase
```

The loaded `Az` version should be in the `0.1.*` range. If you installed a single module instead,
replace `Az, Az.Accounts` in the check with that module's name, such as `Az.Compute`, and import
that module with the same version range. To pin an exact build, use `-RequiredVersion` with the
installed module's version instead. Leaf module versions can differ from the roll-up version.

Classic and preview modules share names. An unversioned import loads the highest installed version,
which is classic Az when both are installed. Running a cmdlet before explicitly importing the
preview can also autoload classic modules. `Remove-Module` doesn't unload binary assemblies; start
a new session to switch. See
[switch between classic and preview modules](./switch-azps-versions.md) for clean-session guidance.

Continue with [get started with Next-Generation Azure PowerShell](./getting-started.md) to sign in
with `Connect-AzAccount`, check your profile, and run a read-only command.

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| Module fails to import / load error | Confirm PowerShell 7.6+ (`$PSVersionTable.PSVersion`). 7.5 and 5.1 cannot load these cmdlets. |
| SHA256 mismatch | Don't run the installer. Download the bundle again and verify its digest against the same release. |
| Requested module or version is not in this bundle | Check the package filenames in the extracted directory. Omit `-RequiredVersion` to use the latest bundled version of the requested module. |
| Classic Az loads instead of the preview | Start a fresh PowerShell 7.6+ session and explicitly import the preview with the version constraint shown above before running any Az cmdlets. |
| Need a machine-wide install | Use `-Scope AllUsers` from an elevated PowerShell session. |
| Release lookup returns HTTP 403 or 429 | Check GitHub's response for an API rate limit; retry after it resets, or download the bundle manually from GitHub Releases. |
| Bootstrap says the repository already exists | Choose a different `-RepositoryName`; the bootstrap does not replace existing repositories. |

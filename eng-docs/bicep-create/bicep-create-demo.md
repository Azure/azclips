---
title: Three-target Bicep create demo
description: Generate and compose resource templates, then export current VM customization inputs and deploy with Azure CLI.
---

# Three-target Bicep create demo

## Step 1: TypeSpec -> Public IP resource schema

**Description:** Generate the Public IP resource-type schema and source-aware bindings for
API `2025-05-01` from pinned TypeSpec source. VM composition will reuse this building block.
This describes fields and types, not yet a deployment template. Run all commands from the
repository root in PowerShell on Windows x64, with Node.js and the qualified toolchain/source
checkout and Bicep compiler already prepared. Output paths below are relative to
`eng-docs\bicep-create`; steps 1-3 do not provision Azure resources.

**Command:**

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Schema
```

**Output files:**

- `generated\resources\publicIp.types.json`: resource-type definitions for the selected API.
- `generated\resources\publicIp.bindings.json`: source-aware mappings used by steps 2 and 3.

## Step 2: Inputs -> Public IP template fields

**Description:** Use step 1's bindings to generate and compile one reusable Public IP template.
Inputs are normalized resource fields (including the whole SKU object), with resource-prefixed
parameter names such as `publicIp_sku`; they are not public command parameter names.

**Command:**

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Mapping
```

**Output files:**

- `generated\resources\Resource-publicIp.bicep`: parameter declarations and field assignments.
- `generated\resources\Resource-publicIp.json`: compiled ARM template.

## Step 3: Resource building blocks -> composed VM template

**Description:** Verify and reuse step 2's Public IP block without regenerating it, generate
the other four resource blocks, then compose and compile the VM dependency graph.
The composed template uses symbolic resource references, not nested Bicep modules.
This offline step uses captured normalized fixtures; step 4 exports fresh inputs from current customization.

**Command:**

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Compose
```

**Output files:**

- `generated\resources\Resource-*.bicep` and matching `.json` files: standalone VM, NIC, VNet,
  NSG, and the unchanged Public IP template.
- `generated\resources\NewWindows.bicep` and `NewWindows.json`: the composed five-resource deployment.
- `generated\resources\NewLinux.*`, `ExistingNic.*`, and `ExistingDependencies.*`: other qualified
  topology variants.
- `generated\resources\*.bindings.json` and `*.types.json`: resource mappings and schemas.

Summaries and verification results appear in the console, not additional files. Synthetic
parameter validation runs internally; the demo does not export synthetic parameter files.

## Step 4: Export the VM template and deploy it with Azure CLI

**Description:** Run current VM-create customization in a standalone, write-blocking exporter,
then compose and save the parameterized Bicep and compiled ARM template from its actual inputs.
Run `az deployment group create --template-file <exported ARM JSON> --parameters <temporary loopback URL>`,
then print `az vm show --show-details`. Step 4 no longer launches scenario tests.
The installed `az vm create` command is not an exporter; product routing is unchanged.

Requires the repository's .NET SDK, a signed-in Azure CLI, sufficient quota/permissions, and
**fresh explicit authorization for costs and provisioning**. Prints the VM-create command
with its password redacted, creates one Windows Server 2022 VM (`Standard_D2ds_v6`, `westus2`),
and prints its actual response before deleting the owned resource group (VM and network).
Cleanup is attempted even on failure, and verified before successful completion.
The default launcher remains offline; only an explicit live invocation provisions resources.

**Command:**

```powershell
$subscription = az account show --query id --output tsv
.\eng-docs\bicep-create\demo.ps1 -Step Create -Live -SubscriptionId $subscription
```

**Output files:**

- `generated\live-<id>.json`: Azure CLI VM readback, redacted command, planning/deployment counts,
  dependency graph, template hash, and cleanup result. The VM object is also printed.
- `generated\live-<id>.bicep` and `live-<id>.arm.json`: parameterized live deployment templates.
  Actual parameters are served once over loopback to Azure CLI and kept out of files and command
  arguments. No live parameter file, password, token, or HTTP recording is saved.

## Step 5: Clean up/reset and restart

**Description:** After the current run finishes, remove local generated results and restart
steps 1-3. Archive any evidence first. Reset preserves documentation, launchers, fixtures,
and shared toolchain/source caches; it rejects filesystem links and custom output destinations.
It does not cancel deployments or delete Azure resources: resolve any live cleanup failure
before resetting, and never reset concurrently with another demo step.

**Command:**

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Reset

.\eng-docs\bicep-create\demo.ps1
```

**Output files:** Reset creates none; it removes `generated`, including all live reports and
templates inside it. The next command regenerates the outputs from steps 1-3 without Azure
provisioning.

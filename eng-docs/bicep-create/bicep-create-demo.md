---
title: Three-target Bicep create demo
description: Run the Public IP schema and mapping steps, compose VM resources, and create one VM through the template-backed demo command.
---

# Three-target Bicep create demo

## Step 1: TypeSpec -> Public IP resource schema

**Description:** Generate the Public IP resource-type schema from pinned TypeSpec source.
This describes fields and types, not yet a deployment template. Run all commands from the
repository root in PowerShell on Windows x64, with Node.js and the qualified toolchain/source
checkout and Bicep compiler already prepared. Output paths below are relative to
`eng-docs\bicep-create`; steps 1-3 do not provision Azure resources.

**Command:**

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Schema
```

**Output files:**

- `generated\public-ip\types.json`: resource-type definitions for the selected Public IP API.
- `generated\public-ip\bindings.json`: source-aware input-to-field mappings used by step 2.
- `generated\public-ip\schema-summary.json`: readable resource name, fields, and type example.
- `generated\public-ip\report.json`: source qualification details and retained warnings.

## Step 2: Inputs -> Public IP template fields

**Description:** Use step 1's bindings to generate parameterized Public IP templates with
tags absent/present, then compile both with the pinned Bicep compiler.

**Command:**

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Mapping
```

**Output files:**

- `generated\public-ip\PublicIpBicepCreate.TagsAbsent.bicep` and
  `PublicIpBicepCreate.TagsPresent.bicep`: parameter declarations and resource-field assignments.
- Matching `.json` files: compiled ARM templates.
- `generated\public-ip\mapping-summary.json`: eligible mappings, template parameter names,
  and compiler diagnostic counts.

## Step 3: Resource building blocks -> composed VM template

**Description:** Generate five standalone resource building blocks from verified bindings and
offline customization inputs, then compose and compile the VM dependency graph.

**Command:**

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Compose
```

**Output files:**

- `generated\vm\Resource-*.bicep` and matching `.json` files: standalone VM, NIC, VNet,
  NSG, and Public IP templates.
- `generated\vm\NewWindows.bicep` and `NewWindows.json`: the composed five-resource deployment.
- `generated\vm\NewLinux.*`, `ExistingNic.*`, and `ExistingDependencies.*`: other qualified
  topology variants.
- `generated\vm\*.bindings.json` and `report.json`: resource bindings, inventory, and dependencies.
- `generated\vm\*.parameters.json` and `*.bicepparam`: **synthetic offline inputs; never deploy
  these files live**.

## Step 4: Execute template-backed customization and create one VM

**Description:** Generated templates and bindings do not implement `vm create` by themselves.
Existing customization still owns image resolution, OS/authentication and security settings,
defaults, and create/reuse decisions. For this qualified Windows demo, we added handwritten glue:

- [VmBicepDemoPlanningHandler.cs](../../tests/Scenario.Tests/Compute/Fixtures/VmBicepDemoPlanningHandler.cs):
  runs beneath unchanged customization, allows qualified real image metadata reads, and collects
  five resource inputs without forwarding resource writes. Derived dependency IDs let planning
  continue; it stops before producing a VM result.
- [VmBicepDemoScenarioTests.cs](../../tests/Scenario.Tests/Compute/VmBicepDemoScenarioTests.cs):
  sends those fresh inputs and step 3's bindings to the existing composer, using its explicit
  dependency recipe. It prepares the template and parameter values with secrets held in memory.
- [VmBicepOutputFixture.cs](../../tests/Scenario.Tests/Compute/Fixtures/VmBicepOutputFixture.cs):
  selects the template-backed processor in the demo host, submits the deployment, waits through
  the existing LRO path, then reads/enriches the real VM to return the normal command object.

These adapters are test/demo code, not generated outputs or a general production planner.
The command below creates one Windows Server 2022 VM and its network through ARM inside the
explicitly selected demo host, not the installed Azure CLI's VM command. Normal product
command routing is unchanged.

Requires the repository's .NET SDK, a signed-in Azure CLI, sufficient quota/permissions, and
**fresh explicit authorization for Azure provisioning, costs, and cleanup**.
The scope is `Standard_D2ds_v6` in `westus2`, in one fresh owned resource group.
Success requires verified owned-group deletion before returning: creation has a 30-minute
deadline and cleanup an independent 15-minute deadline.

**Command:**

```powershell
$subscription = az account show --query id --output tsv
.\eng-docs\bicep-create\demo.ps1 -Step Create -Live -SubscriptionId $subscription
```

**Output files:**

- `generated\live-<id>.json`: returned VM object, redacted command, request counts,
  dependency graph, template hash, and cleanup result. The VM object is also printed.
- `generated\live-<id>.bicep` and `live-<id>.arm.json`: parameterized live deployment templates.
  No live parameter file, password, token, or HTTP recording is saved.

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

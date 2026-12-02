---
title: Three-target Bicep create demo
description: Run the Public IP schema and mapping steps, compose VM resources, and create one VM through the template-backed demo command.
---

# Three-target Bicep create demo

Each step introduces its purpose, runs the real implementation, and prints its result.
Run commands from the repository root in PowerShell.

The [POC design](bicep-create-poc-design.md) explains the central approach.
The [implementation walkthrough](bicep-create-poc-implementation.md) records the technical details
and live evidence. This guide is the runnable presentation. Normal product commands are unchanged.

## Demo folder

```text
eng-docs\bicep-create\
  bicep-create-poc-design.md
  bicep-create-poc-implementation.md
  bicep-create-demo.md
  demo.ps1
  demo.mjs
  generated\              (ignored; created by the demo)
```

The shared generators, qualified fixtures, compiler and source checkout stay in their existing
locations. Only the presentation files and its generated outputs are consolidated here.

## Prerequisites

- Windows x64, Node.js, the .NET SDK selected by the repository, and `gh`.
- The existing qualified isolated toolchain/source checkout at
  `toolkit\tools\typespec-bicep\dist\newer-network-probe`, including Compute and Network source.
  The generators verify the pinned source/toolchain rather than upgrade or install dependencies.
- The pinned Bicep compiler prepared by the existing POC. Its identity is verified on every compile.
- For the final live step only: installed Azure CLI, an existing signed-in account, an explicitly
  authorized current subscription, quota, costs, and permission to create/delete the owned group.

The [runner](demo.ps1) accepts `-OutputDirectory`,
`-ToolchainRoot`, and `-SourceCheckout` overrides. Its default outputs are ignored files under
`eng-docs\bicep-create\generated`; checked-in POC fixtures are not overwritten.
Generation can use a custom output directory, but reset deliberately rejects custom destinations.

## Step 1: TypeSpec -> Public IP resource schema

**Introduce:** Generate the Bicep resource-type schema from the pinned Public IP TypeSpec source.
This describes resource fields and types; it is not yet a deployment template.

**Run:**

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Schema
```

**Present the result:** The runner prints the actual generated resource name, field names, and
an idle-timeout type example. The verified run generated:

```text
Microsoft.Network/publicIPAddresses@2026-03-01
556 generated types
properties.idleTimeoutInMinutes -> IntegerType
```

Inspect `eng-docs\bicep-create\generated\public-ip\types.json` and `schema-summary.json`.
The source report retains discovery/command-projection warnings; this is not a full-schema
compatibility certification.

## Step 2: Inputs -> Public IP template fields

**Introduce:** Consume the source-aware bindings generated alongside the schema. Generate the
parameterized tags-absent/present Bicep variants, then compile both with the pinned compiler.

**Run:**

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Mapping
```

**Present the result:** Seven eligible field mappings, plus structural resource-name binding.
One actual mapping is:

```text
Input                 Resource field                         Template parameter
IdleTimeoutInMinutes  properties.idleTimeoutInMinutes         idleTimeoutInMinutes
```

Open the generated `PublicIpBicepCreate.TagsAbsent.bicep` under the Public IP output directory:

```bicep
@minValue(-2147483648)
@maxValue(2147483647)
param idleTimeoutInMinutes resourceInput<'Microsoft.Network/publicIPAddresses@2026-03-01'>.properties.idleTimeoutInMinutes
```

Its resource body assigns that parameter to the corresponding field. The runner reports
**zero compiler diagnostics** for both variants. `mapping-summary.json` lists actual mappings
and compiled parameter names; adjacent `.json` files contain the compiled ARM.

No Azure resources are created by steps 1 or 2.

## Step 3: Resource building blocks -> composed VM template

**Introduce:** Regenerate five standalone resource templates from verified bindings and captured
offline customization inputs, then compose and compile their dependency graph.

**Run:**

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Compose
```

**Present the result:**

```text
Resource-vm.bicep        Resource-nic.bicep
Resource-vnet.bicep      Resource-nsg.bicep      Resource-publicIp.bicep

VNet + inline subnet ---+
NSG + inline rules ----+--> NIC --> VM
Public IP -------------+

NewWindows: 5 resources       NewLinux: 5 resources
ExistingNic: 1 resource      ExistingDependencies: 2 resources
```

Inspect `eng-docs\bicep-create\generated\vm\NewWindows.bicep`, `NewWindows.json`, and `report.json`.
The runner prints the actual four dependency edges. The composer generates declarations from
shared inputs; it does not paste standalone Bicep files together.

These offline parameter files contain **synthetic test data**. Do not deploy them.
The live step prepares fresh inputs and an in-memory password instead.

To run all three offline steps together:

```powershell
.\eng-docs\bicep-create\demo.ps1
```

## Step 4: Execute template-backed customization and create one VM

**Introduce:** Run the existing `vm create` customization in a narrowly qualified planning mode.
It performs real image metadata reads but collects the five resource inputs without forwarding
resource writes. Compile that plan using the bindings generated in step 3.

Then select the template-backed processor in the scenario host and run the same `vm create`
command inputs. ARM creates the resources, and the normal detailed VM read provides the output.
There is **no API-baseline VM creation first**.

**Run only with fresh explicit provisioning/cost/cleanup authorization:**

```powershell
$subscription = az account show --query id --output tsv
.\eng-docs\bicep-create\demo.ps1 -Step Create -Live -SubscriptionId $subscription
```

The scope is one Windows Server 2022 Datacenter Azure Edition VM, `Standard_D2ds_v6`, `westus2`,
and its default network resources, in a fresh `scenario-vm-bicep-demo-<unique-id>` group.
The runner checks current regional/family quota and nonzonal SKU restrictions without changing
the current account or roles. Availability checks do not guarantee allocation.

**Present the result:**

- The actual `vm create` arguments, with the password replaced by `<in-memory>` for display.
- The real returned VM JSON, including provisioning/power state and assigned addresses.
- The measured planning/deployment request counts.
- Confirmed absence of the uniquely owned resource group after cleanup.

The creation deadline is 30 minutes. Cleanup uses an independent 15-minute deadline and deletes
only the owned group. A failure is an error, not success output or a direct-API fallback.
The VM is intentionally deleted before the launcher returns.

The live output directory retains `live-<id>.json` with the public VM output, command, dependency
edges, template hash and cleanup result; adjacent `.bicep` and `.arm.json` files contain the
parameterized live template. **No live parameter file, password, token, or HTTP recording is saved.**

### What command is this actually running?

The script launches the explicitly selected
[demo scenario](../../tests/Scenario.Tests/Compute/VmBicepDemoScenarioTests.cs) with `dotnet test`.
Inside that host, the real AzClips command metadata, parser, binder, engine, deployment/LRO and
VM read/enrichment execute. It is not the installed Azure CLI's `az vm create`, and no new
product `--execution-mode` parameter is claimed.

The [planning handler](../../tests/Scenario.Tests/Compute/Fixtures/VmBicepDemoPlanningHandler.cs)
is test/demo-only and rejects unsupported requests. This does not qualify arbitrary VM options,
other topologies, or a general production planner.

### Recorded live result

The authorized run passed on **2026-12-02, 12:49:49 to 12:56:39 UTC**, including cleanup
(approximately 6 minutes 51 seconds; not a deployment-performance benchmark).
It created one template-backed VM, with no preceding API-baseline creation.

An excerpt of the actual returned command object was:

```json
{
  "name": "scenario-vm",
  "location": "westus2",
  "properties": {
    "hardwareProfile": {
      "vmSize": "Standard_D2ds_v6"
    },
    "provisioningState": "Succeeded"
  },
  "powerState": "VM running",
  "privateIps": "10.0.0.4"
}
```

The complete output, including assigned public IP and MAC address, remains in the ignored
`eng-docs\bicep-create\generated\live-2fac5757ee08.json` report (until reset).

| Measured check | Result |
| --- | --- |
| Inputs prepared by unchanged customization | Five resource inputs; two real image metadata GETs |
| Planning mutations forwarded to Azure | Zero |
| Template execution | One deployment PUT; zero direct Compute/Network resource PUTs |
| Returned VM versus its own subsequent detailed read | Exact match |
| Resolved Windows image version | `20348.5773.261025` |
| Cleanup | Owned group deleted; separate Azure CLI existence check returned `false` |

## Step 5: Clean up/reset and restart

**Introduce:** After a stage has finished, remove the local generated results so the presentation
can start again. Reset needs no Azure sign-in, Node.js, compiler or source checkout.
Do not run reset concurrently with generation or the live step.

**Run:**

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Reset

# Restart the three offline stages.
.\eng-docs\bicep-create\demo.ps1
```

**Present the reset result:**

```text
RESULT: local generated outputs removed. Run demo.ps1 to restart.
```

A repeated reset reports `RESULT: already reset (no generated directory).`
Only `eng-docs\bicep-create\generated` is deleted, including any live reports and templates
inside it. Archive evidence you want to keep before resetting. Documentation, launchers,
qualified fixtures, toolchain/source caches and unrelated outputs are preserved.
Filesystem links and custom output destinations are rejected rather than traversed.

Reset is local-only: it does not cancel deployments or delete Azure resources. The live step
already performs its own owned-group cleanup; if that reports failure, resolve it before reset.
Restarting the offline stages does not provision a VM; step 4 still requires fresh authorization.

## Verification

The offline demo stages have been executed: the source schema, both Public IP variants, and
all five VM resource building blocks/four compositions were generated successfully.
The solution build passed with zero errors and 16 unrelated existing warnings.
Focused .NET checks passed 27 tests with two gated live tests skipped; the separately authorized
one-VM live demo then passed. Node compiler/asset checks passed 22 tests, followed by three
affected captured-plan checks including the new altered-binding rejection case.

Exact commands and results are recorded in the
[change evidence](../../openspec/changes/add-guided-bicep-create-demo/design.md#validation-and-live-evidence).

After relocation, all three offline stages passed, reset removed the generated directory, and
all three stages passed again with the same qualified results and five binding hashes.
Four reset safety tests and four existing demo-host planning tests passed; the live test was
intentionally skipped. The live-plan compiler also accepted the relocated bindings offline.
The prior live report/templates were moved byte-for-byte; no additional VM was provisioned.

Run the reset safety checks with:

```powershell
node --test eng-docs\bicep-create\demo.test.mjs
```

See the [relocation/reset evidence](../../openspec/changes/organize-reset-bicep-create-demo/design.md#verification)
for the exact checks.

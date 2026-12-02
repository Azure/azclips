---
title: Bicep create POC
description: Dependencies, prerequisites, usage, implemented TypeSpec-to-VM-deployment flow, and current limits.
---

# Bicep create POC

This POC explores using TypeSpec-derived resource contracts and ARM deployments to implement
resource-create commands. It keeps existing command customization instead of rewriting its
decisions in Bicep. Normal product commands are unchanged.

## Goal

The intended design shares command policy between API-backed and template-backed execution:

```text
Command inputs -> Shared customization -> Normalized inputs + references
                                               |                 |
                                         API processors    Templates + ARM
                                               |                 |
                                          Readback and output
```

Customization still owns defaults, lookups, names, nested values, and create/reuse decisions.
TypeSpec supplies resource fields and types, not those command decisions. A command-specific
composer connects resources; ARM handles provisioning and dependency order.

**Generate field placement; keep value construction in customization.** Preserve absent,
null, and empty values distinctly, and keep secrets secure. A production backend would also
need waiting, resource readback, and normal command output shaping, not just a template.

## POC dependencies

### Key dependency: typespec-bicep

**`typespec-bicep` is the upstream resource-type generator at the center of this POC.**
It lives in [Azure/bicep-types-az, under src/typespec-bicep](https://github.com/Azure/bicep-types-az/tree/754a33f2ddc902afe583acb6e46316afbd59bc5d/src/typespec-bicep).
It reads Azure resource models from TypeSpec and generates Bicep resource-type definitions.
Reusing it avoids writing our own TypeSpec-to-Bicep schema converter.

It does **not** generate command defaults, create/reuse decisions, the composed VM deployment
template, or deployment execution. Those remain AzCLIPS customization and POC code.

We pin its source revision in [upstream.json](../../toolkit/tools/typespec-bicep/upstream.json)
and apply a reviewed [integration patch](../../toolkit/tools/typespec-bicep/integration.patch).
The patch exposes generation functions and property-source correspondence used by our bindings,
and corrects the qualified resource-scope handling. This is a patched experimental integration,
not evidence that upstream supports every selected Compute/Network model or command.

### Other dependencies and their roles

| Dependency | Role in this POC |
| --- | --- |
| [Azure REST API TypeSpec source](https://github.com/Azure/azure-rest-api-specs/tree/965a33b4c632fb1aaf5f2ea02e6d603e1c81baa6) | Defines the selected resource models and API versions. It does not define the VM command workflow. |
| [TypeSpec compiler](https://github.com/microsoft/typespec) and [Azure TypeSpec libraries](https://github.com/Azure/typespec-azure) | Compile those models and expose version, ARM-resource, and operation information to the generators. |
| [bicep-types](https://github.com/Azure/bicep-types) | Provides the shared resource-type representation and serialization used by `typespec-bicep`. |
| [Official Bicep CLI](https://github.com/Azure/bicep) | Compiles composed Bicep into deployment-ready ARM JSON. Its own resource-type catalogue supplies compiler validation. |
| Existing AzCLIPS Compute customization and the standalone .NET planner | Construct current VM resource inputs while the planning handler blocks resource writes. |
| Our JavaScript generators, composer, and live driver | Produce bindings, connect resources, compile templates, supply parameters, deploy, read back, and clean up. |
| Installed Azure CLI | Supplies live authentication and runs resource-group, deployment, VM-readback, and cleanup commands. It does not run `az vm create` in this demo. |

These are two different kinds of Bicep tooling:

```text
TypeSpec compiler + Azure libraries
                |
         typespec-bicep
                |
      Resource-type definitions ----> Our binding generator

Our composer ---> Deployment Bicep ---> Official Bicep CLI ---> ARM JSON
                                            ^
                                  Its own type catalogue
```

The generated `*.types.json` files are **not** installed as custom schemas in the Bicep CLI.
They support mapping and qualification; the compiler's catalogue is a separate dependency.

### Qualified versions

The VM case uses the following selected versions, not an arbitrary latest toolchain:

| Component | Qualified selection |
| --- | --- |
| `typespec-bicep` source | `Azure/bicep-types-az` commit `754a33f2ddc902afe583acb6e46316afbd59bc5d`, plus our integration patch |
| Azure API TypeSpec source | `Azure/azure-rest-api-specs` commit `965a33b4c632fb1aaf5f2ea02e6d603e1c81baa6` |
| TypeSpec compiler, HTTP, and OpenAPI libraries | `1.18.0` |
| TypeSpec REST and versioning libraries | `0.88.0` |
| Azure core, ARM, and client-generator-core libraries | `0.74.0` |
| `@azure/bicep-types` | `0.6.129` |
| Bicep CLI | `0.49.2`, pinned Windows x64 executable and catalogue |

The [VM qualification baseline](../../toolkit/tools/typespec-bicep/test/fixtures/vm-composition/report.json)
records the VM dependency versions and generated hashes.
[compiler.json](../../toolkit/tools/typespec-bicep/compiler.json) pins the official compiler,
executable hash, and catalogue.
The VM dependency combination is outside the upstream emitter's declared peer range
(`upstreamPeerRangeQualified: false`); passing selected POC checks is not upstream certification.

## Prerequisites and preparation

- Windows x64 and PowerShell, matching the pinned compiler and current live CLI launcher.
- Node.js 22 or newer and npm for the qualified VM TypeSpec tooling and JavaScript drivers.
- The .NET SDK selected by the repository's [global.json](../../global.json), currently `10.0.404`.
- Git and GitHub CLI (`gh`), plus access to GitHub and npm for preparation.
- For live mode only: Azure CLI signed in to the intended subscription, permissions to create,
  read, and delete the resource group, deployments, and resources, and sufficient
  `Standard_D2ds_v6` capacity/quota in `westus2`. No role or subscription changes are performed.

From the repository root, prepare the base upstream integration and pinned Bicep compiler:

```powershell
Push-Location .\toolkit\tools\typespec-bicep
npm run setup
npm run compiler:setup
Pop-Location
```

Run these commands in order and stop if either fails. `setup` fetches the pinned upstream,
applies/verifies the patch, restores the base package dependencies, and builds the emitter.
`compiler:setup` installs and verifies the pinned Bicep executable.

**The VM demo also requires a separately prepared VM toolchain and TypeSpec source checkout.**
The base package's dependency versions are different; `npm run setup` alone does not prepare
this isolated VM environment. Its defaults are:

```text
toolkit\tools\typespec-bicep\dist\newer-network-probe
  package.json / package-lock.json / node_modules   <- qualified VM dependency set above
  source\                                         <- clean API source checkout at the pinned commit
```

The current POC does not automate creation of this isolated environment from a fresh clone.
Do not substitute the base dependencies or unpinned latest packages. The prepared environment
must match the qualified versions, source, and generated bindings. An equivalent prepared
environment elsewhere can be selected with `-ToolchainRoot` and `-SourceCheckout`.

## Running the POC

Run the following from the repository root after preparation. These three stages are offline:

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Schema
.\eng-docs\bicep-create\demo.ps1 -Step Mapping
.\eng-docs\bicep-create\demo.ps1 -Step Compose
```

They are demo steps 1, 2, and 3. Running `demo.ps1` without arguments runs all three, still
without provisioning Azure resources. Outputs go to `eng-docs\bicep-create\generated`.

**Step 4 provisions billable Azure resources.** Run it only with explicit authorization for
the subscription, cost, and deletion of the fresh demo group. Replace the placeholder with
the currently selected Azure CLI subscription ID:

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Create -Live -SubscriptionId '<authorized-subscription-id>'
```

Run the offline stages first: live composition uses their generated bindings.
The launcher checks the current subscription, quota, and SKU availability before provisioning.
It then exports current customization inputs, deploys, prints VM readback, and verifies cleanup.

To remove only this demo's default local generated outputs:

```powershell
.\eng-docs\bicep-create\demo.ps1 -Step Reset
```

Reset does not delete Azure resources and does not resolve a failed cloud cleanup. Inspect
the live report and resolve any cleanup failure before discarding the local evidence.

## What the POC demonstrates

| Target | What it demonstrates | Pilot |
| --- | --- | --- |
| **1. Resource schemas** | Generate selected Bicep resource types from TypeSpec. A resource schema is not a deployment template. | Public IP |
| **2. Input bindings** | Map customization-produced resource inputs to template fields without losing value or omission semantics. | Public IP |
| **3. Composition** | Connect resource references and dependencies in one deployment. | VM |

Public IP has bounded live CLI/PowerShell evidence. VM has independent API/template parity
evidence, offline topology examples, and a live template-deployment demo. These are selected
cases, not proof of support for every resource or command option.

## Current implementation: TypeSpec to VM deployment

### 1. Prepare resource schemas and bindings

The offline tooling selects resource types and API versions from pinned TypeSpec source.
The VM demo uses Compute `2025-11-01` and Network `2025-05-01`.

```text
Pinned TypeSpec source
        |
        +--> typespec-bicep ---------> Resource type schemas (*.types.json)
        |
        +--> Our binding generator -> Input-to-field mappings (*.bindings.json)
```

Our binding generator matches selected normalized request fields to the generated Bicep
fields. Bindings describe resource inputs, not public CLI flags. For example, customization
turns `--size` into `hardwareProfile.vmSize`; the template receives the hardware-profile object.

The generated schemas support mapping and qualification. The pinned Bicep compiler resolves
resource types from its own catalogue; it does not load the demo's `*.types.json` files.

### 2. Generate offline examples

Demo steps 1-3 generate the Public IP contract/template, then the remaining resource contracts
and composed examples. All outputs share `generated\resources`.

```text
Captured normalized fixtures + generated bindings
                         |
              Resource/topology composition
                         |
                 Parameterized Bicep
                         |
                   Bicep compiler
                         |
       Resource-*.json, NewWindows.json, other examples
```

This step uses committed example inputs, not a fresh execution of the current VM command.
The qualified examples cover five new resources, an existing NIC, or existing network
dependencies. Their declarations are composed into one Bicep file, not nested Bicep modules.

### 3. Export current VM-create inputs and deploy

Demo step 4 runs current AzCLIPS VM customization in a standalone exporter, not a scenario-test
runner or the installed Azure CLI's `az vm create` command.

The planner permits the selected image-metadata reads. It captures the five intended resource
writes, supplies synthetic dependency responses, and stops before forwarding any resource write.

```text
Current VM-create inputs
          |
Existing customization (planning only; resource writes blocked)
          |
Five normalized resource inputs + references
          |
Composer + generated bindings
          |
          +--> Parameterized Bicep --> Bicep compiler --> ARM JSON
          |
          +--> Actual parameter values (memory only)

ARM JSON + actual parameter values
          |
Create a fresh owned resource group
          |
az deployment group create
          |
az vm show --show-details
          |
Delete the owned resource group and verify absence
          |
Execution report
```

The five top-level resources are VM, NIC, NSG, Public IP, and VNet. Their references are:

```text
VM --> NIC --> NSG
           --> Public IP
           --> Subnet inside VNet
```

The subnet is part of the VNet declaration, not a sixth top-level resource.
The composer rewrites known resource IDs into symbolic references so ARM can order creation.

**Step 4 does not deploy the offline `NewWindows.json`.** It reuses the bindings and composition
logic, but generates a new template from the actual normalized inputs. Optional, absent, or
null fields can change the parameter list even when the five-resource topology is unchanged.

The live driver creates one Windows Server 2022 VM (`Standard_D2ds_v6`, `westus2`), prints the
Azure CLI VM readback, and deletes its owned group, including the VM, disks, and network resources.
Cleanup is attempted after failures too, and success requires verified group absence.
The default launcher remains offline; provisioning requires explicit live authorization.

### 4. Understand the files and runtime parameters

| Output | Purpose |
| --- | --- |
| `resources\*.types.json` | Generated resource-type schema evidence. |
| `resources\*.bindings.json` | Mappings used by composition. |
| `resources\Resource-*`, `NewWindows.*`, and other topology examples | Offline Bicep/ARM examples, not the live deployment input. |
| `live-<id>.bicep` | Human-readable source for this run's composition. |
| `live-<id>.arm.json` | Compiled template passed to Azure CLI's `--template-file`. |
| `live-<id>.json` | Our report: redacted command, planning/deployment counts, dependency graph, VM response, and cleanup result. **Not a parameter file.** |

All actual parameter values are supplied together through `--parameters <temporary-loopback-url>`.
That single-use local endpoint serves a JSON document containing values for every resource,
including whole objects/arrays such as the VM OS profile and NSG security rules.
Parameter names are grouped by resource with `vm_`, `nic_`, `nsg_`, `publicIp_`, and `vnet_`
prefixes; they do not have to appear individually on the command line.
The values and password stay in memory; no live parameter file, token, or HTTP recording is saved.
The endpoint closes afterward, so the printed deployment command is not replayable as-is.

The main code paths are the [offline generator](demo.mjs), [standalone planner](VmTemplateExporter/VmPlanExporter.cs),
[live composer](../../toolkit/tools/typespec-bicep/vm-live-compose.mjs), and [live driver](demo-live.mjs).

## What is checked

- Generation verifies the pinned source and upstream patch; selected schemas and bindings are
  compared with the qualified baseline.
- Bicep compilation rejects all compiler diagnostics, including warnings. Offline examples
  also exercise parameter compilation and multiple create/reuse topologies.
- Live planning reports the five captured resource writes and requires zero forwarded resource
  mutations. Only the selected image-metadata reads are allowed during planning.
- A live `Passed` result requires deployment, VM readback, and confirmed resource-group absence.
  The report records CLI deployment invocations, not a count of internal Azure HTTP requests.

These checks qualify the selected examples; they do not establish complete runtime input validation.

## Current limits and next steps

- **Preparation is not yet turnkey:** the isolated VM dependency environment and pinned API
  checkout must already be prepared; the base restore is not a complete fresh-clone bootstrap.
- **Bounded coverage:** the live demo accepts only the selected five-all-new Windows workflow.
  Existing-resource topologies are qualified offline, not through this live entry point.
- **Not yet generate-once/reuse-at-runtime:** live composition still generates a template per run.
  Reusing a precompiled example needs a stable contract for optional, absent, and null fields.
- **Not complete input validation:** the current live Bicep compilation sees the template, not
  the actual parameter values. It cannot prove all runtime ranges or nested values are valid.
  Offline checks of synthetic parameter inputs do not validate the live payload.
  Existing customization/preflight checks still apply; ARM and resource providers check the
  submitted deployment. Complete early schema-driven validation remains future work.
- **Not a production backend:** general mutation-free planning, full command coverage, and
  normal product output integration are not implemented by this demo. Its readback is
  `az vm show --show-details`.

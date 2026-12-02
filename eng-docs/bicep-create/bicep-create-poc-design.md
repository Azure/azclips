---
title: Bicep create POC
description: Goal, implemented TypeSpec-to-VM-deployment flow, generated files, and current limits.
---

# Bicep create POC

This POC explores using TypeSpec-derived resource contracts and ARM deployments to implement
resource-create commands. It keeps existing command customization instead of rewriting its
decisions in Bicep. Normal product commands are unchanged.

See the [implementation walkthrough](bicep-create-poc-implementation.md) for technical details
and evidence, or the [demo guide](bicep-create-demo.md) for runnable steps.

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
The values and password stay in memory; no live parameter file, token, or HTTP recording is saved.
The endpoint closes afterward, so the printed deployment command is not replayable as-is.

The main code paths are the [offline generator](demo.mjs), [standalone planner](VmTemplateExporter/VmPlanExporter.cs),
[live composer](../../toolkit/tools/typespec-bicep/vm-live-compose.mjs), and [live driver](demo-live.mjs).

## Current limits and next steps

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

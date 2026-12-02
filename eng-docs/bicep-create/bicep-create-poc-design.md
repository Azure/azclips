---
title: Bicep create POC design
description: Central design, three validation targets, and bounded findings for template-backed resource creation.
---

# Bicep create POC: Design

**Evidence through:** 2026-12-02.

See the [implementation walkthrough](bicep-create-poc-implementation.md) for technical details
and live evidence, or the [three-target demo](bicep-create-demo.md) for runnable steps.

## Central design

Preserve familiar command inputs and resource outputs while replacing resource-create
execution, not customization policy. Generate a template-backed counterpart to API
resource-create codegen from the same qualified TypeSpec operation and API version.
Keep command policy shared rather than rewrite it in Bicep.

| API-backed implementation | Template-backed counterpart |
| --- | --- |
| Generated request model and serialization | Generated typed template inputs and field bindings |
| Generated resource-create processor | Parameterized resource template plus shared deployment runtime |
| Customization calling dependency processors | Command-specific composition connecting resource building blocks |
| Response handling and enrichment | Resource readback and the same output shaping |

A template alone is not a processor: the equivalent unit includes bindings, deployment
execution, waiting, and a resource-result adapter.

```text
Command inputs -> Shared customization -> Typed resource inputs + dependency graph
                                              |                    |
                                        API processors      Templates + ARM
                                              |                    |
                                         Resource readback and output
```

Shared customization retains defaults, lookups, normalization, create/reuse decisions, and
semantic construction of nested or optional values. This includes decisions currently embedded
in request-field assignments, not just code appearing before them.
**Generate mechanical field placement; retain semantic value construction.**
The generated inputs represent the same qualified writable create intent, not necessarily
identical public parameter lists or every API request field. Preserve omitted, null, and empty
values distinctly, and keep secret inputs secure.

Customization prepares the inputs and create/reference graph without resource writes.
A command-specific recipe selects the resource building blocks and connects their references;
TypeSpec supplies field shapes, not command-specific dependency policy. Existing resources
remain references. ARM takes over provisioning and dependency ordering, not policy or final
output enrichment. Workflows requiring service-generated values may need ARM expressions or
additional phases.

## Three validation targets

To establish the feasibility of this design, the POC must validate three capabilities:

| Target | What must be validated | Pilot |
| --- | --- | --- |
| **1. Generate resource schemas** | The selected TypeSpec produces Bicep resource fields, types, and required inputs without another handwritten schema. A schema is not yet a deployment template. | Public IP |
| **2. Generate input bindings** | Generated mappings carry customization-produced values into the corresponding template fields while preserving their value and omission semantics. | Public IP |
| **3. Compose resource templates** | Resource building blocks express create/reuse choices and dependencies so ARM can replace imperative dependency provisioning while preserving command output. | VM |

```text
Resource schemas + Input mappings -> Resource templates -> Composed deployment
     Target 1          Target 2                                  Target 3
```

These are necessary foundations for the design, not sufficient proof of production readiness
or universal command coverage.

## Findings and boundaries

Public IP validates targets 1 and 2, including live CLI/PowerShell creation. VM validates
target 3, including independent live API/template creations with matching command output
after narrowly defined normalization.

All three results are bounded POC evidence, not general resource or option coverage.
Normal product commands retain their existing execution path; a general production
mutation-free planner remains future work.

The current POC composes declarations with symbolic references in one Bicep file. Separately
referenced Bicep modules are a possible packaging choice, not an already demonstrated result.

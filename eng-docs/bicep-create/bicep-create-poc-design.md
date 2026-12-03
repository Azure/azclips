---
title: Bicep create POC
description: Design, dependency usage, POC achievements, and conclusions for template-backed resource creation.
---

# Bicep create POC

This POC explores three connected targets: generate resource schemas from TypeSpec, bind
customization-produced inputs to resource templates, and compose related resources into
Azure Resource Manager (ARM) deployments. Existing customization keeps its command decisions;
the POC does not rewrite those decisions in Bicep.

## Design

The design builds from resource contracts to single-resource templates, then to command-level
composition. TypeSpec supplies resource structure, existing customization supplies values and
create/reuse decisions, and our tooling connects them:

```text
Azure API TypeSpec                     Command inputs
        |                                    |
Target 1: Resource schemas          Existing customization
        |                                    |
Target 2: Input bindings            Normalized resource inputs
          + resource templates               + references
        |                                    |
        +------------------+-----------------+
                           |
             Target 3: Resource composition
                           |
             Bicep compilation + ARM deployment
                           |
                    Readback + output
```

The three targets separate the responsibilities:

1. **Generate resource schemas:** derive selected fields and types from Azure API TypeSpec
   models at explicit API versions. A resource schema describes a resource; it is not itself
   a deployment template.
2. **Bind inputs to resource templates:** generate mappings from normalized resource inputs
   to template fields and produce parameterized resource templates. Preserve absent, null,
   and empty values distinctly, and identify sensitive inputs. Customization still owns
   defaults, lookups, naming, and nested values. For example, it turns a VM size option into
   `hardwareProfile.vmSize`; TypeSpec does not make that command decision.
3. **Compose and execute resource workflows:** connect the resources selected by a command.
   New resources become deployment declarations; existing resources remain references.
   A command-specific composer supplies relationships that resource schemas alone cannot
   infer. ARM handles provisioning dependencies; the command layer still owns user-facing
   waiting, errors, readback, and output.

**Generate field placement; keep value construction and command policy in customization.**
Targets 1 and 2 support single-resource deployment; target 3 extends that foundation to
multi-resource commands such as VM creation. Composition reuses bindings and template-building
logic, rather than merging precompiled single-resource ARM files.

## Dependencies

**`typespec-bicep` is the upstream resource-type generator at the center of this POC.**
It is part of [Azure/bicep-types-az](https://github.com/Azure/bicep-types-az).
We use it to turn selected Azure TypeSpec resource models into Bicep resource-type schemas.
Our binding generator uses those schemas and the source correspondence exposed by our
integration patch to connect normalized inputs to resource fields.

It does **not** generate VM command policy, compose the deployment workflow, or deploy resources.
Those are responsibilities of existing customization and our POC composer/executor.

| Other dependency | How we use it |
| --- | --- |
| [Azure API TypeSpec models](https://github.com/Azure/azure-rest-api-specs) | Supply resource shapes and API versions, not command workflow policy. |
| [TypeSpec compiler](https://github.com/microsoft/typespec) and [Azure TypeSpec libraries](https://github.com/Azure/typespec-azure) | Compile and inspect the selected models, operations, and ARM resource metadata. |
| [bicep-types](https://github.com/Azure/bicep-types) | Represent and serialize the generated resource-type schemas. |
| [Bicep CLI](https://github.com/Azure/bicep) | Compile composed deployment Bicep into ARM JSON using its own resource-type catalogue. |
| .NET and Node.js | Host existing AzCLIPS customization and run the POC generators, planner, and composer. |
| Azure CLI and ARM | Authenticate, submit deployments, provision resources, read back the VM, and clean up the demo group. |

Generated resource schemas support our mappings and checks; they are not installed as custom
schemas in the Bicep CLI. Resource-schema generation and deployment-template compilation are
separate steps.

This is a pinned, patched experimental integration. The selected VM dependency combination
is outside the upstream emitter's declared peer range; POC success is not upstream certification.

## POC achievements

The POC achieved the following three targets for selected Public IP and VM cases, without
changing normal product commands. These are bounded results, not general command coverage.

### Target 1: Generate resource schemas from TypeSpec

Generated Bicep resource-type schemas for Public IP and the selected VM-related resources:
VM, NIC, NSG, and VNet. The generation uses selected Azure TypeSpec models and explicit API
versions through `typespec-bicep`.

**Achieved:** a TypeSpec-to-resource-schema path, rather than hand-authoring a second set of
resource definitions. These schemas support binding generation and qualification, not deployment
on their own.

### Target 2: Bind normalized inputs to resource templates

Generated source-aware field bindings and parameterized resource templates, with Public IP
as the single-resource pilot. Existing customization supplies normalized values; the bindings
place them into Bicep resource fields, and Bicep compilation produces the ARM template.
Selected checks cover omission/null handling and secure parameters.

**Achieved:** a normalized-input-to-template path that preserves customization's value construction.
Bounded Public IP CLI/PowerShell live validation and selected API/template comparisons provide
evidence for this target. This does not establish complete runtime parameter validation.

### Target 3: Compose and deploy a multi-resource command

Reused current VM customization inputs and generated bindings to compose a five-resource
Windows VM deployment. The live flow compiled and deployed the template, read back the VM,
and verified cleanup. Selected VM API/template comparisons provide additional parity evidence.

**Achieved:** command-level resource composition and a successful end-to-end template deployment.
Existing-NIC and existing-network variations are qualified offline; the demonstrated live entry
point supports the five-all-new Windows case.

#### Implemented VM-create flow

We first generate the selected resource schemas and input bindings from TypeSpec. At runtime,
a standalone planner runs current AzCLIPS VM customization. It permits selected image-metadata
reads, captures the five intended resource writes, and supplies planned dependency responses
without forwarding those resource writes.

```text
Current VM-create inputs
          |
Existing customization (planning; resource writes blocked)
          |
Normalized resource inputs + references
          |
Template composer + generated bindings
          |
          +--> Bicep --> Bicep compiler --> ARM template
          |
          +--> Actual parameter values (memory only)

ARM template + parameters
          |
Azure CLI deployment --> VM readback --> Verified cleanup
```

The deployment contains five top-level resources: VM, NIC, NSG, Public IP, and VNet. The subnet
is inside the VNet declaration. The composer replaces known resource IDs with symbolic
references so ARM can order creation.

The live template is composed from the current normalized inputs, not copied from an offline
example. Resource reuse and optional fields can change the declarations and parameter shape.
The demonstrated live entry point supports the five-all-new Windows case; reuse variations
are qualified offline.

Planning forwarded zero resource mutations. Provisioning then used a standard Azure CLI ARM
deployment, not the installed CLI's VM-create implementation. The successful live run included
VM readback and confirmed deletion of its owned resource group. Actual deployment parameter
values, including the password, stayed in memory.

## Conclusion

**The POC achieved all three targets for the selected cases:** TypeSpec-derived resource schemas,
input-bound resource templates, and command-level multi-resource composition. Together, they
connect existing customization to ARM deployment without duplicating command policy in Bicep.
`typespec-bicep` supplies the core resource-schema conversion; our work connects those schemas
to command inputs, resource composition, and execution.

It does **not** yet establish a general production backend. The remaining work is:

- **Broader coverage:** generalize mutation-free planning and prove more command options,
  resource types, and live create/reuse combinations.
- **Stable template reuse:** the live flow still composes and compiles per run. Reusing
  precompiled templates needs a stable contract for optional, absent, and null fields.
- **Early input validation:** current live Bicep compilation checks the template, not actual
  runtime parameter values. It does not prove all ranges, nested values, or cross-field rules;
  ARM and resource-provider checks still apply at deployment time.
- **Product integration and supported tooling:** preserve normal command waiting, errors, and
  output; qualify the dependency combination and make preparation reproducible.

The next step is to turn these bounded flows into a reusable, validated command backend,
not assume that one successful deployment establishes support for every create command.

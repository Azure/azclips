---
title: Bicep create POC
description: Design, dependency usage, POC achievements, and conclusions for template-backed resource creation.
---

# Bicep create POC

This POC explores using TypeSpec-derived resource contracts and Azure Resource Manager (ARM)
deployments as an alternative way to execute resource-create commands. The key idea is to
reuse existing command customization, rather than rewrite its decisions in Bicep.

## Design

Keep command behavior in one place, and allow the same prepared resource inputs to feed
either direct resource APIs or a template deployment:

```text
                       Command inputs
                             |
                   Shared customization
                             |
           Normalized resource inputs + references
                    /                    \
            API processors          Template composer
                    |                    |
              Resource APIs        Bicep -> ARM deployment
                    \                    /
                   Readback and command output
```

The responsibilities are:

1. **Resource contracts:** derive selected resource fields and types from Azure API TypeSpec
   models at explicit API versions.
2. **Shared customization:** retain defaults, lookups, naming, nested value construction, and
   create/reuse decisions. For example, customization turns a VM size option into
   `hardwareProfile.vmSize`; TypeSpec does not make that command decision.
3. **Input bindings:** map customization-produced resource inputs to template fields.
   Preserve the difference between absent, null, and empty values, and identify sensitive inputs.
4. **Composition:** connect the resources selected by the command. New resources become
   deployment declarations; existing resources remain references. A command-specific composer
   supplies the relationships that resource schemas alone cannot infer.
5. **Execution:** compile Bicep into ARM JSON, supply actual parameter values, deploy, and
   read back the result. ARM handles provisioning dependencies; the command layer still owns
   its user-facing waiting, error, and output behavior.

**Generate field placement; keep value construction and command policy in customization.**
The aim is to avoid maintaining a second implementation of command behavior for templates.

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

The POC demonstrates selected parts of this architecture without changing normal product commands.

| Area | Achieved result |
| --- | --- |
| Resource schemas | Generated selected Public IP and VM-related resource schemas from TypeSpec. |
| Input bindings | Connected customization-produced inputs to template fields, with selected checks for omission/null handling and secure parameters. |
| Composition | Generated multi-resource VM deployments, plus offline examples using an existing NIC or existing network dependencies. |
| Public IP validation | Collected bounded live evidence for CLI and PowerShell paths. |
| API/template comparison | Compared selected API-backed and template-backed results for Public IP and VM workflows. |
| Live VM deployment | Exported current Windows VM customization inputs, composed and compiled a deployment, created the VM through Azure CLI, read it back, and verified cleanup. |

### Implemented VM-create flow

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

**The POC demonstrates feasibility for the selected cases:** TypeSpec-derived resource contracts
can connect existing customization to ARM deployment without duplicating command policy in
Bicep. `typespec-bicep` supplies the core resource-schema conversion; our work connects those
schemas to command inputs, resource composition, and execution.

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

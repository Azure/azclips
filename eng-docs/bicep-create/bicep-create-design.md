# Bicep-backed create command design

This is an incremental production-design record, separate from the
[POC evidence report](bicep-create-poc-design.md). It records reviewed decisions,
their reasoning, and remaining qualification work; it does not claim that the
production integration is implemented.

## Decision 4: Build-time generation and runtime Bicep composition

**Decision:** process TypeSpec and generate reusable resource metadata and bindings
at build time. At command execution, template-native customization selects the
resources, references, and values; compose parameterized Bicep, compile it to ARM
JSON, and submit one deployment with separate parameter values.

Prefer a pinned in-process Bicep compiler integration through `Azure.Bicep.Core`,
subject to host compatibility and dependency qualification. This avoids launching
an external compiler without replacing Bicep compilation with our own ARM
expression and template-composition engine.

```text
Build time
  TypeSpec -> existing IR + deployment metadata -> resource schemas/bindings

Command execution
  Inputs -> template-native customization
         -> selected resources + references + parameter values
         -> parameterized Bicep composition
         -> pinned Bicep compiler
         -> ARM JSON + separate parameter values
         -> one ARM deployment -> readback/output
```

### Why Bicep rather than direct ARM JSON composition

VM create can select different resource sets: all-new networking, an existing
subnet with a new NIC, or an existing NIC. Bicep lets us express the selected
resources and their relationships without manually merging precompiled ARM files.

The compiler provides symbol resolution, ARM expression generation, resource
parent/name translation, dependency inference from symbolic resource references,
type checking against available resource schemas, and lowering of conditions and
loops. Reusing these facilities reduces the composition machinery we must own.
ARM, not the compiler, executes the resulting resource dependency graph.

| Alternative | Reason not selected as the general composition strategy |
| --- | --- |
| Complete precompiled template variants | Require managing variants or conditional templates as resource sets and optional fields change. Fixed cases may still use them where useful. |
| Runtime composition of compiled ARM assets | Makes us responsible for preserving parameter, expression, resource identity, scope, and dependency semantics across assembled assets. |
| Runtime Bicep composition | Selected: delegates language-level processing to the Bicep compiler, at the cost of a compiler dependency and compilation overhead. |

### Responsibilities that remain ours

- Customization owns create/reuse choices, names, scopes, defaults, preparatory
  reads, derived values, and the intended resource relationships. The compiler
  cannot discover these policies from an API workflow or arbitrary ID strings.
- Composition expresses those relationships using resource references and
  appropriate existing-resource references. It must not infer ownership merely
  from a resource declaration.
- Actual values, especially secrets, remain separate deployment parameters rather
  than being interpolated into generated Bicep or written to diagnostic logs.
- Generated validation, command-specific checks, and end-to-end tests still cover
  actual inputs and resulting resource behavior. Successful compilation alone
  does not validate every runtime value or prove API/template compatibility.
- Command execution owns deployment submission, waiting, cancellation, errors,
  readback, and output. This decision does not require a common API/template
  planner or change the separately discussed command-replacement approach.

### Qualification and operational constraints

- Pin the compiler and resource catalogue together. Generated TypeSpec-derived
  schemas support our bindings and checks; the compiler uses its own catalogue.
- Keep TypeSpec processing and its Node.js toolchain out of command execution.
- Package required compilation assets for offline use; do not rely on runtime
  remote module restoration or implicit downloads.
- Inspect compiler diagnostics, not only process exit or emission success.
  Preserve the POC qualification rule that compiler warnings and errors block
  qualification.
- `Azure.Bicep.Core` is public but explicitly unsupported as a stable SDK; upstream
  reserves the right to make breaking changes. Isolate it behind a narrow internal
  compilation boundary and qualify upgrades.
- The evaluated package, `0.49.2`, targets .NET 10. Verify actual CLI and PowerShell
  host compatibility, dependency loading, compilation parity with the pinned CLI,
  latency, memory use, and concurrent invocation behavior before production use.
- The current POC invokes the Bicep CLI through Node.js. In-process compilation is
  a selected integration direction, not an already completed POC capability.

Sources: [Bicep dependency handling](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/resource-dependencies),
[NuGet support warning](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/install#install-the-nuget-package),
and [evaluated compiler package](https://www.nuget.org/packages/Azure.Bicep.Core/0.49.2).

## Next open decisions

5. **Planning without provisioning and handling service-generated values.** Define
   what template-native customization can determine before deployment, how it
   expresses values available only during deployment, and where preparatory reads
   or an explicit unsupported boundary are needed. Do not assume intercepted HTTP
   calls and synthetic responses are the production planning contract.
6. **Resource ownership, partial failure, and cancellation.** Define create,
   update, and reuse semantics and any recovery policy; demo resource-group
   cleanup is not product rollback behavior.
7. **API/template compatibility and rollout.** Define command-level acceptance
   evidence, permissions, defaults, output, waiting, and replacement criteria.

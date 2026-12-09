# Bicep-backed create command design

This is an incremental production-design record, separate from the
[POC evidence report](bicep-create-poc-design.md). It records reviewed decisions,
their reasoning, and remaining qualification work; it does not claim that the
production integration is implemented.

## Scope

This design defines the framework and execution model for Bicep-backed create
commands. Replacing existing API-backed create commands is not a goal. Command
migration choices, replacement acceptance criteria, and rollout policies belong
to separate work, not an additional decision required by this design.

Generated resource coverage, parameter binding, validation, and deployment
correctness remain in scope independently of any command-replacement effort.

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
  planner or replacement of existing API-backed commands.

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

## Decision 5: Prepare the deployment without provisioning

**Decision:** template-native customization directly constructs the intended
deployment before provisioning begins. Preparation may perform read-only lookups,
but must not issue resource writes. The POC's HTTP-write interception and synthetic
responses are not the production planning contract.

Handle required values according to when they are available:

| Value category | Example | Handling |
| --- | --- | --- |
| Known before deployment | Inputs, selected names, resource IDs | Compute in customization and bind to the template. |
| Discoverable through reads | Image metadata, existing-resource properties | Allow preparatory reads without provisioning. |
| Available only during deployment | A new resource's system-assigned identity `principalId` | Use Bicep resource references or deployment expressions where supported. |

This keeps command policy explicit while allowing ARM to resolve supported
deployment-time values and provision dependent resources in order. Customization
must express the relationship; the compiler cannot infer the policy from an
arbitrary value or reconstruct an API workflow.

If a value available only after provisioning is needed to choose the deployment's
resource set or run imperative customization, that workflow requires explicit
qualification. If it cannot be expressed safely in the selected single-deployment
design, identify it as unsupported rather than inventing a value or silently
switching to staged/API writes. Supporting staged execution would require a
separate design decision.

Preparatory reads do not guarantee that existing resource state will remain
unchanged until deployment. Runtime validation, permissions, and service checks
still apply.

## Decision 6: Keep resource identities stable across retries

**Decision:** a retry of the same intended deployment must preserve each
resource's identity: scope, resource type, and name. This includes dependency
resources whose names the user did not supply.

- Prefer deterministic default names derived from stable command inputs, such as
  the target resource identity and the dependency's role.
- If a name requires randomness, resolve it once and pass the resolved name as an
  explicit deployment parameter. Reuse that value on later attempts.
- Do not derive resource identities from a changing deployment name, timestamp,
  or freshly evaluated random default. A deployment history name may change
  without changing resource identities.
- A retry after restarting the command or process must recover the earlier
  resolved identities or receive them explicitly; it must not silently generate
  replacements and treat them as the same deployment.

### Why the same template is not sufficient

An explicitly declared ARM resource needs a name or name expression, but
customization or template defaults can generate it. For example, an omitted
parameter with a `newGuid()` default is reevaluated on a new deployment attempt.
Even `uniqueString()` produces a different name when its seed changes.

If a NIC succeeds and the VM fails, a later attempt with a different NIC name
creates another NIC. Incremental mode does not delete the first one merely
because it is absent from the later template. Stable identities avoid this
particular source of duplicate or orphaned resources.

This decision does not introduce automatic retries, a general recovery-state
store, or a rollback policy. Any retry facility must meet this identity contract.
Stable identities are necessary, not sufficient, for safe retries: resource
providers may reapply configuration, and provider-generated artifacts still need
command-specific qualification.

Qualification should cover a partial failure followed by a retry, including
omitted dependency-name inputs, and verify that the resolved resource identities
remain unchanged.

Sources: [Bicep name generation pattern](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/patterns-name-generation),
[`newGuid()` redeployment behavior](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/bicep-functions-string#newguid),
and [incremental deployment behavior](https://learn.microsoft.com/en-us/azure/azure-resource-manager/templates/deployment-modes#incremental-mode).

## Decision 7: Incremental deployment without generic rollback

**Decision:** use incremental deployment from the first attempt and on any
redeployment. On failure, surface deployment and resource-level errors and leave
partial successes in place rather than introducing generic automatic rollback or
cleanup.

- Customization explicitly selects resources to create or update and existing
  resources to reference. A reference or template declaration alone does not
  establish ownership or permission to delete a resource.
- Do not automatically delete successful resources or referenced/pre-existing
  dependencies as a generic failure response. Preserve established
  command-specific cleanup where applicable; demo resource-group cleanup is not
  product rollback behavior.
- Distinguish stopping the local wait from cancelling the ARM deployment.
  Stopping the wait does not imply that provisioning has stopped in Azure.
  Explicit ARM cancellation is a separate action and is not rollback: partially
  provisioned resources may remain.
- Do not silently fall back to API provisioning after deployment writes begin.
- Any later retry must satisfy Decision 6's resource-identity contract. This
  decision does not introduce automatic retries.

Incremental deployment creates or updates declared resources without deleting
other resources merely because they are absent from the template. It is not a
transaction or a property-level patch; reapplying a declared resource can reset
omitted properties according to the resource provider's behavior.

The inspected legacy template-backed create paths use incremental deployment and
surface failures without general resource rollback. Some commands have targeted
cleanup, so this design preserves those explicit behaviors rather than imposing
a universal cleanup policy.

Sources: [deployment modes](https://learn.microsoft.com/en-us/azure/azure-resource-manager/templates/deployment-modes),
[ARM deployment cancellation](https://learn.microsoft.com/en-us/rest/api/resources/deployments/cancel?view=rest-resources-2025-04-01),
[legacy CLI VM deployment](https://github.com/Azure/azure-cli/blob/cca7474e4aeaeb9ea9b666cf7a6f95dbcaf69a74/src/azure-cli/azure/cli/command_modules/vm/custom.py),
and [legacy PowerShell Service Fabric deployment](https://github.com/Azure/azure-powershell/blob/17f8c7ffad7dda8bb7a6de27d056cb134cefbee7/src/ServiceFabric/ServiceFabric/Commands/NewAzureRmServiceFabricCluster.cs).

## Remaining qualification work

- Qualify the pinned in-process compiler in the CLI and PowerShell hosts,
  including offline assets, dependency loading, diagnostics, performance, and
  concurrency.
- Verify generated resource coverage and actual parameter values through
  validation, composition, compilation, deployment, and readback. Compilation
  alone is insufficient evidence.
- Exercise new/existing dependency choices, partial failures, retry-stable
  identities, and the distinction between local wait cancellation and ARM
  deployment cancellation.

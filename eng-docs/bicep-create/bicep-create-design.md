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

## Decision 1: Resource contract, existing IR, and capability gate

**Decision:** the selected TypeSpec API version defines the expected
resource-create contract. Reuse the existing codegen IR and add missing reusable
TypeSpec-derived metadata there, rather than introducing a parallel API model.

`typespec-bicep` generates resource-type schemas from TypeSpec. These schemas are
derived artifacts used by our tooling, not an independent source of truth. The
pinned Bicep compiler uses its own resource catalogue; generating a schema does
not automatically install it into that catalogue. Qualify the generation and
compilation toolchains together. Azure remains the runtime authority for service
acceptance.

### Resource capability gate

The gate answers:

> For a resource type and selected API version, can the template toolchain
> represent every writable create-request attribute in the API contract?

```text
API create contract in enriched IR
             |
             v
typespec-bicep schema coverage
             |
             v
Generation mapping and pinned compiler compatibility
             |
             v
ARM representation preserves all writable create attributes
```

- Audit the complete contract, not just fields observed in command fixtures.
- Verify correspondence using source identity, not guessed property names.
  Explicitly map resource identity and scope inputs; they need not appear as
  request-body fields. Exclude response-only attributes.
- Traverse nested objects, arrays, dictionaries, unions, nullability, and relevant
  constraints. The template path must not narrow supported API inputs.
- Check that generation preserves attributes into the ARM representation and
  that the pinned compiler supports that representation without diagnostics.
- Fail qualification on missing fields, unexplained field loss, unsupported
  constructs, or compiler diagnostics. Never silently change API versions to
  obtain compatibility.

This is a coverage/superset check, not a requirement for byte-identical schemas.
`PASS` establishes resource-schema capability, not customization correctness or
service acceptance. `FAIL` identifies missing, narrowed, dropped, or unsupported
attributes. `UNKNOWN` means coverage is unproven and also blocks eligibility.

Command parameter tests remain necessary behavioral evidence, but compilation
of a few examples cannot replace this full-contract resource capability gate.

### Qualification inputs and refresh

Run the gate at build time for a resource type, concrete API version, and pinned
toolchain combination, not merely for a TypeSpec file that compiles.

- Resolve the ARM resource registration, create operation, request model,
  resource identity, and scope unambiguously. Legacy declarations are not
  categorically excluded; correctly registered legacy/generic resources can
  qualify. Modern declaration syntax alone does not establish eligibility.
- Check preservation from the source contract through IR, generated bindings,
  resource schemas, and compiled ARM. Compare with the pinned compiler catalogue
  as an additional cross-check, not an independent proof of source preservation.
- Report the selected resource/version, source/toolchain pins, failing stage,
  and affected property paths. Classify absent fields separately from incorrect
  visibility, requiredness, nullability, or constraint propagation; each can
  block qualification. Do not normalize a demonstrated bug away to award PASS.
- Refresh qualification when the specification, relevant IR or generation logic,
  compiler, or resource catalogue changes. Unknown or silently widened types
  cannot substitute for demonstrated contract support.

Regression cases must include nested-name visibility/requiredness defects and
loss of numeric bounds on nullable properties. Reject unsupported selected
constructs and unexplained catalogue disagreements; byte-identical schemas are
not required.

## Decision 2: Template-native customization owns command intent

**Decision:** derive supported facts confidently available from TypeSpec into
IR; customization supplies the command policy and relationships that cannot be
confidently derived.

TypeSpec-derived metadata describes resource contracts and explicit
relationships. It cannot generally determine a command's defaults, resource
selection, create/reuse policy, or intended resource composition.

API-based and template-based customization are alternative implementations of
command behavior, not necessarily two executors beneath shared orchestration:

| API-based customization | Template-based customization |
| --- | --- |
| Builds request models and fills fields from inputs and derived values | Selects resources and fills template values from inputs and derived values |
| Expresses dependencies through calls, returned values, and control flow | Expresses dependencies through resource references and deployment relationships |
| Executes resource operations through API calls | Submits one deployment for the selected resources |

Do not require a universal backend-neutral planner, refactoring of existing API
customization, permanent dual-backend support, or a backend-selection flag.
Reusable metadata, models, and suitable helpers can still be shared. This
architectural distinction does not require replacing any existing command.

### Create versus reference

Customization explicitly decides whether each dependency is created with the
required values or referenced using an existing resource identity. Composition
must express that choice; supplying an ID does not automatically make ARM skip a
declared resource.

Static resource descriptions belong in IR. Invocation-specific identities,
normalized values, selected resources, and references belong to the command's
deployment input. Composition must not independently invent defaults or
reinterpret command policy.

Decisions 4 and 5 refine this boundary: compose Bicep dynamically from that intent
and allow preparatory reads without provisioning writes. One deployment means
one resource-deployment submission, not literally one HTTP request; lookups,
polling, and readback may still be necessary.

### Typed composition and HTTP/template model correspondence

Customization developers populate typed resource inputs and connect resources
through handles/references. The composition API owns Bicep syntax and parameter
binding; customization does not interpolate raw values into Bicep source.
Generate reusable resource inputs from the existing IR, not one model per
complete deployment variant or a separately maintained resource schema.

HTTP and template models are projections of the same selected create contract.
Preserve every writable property's meaning, underlying value type, structure,
requiredness, nullability, constraints, and omitted-versus-supplied semantics.
Keep ordinary payload structure aligned where practical and map using source
identity and wire paths, not coincidental C# property names or flattened aliases.

| Concern | HTTP projection | Template projection |
| --- | --- | --- |
| Resource values | Concrete request values | Concrete values or typed deployment-time expressions |
| Resource name and parent/scope | URI parameters and request context | Resource name, parent, scope, and deployment context |
| API version | Operation/query metadata | Qualified resource-type version |
| Transport inputs | Headers and other HTTP framing | Explicitly mapped protocol handling or an unsupported result; never silently discarded semantics |
| Relationships | Resolved identities supplied to individual operations | Existing-resource references or handles to resources in this deployment |

Exclude response-only fields from both writable-create projections even when an
HTTP class is shared with responses. Reuse existing request models where they
fit; generate template-specific projections where symbolic values require them.
The exact C# wrapper/builder shape remains an implementation detail. Shared
contract validation does not require identical C# types, and representational
differences must not excuse missing fields or lost constraints.

## Decision 3: Shared contract validation with template-specific checks

**Decision:** use one reusable input-contract validation implementation for API
and template paths, based on the same enriched IR metadata. Keep additional
template-specific checks in a separate phase. Customization retains
command-specific policy; leave rules outside the machine-readable contract to
the deployment backend and resource provider.

| Owner | Responsibility |
| --- | --- |
| Shared contract validation | Machine-readable types, nested structures, requiredness, nullability, ranges, lengths, patterns, collections, literals, fixed/extensible enum semantics, and unions |
| Customization | Additional command-specific checks and policy, consistent with intended command behavior |
| Reusable read-only preparation | Existing-dependency verification and metadata reads required by the command, as refined in Decision 5 |
| Template-specific checks | Qualified resource/API/toolchain combinations, supported scopes and composition, parameter/reference bindings, and compiler diagnostics |
| Deployment backend and resource provider | Rules absent from TypeSpec, including availability, quota, permissions, and current service state |

Validate actual concrete values after customization/defaulting, not just the
original CLI or PowerShell arguments. For an API workflow, validate each outgoing
request after its values are finalized; template execution validates the resource
values prepared for deployment. Sharing this checker does not require a shared
orchestration planner or refactoring all API customization.

Preserve omitted versus explicit `null`, and do not silently drop, coerce, or
replace invalid values. Validate sensitive values without exposing them in
errors or logs. Extensible enums must continue to accept values beyond their
documented members. Customization and template-specific checks must not
duplicate ordinary declarative contract rules.

Deployment-time expressions are not concrete values. Validate their types,
bindings, and supported expression forms without pretending to have checked
their future resolved values. Required constraints must be enforceable through
shared logic, generated templates, or the deployment backend; otherwise report
the limitation during qualification rather than silently skipping the rule.

### Current implementation versus the selected design

The current C# generator emits typed scaffolding, nullable annotations, and enum
value documentation, not comprehensive recursive request validators. CLI
metadata and PowerShell attributes provide some surface checks; these do not
validate every value later populated by customization. Source constraint
extraction and deployment facets already provide reusable metadata for the
Bicep tooling, not an automatically invoked C# runtime checker.

The shared validator is therefore a framework enhancement, not existing
functionality to assume is present. Reuse and extend the current metadata rather
than hand-writing duplicate validators. The precise generation/accessor mechanism
still needs implementation and tests, including any API-visible validation
changes.

Implementation evidence: [model emission](../../toolkit/packages/generator/src/Generation/Generators/ModelGenerator.cs),
[type mapping](../../toolkit/packages/generator/src/Generation/IrTypeMapper.cs),
and [constraint extraction](../../toolkit/packages/typespec-emitter/src/constraints.ts).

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
         -> shared contract validation + read-only reference preflight
         -> parameterized Bicep composition
         -> pinned Bicep compiler
         -> template-specific checks
         -> ARM JSON + separate parameter values
         -> one ARM deployment -> mode-specific legacy-compatible result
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

### In-process compiler production-readiness gate

| Area | Required qualification evidence |
| --- | --- |
| Host compatibility | Compile inside the actual CLI and each supported PowerShell host, not just a standalone probe. |
| Dependency loading | Required assemblies load without conflicting with host or extension dependencies. |
| Compilation correctness | Representative inputs produce semantically equivalent ARM and corresponding diagnostics with the pinned Bicep CLI and in-process compiler. |
| Offline operation | Required compiler/catalogue assets are packaged and compilation requires no runtime downloads or remote restoration. |
| Reliability | Repeated and concurrent invocations, cancellation, and diagnostic failures behave correctly. |
| Performance | Measure cold/warm latency and memory for Public IP and VM compositions; set measurable acceptance budgets from those baselines. |

This gate is not yet passed. If it fails, explicitly revisit hosting or packaging
rather than silently substituting an execution path. Preserve the existing
warning/error qualification rule when evaluating compilation parity.

Sources: [Bicep dependency handling](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/resource-dependencies),
[NuGet support warning](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/install#install-the-nuget-package),
and [evaluated compiler package](https://www.nuget.org/packages/Azure.Bicep.Core/0.49.2).

## Decision 5: Prepare the deployment without provisioning

**Decision:** template-native customization directly constructs the intended
deployment before provisioning begins. Preparation is read-only, with mandatory
preflight checks of known existing-resource dependencies before provisioning
writes. The POC's HTTP-write interception and synthetic responses are not the
production planning contract.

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

### Invocation preflight and capability boundaries

Build-time resource qualification does not prove that every invocation or
workflow is supported. Before provisioning, check the selected resources,
bindings, scopes, and requested semantics against qualified capabilities.
Reject unsupported or unproven composition with a specific explanation. Do not
drop an option, substitute weaker semantics, or silently switch to staged/API
provisioning. Examples requiring explicit qualification include atomic HTTP
preconditions, local artifact uploads, and imperative key-generation actions.

| Dependency/value | Preflight handling |
| --- | --- |
| Known existing-resource dependency | Read it to confirm existence and obtain compatibility properties required by command policy. |
| Resource created in this deployment | Validate its declaration and references; do not require it to exist beforehand. |
| Deployment-time expression | Validate its type/binding and supported use; resolved-value checks occur when that value becomes available. |

Use declared resource dependencies, not arbitrary strings that happen to look
like IDs. Reuse command preparation/read helpers across API and template paths
where applicable, and reuse a metadata read when it already verifies a
dependency. These checks are distinct from pure contract validation and from
the template-specific composition checks.

- A not-found result for a dependency selected as existing is an error. Create
  it only when customization has explicitly chosen an applicable create/reuse
  policy; the framework must not silently reinterpret the reference.
- An authorization failure means verification was unauthorized, not that the
  resource is absent. Required preflight reads therefore need read permission.
- Surface other read failures; do not proceed as though verification succeeded.

ARM preflight is best effort, not an all-references-before-all-writes guarantee.
A deployment can create resources and then fail when a later reference,
expression, or resource operation is evaluated. Even a separate ARM Validate
call does not eliminate this possibility. Our reads reduce avoidable partial
deployments, but state can change afterward; runtime authorization, service
validation, and Decision 7's partial-failure policy still apply.

Sources: [ARM preflight limitations](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/deploy-preflight#limitations),
[documented partial deployment from a missing reference](https://learn.microsoft.com/en-us/azure/azure-resource-manager/troubleshooting/quickstart-troubleshoot-arm-deployment#fix-deployment-error),
and [resource IDs do not verify existence](https://learn.microsoft.com/en-us/azure/azure-resource-manager/troubleshooting/error-not-found#solution-2-set-dependencies).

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

## Decision 8: Legacy-compatible results and native execution modes

**Decision:** prioritize compatibility with each corresponding legacy Azure CLI
and Azure PowerShell command. Inspect each surface, parameter set, and execution
mode rather than assuming raw resource GET output is the command contract.
This is a framework output requirement, not a command-replacement policy.

For normal waited execution, submit the deployment, wait for its result, and
perform the reads/output shaping needed for the command's declared result.
Reuse generated HTTP read processors where appropriate and read only what that
result requires. A GET response is not automatically equivalent to a create
response or a legacy customization's output.

- Verify field names/types, nesting, collections, omitted/null behavior, derived
  fields, relevant CLI output projections, and PowerShell object types.
- Preserve operation responses, transformed results, or no output when that is
  the legacy behavior; do not force every command to return a resource object or
  ARM deployment object.
- Shared internal results may feed different CLI and PowerShell shaping.
  Add focused compatibility tests and explicitly review unavoidable differences.
- Use deployment outputs for identities or other values required by the command,
  not to expose all dependencies or sensitive values indiscriminately.
- If provisioning succeeds but result retrieval fails, report those stages
  separately, with safe deployment/resource identifiers for diagnosis. Do not
  label provisioning as failed or automatically redeploy to recover output.

### Execution and validation modes

ARM deployments already provide asynchronous long-running operations. Reuse that
mechanism and existing host integration rather than building another execution
engine or a client-side background worker just to keep Azure provisioning.

| Mode | Framework behavior |
| --- | --- |
| Normal execution | Preflight, submit, wait using ARM operation status, then produce the legacy-compatible result. |
| CLI no-wait, where supported | Preflight and submit, then return according to the legacy command; ARM continues without a local worker. |
| PowerShell job, where supported | Use the host job mechanism for the command workflow. ARM supplies the deployment operation, not a PowerShell job object. |
| Legacy validation-only mode | Perform read-only preparation/composition and ARM Validate as required by that mode; return the legacy-compatible result without provisioning. |
| PowerShell WhatIf | Preserve the command's ShouldProcess behavior; do not automatically substitute an ARM what-if change preview. |
| Deployment change preview | Use ARM what-if where that is the intended command behavior. |

Verify return timing, outputs, and immediate versus deferred errors for each
supported legacy mode; do not invent one common asynchronous result shape.
Preflight must precede provisioning writes, but for a background job it can run
inside the job. Stopping local waiting remains distinct from cancelling the ARM
deployment, as in Decision 7.

Normal creates do not unconditionally issue an additional ARM Validate request.
ARM validates during deployment submission, and another validation round trip
does not guarantee success. Add a separate request where legacy validation-only
behavior or demonstrated command-specific checking requires it; mandatory local
and existing-dependency preflight remains unchanged.

Sources: [ARM deployment operation](https://learn.microsoft.com/en-us/rest/api/resources/deployments/create-or-update?view=rest-resources-2025-04-01),
[asynchronous ARM execution](https://learn.microsoft.com/en-us/azure/azure-resource-manager/management/async-operations),
and [validation/preflight](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/deploy-preflight).

## Implementation and qualification checklist

These are pending production tasks, not claims about completed POCs. Compiler
host qualification and collection of legacy-output baselines can begin
independently of generator implementation. Production execution depends on
qualified contracts, the compiler-host gate, shared validation, and preflight.

### Contracts, projections, and resource qualification

- [ ] Reuse/extend existing IR metadata for complete writable create contracts,
  identity/scope mappings, source correspondence, constraints, and provenance.
- [ ] Generate HTTP/template input projections and typed bindings from that
  contract, preserving omitted/null semantics and supporting symbolic values
  without a parallel hand-maintained schema or universal orchestration planner.
- [ ] Implement the build-time PASS/FAIL/UNKNOWN gate with property/stage
  diagnostics and invalidation on relevant source/toolchain changes.
- [ ] Exercise legacy/generic declarations, nested naming metadata, nullable
  numeric bounds, collections, dictionaries, and fixed/extensible enums.

### Compiler-host qualification

- [ ] Load and compile in the actual CLI and supported PowerShell hosts, checking
  dependency compatibility and packaged offline assets.
- [ ] Compare ARM semantics and diagnostics with the pinned CLI for Public IP
  and representative VM compositions, including invalid inputs.
- [ ] Exercise repeated/concurrent compilation and cancellation; establish
  cold/warm latency and memory baselines, then define and verify budgets.

### Shared validation and read-only preflight

- [ ] Implement and invoke shared contract checks on finalized API request and
  template resource values, using common rules and generated access/bindings.
- [ ] Test nested constraints, requiredness, omission/null, enum extensibility,
  symbolic-value handling, and safe errors for sensitive inputs.
- [ ] Verify known existing dependencies before writes, reuse required metadata
  reads, and distinguish missing, unauthorized, and other failed reads.
- [ ] Reject unsupported invocation semantics and unqualified scopes/bindings
  before provisioning, without probing same-deployment resources for existence.

### Composition, execution, and output

- [ ] Compose parameterized Bicep from generated inputs and references; verify
  complete field/constraint preservation and keep actual values out of source.
- [ ] Exercise create/reference combinations, including a new subnet in an
  existing VNet, and repeated resources where those capabilities are claimed.
- [ ] Reuse ARM submission/polling and host execution modes without introducing
  implicit API fallback, rollback, or an unconditional extra Validate call.
- [ ] Capture each selected legacy command's output/mode contract and test
  surface-specific shaping, including operation/no-output cases where relevant.
- [ ] Distinguish provisioning failures from successful deployment followed by
  readback/output failure, with safe diagnostic identifiers.

### End-to-end qualification

- [ ] Verify actual parameter values through validation, binding, compilation,
  deployment, and command output; compilation alone is not sufficient.
- [ ] Exercise missing existing dependencies with no provisioning writes, partial
  failures and retry-stable identities, and local-wait versus ARM cancellation.
- [ ] Verify claimed async/validation/preview modes against legacy behavior and
  keep this production evidence separate from the historical POC report.

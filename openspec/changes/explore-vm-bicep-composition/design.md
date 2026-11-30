## Context

See [proposal.md](proposal.md) for the third POC target. Public IP established a single-resource schema/binding path and default-off execution fixture, not a general composition engine.

The initial source trace shows:

- [NewVMProcessor_Orchestrator.cs](../../../src/Extensions/Compute/Customization/NewVMProcessor_Orchestrator.cs) normalizes tags/storage/authentication, resolves image metadata and security policy, chooses existing NICs or creates a NIC, then delegates VM creation. Its final output hook retrieves and enriches the VM.
- [NewNetworkInterfaceProcessor_Orchestrator.cs](../../../src/Extensions/Compute/Customization/NewNetworkInterfaceProcessor_Orchestrator.cs) resolves new/existing/disabled NSG and Public IP choices, resolves or creates a VNet/subnet, creates dependencies and submits the NIC.
- Subnet selection supports an ID, a name in an existing VNet, reuse of a default/first subnet, or VNet creation with subnet definitions. These are command policies, not consequences of the VM resource schema.
- Compute currently uses its own atomic [NewVMProcessor.cs](../../../src/Extensions/Compute/Processors/NewVMProcessor.cs) and network processors. Do not assume their command properties are already canonical TypeSpec identities. The VM processor targets `2025-11-01`; the inspected network lookup paths use `2025-05-01`. These observations are not source/compiler qualification.
- The Public IP [template generator](../../../toolkit/tools/typespec-bicep/generate-template.mjs) explicitly accepts one resource type and a limited optional-root-field design. Its source/binding/asset checks cannot simply be relaxed to obtain a multi-resource result.

No VM schema extraction, composed-template compilation or VM live validation has yet been performed for this target.

## Goals / Non-Goals

**Goals:**

- Determine whether a bounded existing VM workflow can be represented as generated declarations plus an explicit composition recipe.
- Identify which command-to-atomic-input transformations remain customization and which structural mappings can be generated.
- Produce reproducible offline evidence, or explicit blockers, before recommending a runtime implementation.

**Non-Goals:**

- Inferring a complete VM workflow from API schema relationships alone, replacing all customization, or claiming all VM options work.
- Regenerating/building all Compute/Network C#, fixing unrelated generation collisions or upgrading product toolchains.
- Implementing a product execution framework, changing the existing Public IP fixture, deploying resources, changing roles or storing real credentials.

## Decisions

### 1. Inventory workflow policy before choosing a POC topology

Classify each step as pure normalization/defaulting, read-only service lookup, resource create/update/reference, or output enrichment. Trace existing tests for representative Linux/Windows authentication, image/security decisions, network defaults and resource reuse.

Candidate topology, subject to source/compiler coverage and a recorded bounded scenario:

```text
VNet + subnet ----+
NSG -------------+--> NIC --> VM
Public IP --------+
```

The subnet may be an inline VNet property or a separate child declaration; select one representation based on source bindings and existing body semantics, never declare it twice. NSG/Public IP optionality and existing references are explicit recipe choices. Do not infer a separate disk resource from the VM's managed-disk settings.

The selection gate records one concrete VM/image/authentication scenario, created versus referenced resources, exact versions and excluded options. Unsupported branches remain documented, not silently mapped to a different topology.

**Alternative rejected:** start with a handwritten VM template and claim it proves TypeSpec-derived composition.

### 2. Qualify each resource and mapping independently

Record source repository/revision, selected operation, API version, upstream/toolchain identity, compiler catalogue association and mapping gaps for every selected resource. Different providers/resources may use different API versions; do not impose the Public IP March version across the graph.

Reuse upstream conversion and canonical source-aware bindings where available. For handwritten Compute command inputs, document the adapter from existing normalization to verified atomic source inputs; do not invent source identities or match on property spelling. Track one command input feeding multiple resources, shared tags/location, collections, nested paths and omitted values.

Missing registration, version projection, schema constraints or source correspondence is a blocker or an explicit reviewed restriction. Preserve the completed Public IP audit and pins.

**Alternative rejected:** treat successful single-resource generation or a compiler's built-in VM catalogue entry as proof of the complete mapping.

### 3. Compose generated declarations, not compiled JSON fragments

Evaluate a single Bicep source containing generated resource declarations first. Compare modules only if scope, reuse or compiler constraints justify their extra boundaries. Compile the resulting source as one unit through the existing pinned official compiler discipline.

The composition recipe supplies policy that schema cannot infer: resource instances, names, create/reference/omit modes, normalized input routing and dependency edges. It must not duplicate a second handwritten resource-field schema.

Use symbolic resource references for dependencies created within the graph, including VM-to-NIC and NIC-to-subnet/NSG/Public IP links. A `resourceId()` string alone does not establish a deployment dependency. Validate parameter/symbol namespaces, graph acyclicity, correct scope and no dangling references.

Existing resources are references, not deployment-owned writable declarations. Do not broaden reuse behavior into updates or claim preflight checks eliminate races.

**Alternative rejected:** concatenate compiled ARM JSON, which risks collisions, invalid references, inconsistent provenance and lost dependency semantics.

### 4. Keep command policy and runtime adoption separate

Image/version resolution, OS-specific authentication, security/default rules, new-versus-existing lookups and final VM/network enrichment remain explicit responsibilities. Investigate reuse of their existing helpers without executing resource-mutating orchestration to prepare a template.

Prefer a captured, normalized offline input plan for the first prototype. Whether shared pure helpers or a narrow planning seam should later be extracted is a conclusion of this exploration, not permission to refactor product code now.

Password parameters, if the selected scenario needs them, must compile as secure parameters and never appear as outputs, checked-in parameter values or logged secrets. Use synthetic data or test SSH public-key material for offline evidence.

**Alternative rejected:** assume ARM deployment replaces all customization or returns the current enriched VM command result automatically.

### 5. Require offline evidence before a runtime proposal

The prototype acceptance gate includes:

- Exact selected resource inventory, versions and generated structural binding coverage, with no unexpected resources, group creation or orchestration.
- Zero compiler diagnostics and deterministic compiled output associated with resource schemas, mappings and the explicit recipe.
- Resolved dependency graph/IDs and evaluated normalized body comparisons against independently captured existing atomic request bodies.
- At least one successful multi-resource new-resource case, one existing-reference case, and explicit rejection of unmapped/ambiguous inputs or an invalid graph.
- Preservation of omissions, collection semantics and credential sensitivity. Check no unused/existing dependency becomes writable.
- A feasibility report separating proven behavior, unsupported options, source/compiler limitations and recommended next steps. Compilation alone is not service-parity proof.

Any future fixture/runtime change requires a separate reviewed implementation scope. VM provisioning requires fresh subscription/location/SKU/quota/cost/cleanup authorization; earlier Public IP authorization does not cover it. Incremental deployment is not transactional rollback, and ownership of partially created resources needs an explicit policy.

## Risks / Trade-offs

- **Workflow cannot be inferred from schema** -> Keep a reviewed composition recipe; measure which mappings are generated versus policy-authored.
- **Handwritten Compute inputs lack canonical provenance** -> Trace normalization to verified source inputs; retain unresolved cases as blockers.
- **Cross-provider versions/toolchains differ** -> Qualify and pin each selected source/API; propose any changes rather than silently upgrading.
- **Omission/array handling exceeds the Public IP prototype** -> Capture counterexamples and compare bodies before choosing a generator extension.
- **Reuse or deployment failure changes resource ownership** -> Separate create/reference modes; no automatic deletion or live experiment in this scope.
- **Template success is mistaken for VM parity** -> Report compilation, evaluated bodies, runtime integration and live behavior as independent gates.

## Exploration Sequence

1. Inventory the current workflow and relevant tests without changing it.
2. Qualify resource source/type/mapping coverage; record a bounded topology and prototype design.
3. Build only the isolated offline experiment needed to test composition after that boundary is reviewed.
4. Publish evidence or blockers and request the next runtime/design decision. Keep all existing defaults untouched.

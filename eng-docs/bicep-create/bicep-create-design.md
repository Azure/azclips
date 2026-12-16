# Bicep-backed create command design

**Status:** Agreed design baseline; production implementation and qualification
are pending.

## Summary

AzClips will support create-command implementations that express the intended
resources as typed inputs, compose parameterized Bicep at runtime, compile it
with a pinned Bicep compiler, and submit one incremental ARM deployment.

The selected TypeSpec API create contract remains authoritative. Build-time
generation enriches the existing codegen IR and produces reusable resource
metadata, Bicep source types, input projections, and bindings. Our generated
types drive Bicep source generation; the compiler's catalogue is not an input
to that generation. A resource capability gate verifies complete writable-create
coverage before the selected resource/API/toolchain is eligible for execution.

The proposed compatibility boundary is a pinned stock Bicep distribution with
its bundled Azure catalogue. Qualify our generated artifacts through public
compilation and ARM-output checks, without replacing the catalogue or requiring
its upstream generation history. This boundary and its evidence requirements
are subject to [Bicep-team confirmation](bicep-team-design-review.md).

Template-native customization owns command policy and resource selection.
Shared contract validation and mandatory read-only reference preflight run
before provisioning. ARM executes the resource graph; command and host adapters
preserve the corresponding legacy Azure CLI and Azure PowerShell results and
execution modes.

The [POC evidence report](bicep-create-poc-design.md) documents earlier
feasibility work. It is not evidence that the production framework or its
qualification gates are implemented.

## Goals and non-goals

### Goals

- Preserve the selected TypeSpec create contract's complete writable semantics
  through the shared IR pipeline, including transformed projections, into
  generated inputs, bindings, and the final ARM representation.
- Provide typed, reusable resource composition without requiring customization
  developers to construct Bicep source or ARM expressions manually.
- Share machine-readable input-contract validation between API and template
  paths while keeping template-specific checks separate.
- Detect unsupported invocations and invalid existing-resource references
  before provisioning writes.
- Reuse Bicep compilation, ARM deployment execution, and applicable runtime and
  host facilities rather than implementing substitutes.
- Preserve legacy command behavior, including surface-specific outputs, modes,
  failure handling, and established targeted cleanup.

### Non-goals

- Replacing existing API-backed commands, selecting commands for migration, or
  defining replacement acceptance and rollout policies.
- Requiring a universal backend-neutral planner, refactoring all API
  customization, permanent dual backends, or a backend-selection flag.
- Maintaining another independent API schema or implementing an ARM expression
  and dependency engine.
- Silently supporting an unqualified workflow through staged provisioning,
  imperative writes, or API fallback.
- Adding generic rollback, automatic deployment retries, or a recovery-state
  store.
- Guaranteeing transactional deployment or reproducing service-only validation
  locally.

## Architecture

### Build-time and runtime boundaries

TypeSpec processing and resource generation occur at build time. Command
execution consumes generated assets; it does not invoke TypeSpec or require its
Node.js toolchain.

#### Build-time generation and qualification

Qualification is an architectural build-time stage, not only a later test
activity. The selected create contract already captured in the existing IR
drives valid variants through the actual generated composition path and supplies
expected ARM/parameter paths.
Derive compiler-negative controls by mutating the valid Bicep/parameter fixtures.
Only complete, passing coverage can release qualified assets.
See the [public compiler qualification protocol](#public-compiler-qualification-protocol)
for the detailed checks and limits.

```mermaid
flowchart TB
    accTitle: Shared generation and resource qualification
    accDescr: One TypeSpec and IR pipeline generates HTTP artifacts and our own Bicep source types and bindings. Compositions using those types are checked through an opaque stock compiler with its own catalogue, then compared with the IR contract before qualified assets are released.
    subgraph baseline["Shared, pinned generation baseline"]
        direction LR
        source["TypeSpec sources<br/>Pinned resource API selections"]
        ir["Shared IR pipeline<br/>Transformed projections"]
        generate["HTTP + template generation<br/>Models, Bicep types + bindings"]
        source --> ir --> generate
    end

    baseline --> http["HTTP command artifacts<br/>Create / read / update"]
    baseline --> template["Our Bicep source types<br/>Typed inputs + bindings"]
    subgraph qualification["Build-time qualification protocol"]
        direction TB
        expected["Verify source-to-IR coverage<br/>Create contract from existing IR<br/>Writable paths + semantics"]
        cases["Compose fixtures using our types<br/>Actual typed inputs + composer<br/>Exercise validator + serializer"]
        negatives["Derive compiler-negative controls<br/>Mutate Bicep or parameter fixtures"]
        compiler["Opaque stock Bicep compiler<br/>Own Azure catalogue"]
        probes["Compile our Bicep source<br/>Public build + build-params<br/>Pinned config; no restore"]
        diagnostics["Check diagnostics<br/>Positive: zero diagnostics<br/>Negative: expected diagnostics"]
        outputs["Check ARM + separate parameters<br/>Expected wire paths + marker values<br/>Reject dropped or swapped values"]
        gate{"Complete source + case coverage<br/>and all checks pass?"}
        expected --> cases
        cases -->|Positive fixtures| probes
        cases --> negatives -->|Negative fixtures| probes
        compiler --> probes
        probes --> diagnostics --> gate
        probes -->|Positive outputs| outputs --> gate
        expected --> outputs
        expected --> gate
        cases -->|Coverage evidence| gate
    end
    source --> expected
    ir --> expected
    template --> cases
    http -.->|Same-baseline verification| gate
    gate -->|PASS| qualified["Resource-qualified template assets<br/>and qualification evidence"]
    gate -->|FAIL / UNKNOWN| blocked["Not eligible<br/>Resolve gaps before use"]

    classDef sourceNode fill:#dbeafe,stroke:#2563eb,color:#172554
    classDef processNode fill:#f3e8ff,stroke:#9333ea,color:#3b0764
    classDef artifactNode fill:#dcfce7,stroke:#16a34a,color:#14532d
    classDef gateNode fill:#fef3c7,stroke:#d97706,color:#78350f
    classDef blockedNode fill:#fee2e2,stroke:#dc2626,color:#7f1d1d
    class source,compiler sourceNode
    class ir,generate,cases,negatives,probes processNode
    class http,template,qualified artifactNode
    class expected,diagnostics,outputs,gate gateNode
    class blocked blockedNode
    style baseline fill:#f8fafc,stroke:#64748b,color:#0f172a
    style qualification fill:#f8fafc,stroke:#64748b,color:#0f172a
```

The HTTP and template boxes are generated artifact sets, not independent
TypeSpec-processing pipelines. Resource qualification does not replace the
separate compiler-host production-readiness gate.

#### Normal waited command execution

```mermaid
sequenceDiagram
    accTitle: Normal waited template command execution
    accDescr: A command prepares and validates inputs without writes, composes source using our generated Bicep types, passes it to an opaque compiler, submits one incremental ARM deployment, waits, and returns a legacy-compatible result.
    autonumber
    participant S as CLI / PowerShell
    participant C as Template command
    participant B as Bicep composer
    participant K as Opaque Bicep compiler
    participant A as ARM deployment
    participant R as Resource APIs

    S->>C: Command inputs
    Note over C,R: Read-only preparation - no provisioning writes
    C->>R: Read known existing dependencies<br/>and required metadata
    R-->>C: Verified references and properties
    C->>C: Finalize inputs, identities<br/>and resource references
    C->>C: Shared validation<br/>and invocation capability checks
    C->>B: Compose from typed inputs<br/>and references
    B-->>C: Bicep source using<br/>our generated types
    C->>K: Compile with pinned distribution<br/>and its own Azure catalogue
    K-->>C: ARM JSON<br/>and compiler diagnostics
    C->>C: Complete template-specific<br/>checks
    Note over C,A: Provisioning begins only after required checks pass
    C->>A: Submit one incremental deployment<br/>ARM JSON + separate parameter values
    A-->>C: Operation status / initial result
    loop Until terminal state, when polling is needed
        C->>A: Poll operation status
        A-->>C: Deployment status and diagnostics
    end
    opt Result reads required by command contract
        C->>R: Retrieve command result values
        R-->>C: Resource data
    end
    C-->>S: Legacy-compatible<br/>command result
```

The sequence shows successful normal waited execution. Errors are surfaced at
their failing stage, as described under failure handling. Other execution modes
preserve their own return timing and output contracts. Validation-only and
preview modes branch before provisioning according to their command contract.
Reads needed to finalize inputs can occur during preparation; all required
checks must complete before provisioning writes.

One deployment means one resource-deployment submission, not one HTTP request.
Preparation reads, polling, and result retrieval can require additional calls.

### Shared generation baseline

HTTP command generation and template resource generation must consume the same
pinned sources and API-version selections through the shared IR pipeline,
including its transformed projections. They must not independently resolve
"latest" sources or versions.

For each selected source/resource contract, both projections must share:

- The same TypeSpec source revision, entrypoint, and imported source dependencies.
- The same selected resource API version and extracted contract metadata,
  including properties, constraints, visibility, and nullability.
- A reproducible TypeSpec compiler/library configuration and the applicable
  shared IR schema and transformation configuration.

This keeps template create aligned with the generated HTTP read/update commands
for that contract. It does not impose one global API-version date: Compute,
Network, and Storage can use different versions within the same extension.
The ARM deployment-service API version is also distinct from the resource API
versions used inside a template.

Record sufficient provenance to associate HTTP outputs, template inputs,
bindings, and qualification evidence with that shared baseline. Generation and
qualification must reject mismatched or stale artifacts; unproven provenance
blocks eligibility. Relevant source/toolchain changes require regeneration of
affected outputs and refreshed qualification evidence.

If the pinned Bicep compiler/catalogue cannot support a selected resource API
version, template qualification fails. Do not silently downgrade only template
create or change the shared selection to obtain a pass. Matching versions
prevents contract drift; it does not replace output and behavioral compatibility
tests.

### Compiler-rooted baseline and catalogue selection

Use one Bicep compiler release as the root of the compilation baseline, rather
than independently selecting upstream catalogue packages. Treat the stock
compiler and its bundled Azure catalogue as an opaque distribution, and record
the complete qualified combination in a generated lock manifest. One root pin
simplifies baseline selection; it does not choose every resource API version
or prove compatibility.

The manifest must identify:

- The compiler release, packaged distribution/dependencies, and artifact hashes;
  the bundled catalogue is part of that unit, not independently upgraded.
- The explicit compilation configuration and packaged module assets, where
  applicable; compilation must not depend on ambient configuration or downloads.
- Generated Bicep source type assets and dependencies, including hashes and
  correspondence to the selected source/IR contract.
- Selected resource/API versions, specification revisions, entrypoints,
  imported dependencies, and version projections.
- Resolved TypeSpec compiler/library and emitter dependencies, emitter patches
  and options, shared IR/transformation configuration, and qualification
  evidence associated with those exact inputs.

Our own source/IR/emitter provenance must be reproducible; missing or stale
generation evidence blocks eligibility. Reconstructing the bundled catalogue's
per-entry source revision, TypeSpec/Swagger route, dependencies, or internal
serialized type graph is not a production prerequisite. Such information can
help investigate a discrepancy but is not the compatibility oracle.

Reuse the official `typespec-bicep` emitter for derived generation artifacts and
source correspondence, not to inject our definitions into the compiler. The
proposed production boundary uses public compilation, diagnostics, ARM output,
and separate parameter output against the bundled definitions. Runtime must use
the same qualified compiler asset set and configuration.

Supplying our own Azure catalogue is deferred, not a fallback. It would add
format/loading/support obligations and require a separate explicit design
decision. A stock-catalogue gap yields FAIL or UNKNOWN; do not silently change
catalogues, downgrade API versions, or discard contract members. Existing
API-backed implementations are unaffected. The
[team review brief](bicep-team-design-review.md#critical-decisions)
records the alternatives and rationale.

### TypeSpec compatibility is not a version ceiling

Keep the following independent compatibility dimensions explicit:

| Dimension | Required check |
| --- | --- |
| TypeSpec compiler, libraries, and emitter | The actual resolved dependency graph and language/library features used by the source must work together. Package version ordering alone is insufficient. |
| Resource API version | Select the intended version projection and versioned library dependencies; the active catalogue must support that resource contract. |
| Specification revision | Pin the exact source and imports. The same API version can receive corrected definitions or additional fields. |
| Bicep compiler and bundled catalogue | Qualify observable type checking, diagnostics, bindings, and ARM lowering for the selected contract through public interfaces. |

Do not require our TypeSpec version to be less than or equal to the version used
to generate the bundled catalogue. Adding an API field does not require a new
TypeSpec language version; an older toolchain can still describe fields absent
from an older catalogue. Conversely, a newer TypeSpec compiler can process an
unchanged contract without introducing unsupported resource fields.

For packages at version 1.0 or above, TypeSpec's compatibility policy preserves
existing language syntax and semantics within a major version. New features
can still require emitter updates, and bug fixes can change behavior. Do not
extend that guarantee to pre-1.0 packages, experimental features, or AST/internal
APIs.

Qualify the authoritative shared contract selection against the pinned compiler
distribution rather than attempting to align with the catalogue's historical
toolchain. Newer inputs may qualify if the complete resource gate passes; older
inputs are not automatically compatible. Missing bundled resource/API fields
block qualification until an explicitly selected stock compiler baseline and
the rest of the evidence support the contract.

### Responsibilities

These are logical boundaries, not prescribed project names or public C# APIs.

| Component | Responsibility |
| --- | --- |
| Codegen and resource qualification | Extract the selected contract into the existing IR; consume emitted resource types to generate Bicep source types, projections, and bindings; prove resource capability. |
| Template-native customization | Apply command policy, defaults, normalization, create/reuse choices, resource selection, and intended relationships. |
| Shared contract validator | Validate finalized concrete values against the same machine-readable contract rules on API and template paths. |
| Read-only preparation helpers | Retrieve required metadata and verify known existing dependencies without provisioning. |
| Composition layer | Include/import the required generated types and translate typed inputs and references into parameterized Bicep without inventing command policy. |
| Compiler adapter | Pass finished source to the pinned compiler through a narrow public interface; keep its catalogue and implementation opaque to generation. |
| Deployment execution | Submit and track ARM operations using applicable existing runtime facilities; distinguish provisioning from result retrieval. |
| Command and host adapters | Preserve CLI/PowerShell output shaping, waiting, jobs, validation, and preview semantics. |

API-based and template-based customization are alternative implementations of
command behavior. They can share metadata, suitable models, validation, and read
helpers without sharing an orchestration planner.

## Why dynamic Bicep composition

### Decision and meaning

Use runtime Bicep composition as the general template-composition strategy.
Customization supplies typed resource inputs and explicit relationships; the
composition layer generates parameterized Bicep, and the pinned compiler lowers
it to ARM JSON.

This is not Bicep instead of ARM deployment: **the deployed artifact is still an
ARM template**. The choice is how AzClips constructs that artifact. Bicep does
not provide a different deployment engine or transactional guarantees.

"Dynamic" means selecting resource declarations, supplied properties, and
symbolic relationships for the invocation. Actual values remain separate
deployment parameters, not interpolated source text. It does not mean running
TypeSpec/codegen at command execution or asking customization developers to
write Bicep.

### Options and trade-offs

| Strategy | Advantages | Costs and limitations |
| --- | --- | --- |
| Generate ARM JSON directly | No runtime Bicep compiler dependency or compilation overhead; full control over the submitted template. | JSON serialization is straightforward, but AzClips must also implement and test the generation of ARM expressions, references, names/scopes, and dependency declarations. A typed customization API is possible here too; typing alone is not the reason to choose Bicep. |
| Reuse prewritten ARM JSON or precompile complete Bicep templates at build time | No runtime compilation; fixed artifacts are easy to inspect and package. Parameters, conditions, and loops can cover many invocation variations. | Requires maintaining variants or a conditional template that encodes the supported resource/property combinations. This is viable for bounded workflows, but shifts evolving composition policy into those assets. |
| Assemble precompiled ARM fragments at runtime | Reuses compiled resource fragments without runtime Bicep compilation. | Fragments are not independently composable JSON objects: parameter/output names, expression references, scopes, and dependencies must remain consistent after assembly. AzClips owns that linking logic. |
| Compose and compile Bicep at runtime | Expresses the selected graph with symbolic resource references and reuses compiler symbol resolution, dependency inference, scope/name translation, and expression lowering. | Adds compiler/catalogue packaging, host compatibility, upgrade, diagnostic, latency, and memory obligations. Compilation does not prove complete API coverage or service acceptance. |

These are engineering trade-offs, not a claim that ARM JSON or precompiled
templates cannot express the same deployment.

### Comparison with reusable ARM templates

The comparison belongs to AzClips' design analysis. The Bicep-team review asks
whether dynamic Bicep composition should work and what restrictions apply, not
the team to select our construction strategy.

Prewritten, parameterized ARM templates used by existing modules are a valid
baseline, not merely an example of manually concatenating JSON. Conditions and
loops can express many graph variations without a separate template per
invocation. A bounded workflow can therefore favor a fixed ARM artifact with
no runtime compiler. A published ARM JSON artifact may also have been generated
from Bicep; inspect its source before inferring the author's choice or reasons.

ARM JSON is not inherently untyped or incapable of symbolic relationships.
`languageVersion 2.0` supports symbolic resource names and type definitions,
and ARM supports implicit dependencies through appropriate `reference` and
`list*` expressions as well as explicit dependencies. Bicep's benefit is
compiler-assisted construction and checking, not exclusive access to those
deployment capabilities.

For generated source, Bicep's shorter syntax and editor ergonomics are
secondary benefits. The decision rests on whether its compiler removes enough
framework-owned expression, reference, scope/name, and dependency-generation
logic to justify its operational cost:

- **Reusable ARM templates:** Avoid runtime compiler/catalogue packaging,
  host dependency conflicts, and compilation overhead. AzClips still owns
  contract generation and binding, template selection, and maintenance of
  supported conditions, expressions, and relationships. Programmatic ARM
  generation is also possible, but adds its own construction logic.
- **Dynamic Bicep:** Delegates supported language-level processing and resource
  schema checks to the compiler while expressing the selected graph directly.
  AzClips still owns contract fidelity, command policy, composition and
  bindings, shared input validation, and reference preflight. It additionally
  owns active-catalogue compatibility, compiler hosting, diagnostics, offline
  packaging, and measured compilation costs.
- **Both:** Produce ARM deployments with the same service-side execution and
  failure semantics. Neither removes the complete-contract gate or guarantees
  service acceptance, transactional updates, or rollback.

Before production acceptance, compare equivalent Public IP and representative
VM graphs, including new networking, a reused subnet, and a reused NIC. Check
resource/property coverage and equivalent ARM semantics, identify the
construction and variant-maintenance logic each approach requires, and measure
offline package size, host dependencies, cold/warm latency, and memory. Reference
ARM templates are comparative evidence, not a commitment to implement a second
production backend or an automatic fallback. These comparative results remain
pending; the POC alone does not establish a lower total cost for Bicep.

### Why it fits create commands

A VM command can create networking, reuse a subnet with a new NIC, or reuse an
existing NIC. Optional resources, properties, and supported repeated resources
change the graph that customization selects. Runtime composition expresses
that selection directly, without requiring one complete template per variant
or a general-purpose linker for compiled ARM fragments.

Bicep lets us delegate language-level processing to an existing compiler while
retaining command policy in customization. It can infer dependencies from
symbolic references, but it cannot infer create/reuse policy or relationships
from arbitrary ID strings. ARM still schedules and executes the resulting graph.

The trade-off is accepted only with complete-contract qualification and the
[compiler-host production-readiness gate](#compiler-host-production-readiness-gate),
including offline assets and measured performance budgets. The POC does not
establish that these costs are acceptable in production.

Fixed/precompiled templates remain useful for suitable bounded cases; they are
not an automatic fallback when runtime compilation or qualification fails.
Any change to the selected hosting or execution strategy must be explicit.

## Resource contracts and model projections

### Contract authority

The selected TypeSpec API version defines the expected create contract. Add
missing reusable TypeSpec-derived metadata to the existing codegen IR rather
than introducing a parallel API model.

Generate supported facts and explicit relationships that can be confidently
derived from TypeSpec. Customization supplies command policy and relationships
that cannot be derived; neither generation nor composition should guess them.

`typespec-bicep` resource schemas are derived tooling artifacts, not an
independent source of truth. Generating them does not install them into the
Bicep compiler's bundled resource catalogue. Qualify our generated artifacts
against the opaque stock compiler distribution through public behavior, not an
assumption that their type graphs match. Azure remains the runtime authority
for service acceptance.

### Generated Bicep source and compiler boundary

Keep two stages separate:

1. **Our generation:** The official `typespec-bicep` emitter produces structured
   resource-type definitions from the selected TypeSpec program. Our codegen
   consumes them with verified IR correspondence to emit reusable Bicep source
   types, typed resource inputs, and bindings.
2. **Opaque compilation:** The stock compiler accepts the finished Bicep source,
   checks Azure resource declarations using its own bundled catalogue, and
   produces ARM JSON. Its catalogue is not a schema source for our generator.

Rendering Bicep `type`, `param`, and `resource` declarations from the emitted
definitions is ordinary source generation. It does not require installing our
definitions into the compiler. These are derived projections of the same
TypeSpec/IR create contract, not another authoritative API model.

At build time, generate the reusable type declarations and their dependencies.
At runtime, include or import the types needed by the selected graph and
reference them in parameter declarations. Resolve shared dependencies and
type-name collisions across resources/API versions without changing bindings.
TypeSpec and the emitter do not run during invocation.

This changes type emission, not resource-selection policy, relationships,
property assignments, conditional omission, or symbolic references. Parameter
names, granularity, and separate value payloads can remain unchanged; generated
types do not require replacing per-field parameters with one large input object.

Do not use `resourceInput<>` or copy the compiler catalogue to define our input
contract. Our generated types define it; the compiler's resource checks provide
an additional, separate compatibility check. Complete IR coverage and binding
checks remain necessary on both sides of that boundary.

Explicit source types can change compiled ARM parameter definitions and
metadata. Qualify preserved resource intent, constraints, and bindings rather
than assuming byte-identical output or relying on private resource-derived-type
metadata.

### Observable compatibility and parity boundaries

The official `Azure/bicep-types-az` catalogue supports TypeSpec and
Swagger/AutoRest generation. Reusing its `typespec-bicep` emitter avoids
maintaining an independent resource-type generator, but does not establish
equivalence with every official entry. Matching the catalogue's generation
history or proving exact upstream type equality is not a prerequisite.

Keep three parity boundaries separate:

| Boundary | Required evidence |
| --- | --- |
| Selected TypeSpec contract versus our generated inputs and bindings | Complete source-derived coverage and structural/validation evidence for writable semantics, identity, scope, and create context. |
| Our generated Bicep versus the pinned stock compiler | Strict public compilation, valid variants, negative controls, and independently expected ARM/parameter paths; identify missing or untyped definitions instead of accepting them silently. |
| Compiled ARM versus deployment and service create APIs | Known ARM/provider limitations and focused workflow/deployment evidence, including request context and resource/scope combinations that compilation cannot establish. |

Ask the Bicep team to identify known gaps and their upstream issues or guidance,
distinguishing current defects from fundamental boundaries and questions that
need ARM/resource-provider confirmation. Ask whether the public qualification
protocol is sound and which blind spots need additional evidence, rather than
requesting a universal guarantee of official-type equivalence or API parity.

Shared upstream gaps still yield FAIL or UNKNOWN when required by the selected
create contract. Preserve complete-contract qualification rather than treating
official catalogue parity as sufficient evidence of template eligibility.

### Logical data contracts

| Artifact | Required information or invariant |
| --- | --- |
| Resource contract | Resource registration, selected create operation/API version, writable members, source identity, wire paths, types, constraints, identity, and scope metadata. |
| Generated bindings | Explicit correspondence between contract members and HTTP/template representations, including resource identity and scope inputs outside the request body. |
| Typed resource input | Writable values with omission/null semantics preserved; supported members can hold concrete values or typed deployment-time expressions. |
| Generated Bicep source types | Writable type declarations derived from our emitted resource types and verified IR contract, with reusable dependency closure and unambiguous symbols; not compiler-catalogue aliases. |
| Prepared deployment input | Invocation-selected resources, create/reference choices, resolved identities, values, and explicit relationships. This is template-specific intent, not a universal API/template planner. |
| Compiled deployment | ARM template and separate parameter values for the qualified composition. Actual values are not interpolated into Bicep source. |
| Qualification evidence | Resource/API/source/toolchain pins, coverage outcome, affected property paths, and stage-specific diagnostics. |

Customization fills reusable resource inputs and connects them through typed
handles/references. Do not generate a model for each complete deployment variant
or require customization to assemble raw Bicep strings.

### HTTP and template correspondence

HTTP and template models are projections of the same selected create contract.
Preserve every writable property's meaning, underlying value type, structure,
requiredness, nullability, constraints, and omitted-versus-supplied semantics.
Map by source identity and wire paths, not coincidental C# names or flattened
aliases.

| Concern | HTTP projection | Template projection |
| --- | --- | --- |
| Resource values | Concrete request values | Concrete values or typed deployment-time expressions |
| Resource name and parent/scope | URI parameters and request context | Resource name, parent, scope, and deployment context |
| API version | Operation/query metadata | Qualified resource-type version |
| Transport inputs | Headers and other HTTP framing | Explicitly mapped protocol handling or an unsupported result; never silently discarded semantics |
| Relationships | Resolved identities supplied to individual operations | Existing-resource references or handles to resources in this deployment |

Exclude response-only fields from writable-create projections even when an HTTP
class is shared with responses. Reuse existing request models where practical;
generate template-specific projections where symbolic values require them.
Shared validation does not require identical C# types.

Presence must remain distinct from explicit `null`. Nullable C# properties and
serialization that omits nulls do not, by themselves, preserve that distinction.
The exact wrapper/builder and generated-accessor shape remains an implementation
detail; it cannot excuse missing fields or lost constraints.

## Build-time resource qualification

### Eligibility contract

The resource capability gate answers:

> For a resource type and selected API version, can the template toolchain
> represent every writable create-request attribute in the API contract?

Run it for a resource type, concrete API version, and pinned source/toolchain
combination, not merely for a TypeSpec file that compiles.

As a prerequisite, verify that participating HTTP and template artifacts match
the [shared generation baseline](#shared-generation-baseline). Mismatched or
stale artifacts fail qualification; unproven provenance yields UNKNOWN. Associate
the evidence with the resolved compiler-rooted manifest, including distribution
hashes, explicit configuration, and our actual generation dependencies. This
provenance requirement concerns our artifacts and packaged compiler, not the
bundled catalogue's historical per-entry generation inputs.

1. Resolve the ARM resource registration, create operation, request model,
   resource identity, scope, and selected version projection unambiguously.
   Check the source's required features against the resolved TypeSpec
   compiler/library/emitter combination.
2. Audit the complete writable source contract through IR and generated
   projections, schemas, and bindings. Exclude response-only attributes.
3. Traverse nested objects, arrays, dictionaries, unions, nullability,
   requiredness, visibility, and relevant constraints. Map identity/scope inputs
   explicitly even when they are not request-body fields.
4. Verify that generated mappings and compiled ARM preserve those semantics and
   that the pinned compiler supports the representation without diagnostics.
   Include positive and negative compiler probes and structural ARM checks, not
   only successful sample compilations.
5. Verify the pinned stock compiler assets and explicit configuration, and test
   the selected resource/API definitions through public interfaces. Investigate
   contract disagreements rather than treating catalogue equality, API-version
   labels, or TypeSpec version ordering as proof of source preservation.

This is a coverage/superset check, not a byte-identical-schema requirement.
The template path must not narrow supported API inputs. Unknown or silently
widened types cannot substitute for demonstrated contract support.

Correctly registered legacy/generic resources can qualify. Modern TypeSpec
declaration syntax is neither a prerequisite nor proof of eligibility.

### Public compiler qualification protocol

Use the selected create contract already captured in the existing IR as the
expected coverage for generated inputs, bindings, and ARM/parameters. Traverse
that metadata rather than introducing another inventory schema or API model.
Do not derive expected coverage from the generated bindings being tested.
Keep source-to-IR structural checks and verify that required metadata is present;
add reusable metadata to the existing IR only for confirmed gaps.

1. Generate valid cases through the actual generated input/composition path
   covering every writable member and relevant type/variant branch. Include
   nested objects, arrays/maps, discriminated unions, required/optional members,
   and omission/null. Mutually exclusive variants require separate cases;
   supplying every declared top-level parameter is not complete source coverage.
2. Use the pinned public CLI `build` and `build-params` commands with an explicit
   qualification configuration, `--no-restore`, and SARIF diagnostics. Compile
   our generated types, parameter declarations, and Azure resource declarations,
   plus matching `.bicepparam` fixtures. Require successful ARM/parameter output
   and zero diagnostics, including warnings. Enable appropriate linter rules,
   but do not substitute linting for type checking.
3. Add negative controls for compiler-visible wrong types, missing required
   members, invalid branches, unknown properties where closed shapes are
   expected, and missing schemas. Confirm expected diagnostics even when the
   process exits zero. Constraints not checked by Bicep need explicit shared
   validator evidence; do not claim the compiler enforced them. Exercise both
   parameter and resource-assignment boundaries, so checking only our own type
   declarations cannot masquerade as resource compatibility.
4. Use distinguishable parameter references/values and independently expected
   source/wire paths to inspect compiled resource properties and separate
   parameters. Catch omissions, same-typed swaps, unwanted defaults, and
   structural changes. Inspect public ARM semantics, not private catalogue
   serialization or compiler-generated metadata.
5. Check the actual runtime parameter serializer and shared value validator.
   `.bicepparam` files are build-time fixtures, not a runtime-format requirement;
   compiling Bicep alone does not validate arbitrary ARM JSON parameter values.
   Parse both serialized JSON strings in the `build-params --stdout` envelope
   when using that output to compare the template and parameters.

Include compositions with shared/imported type dependencies and overlapping
model names across selected resources/API versions. Check symbol resolution and
preserved bindings. Compiled parameter definitions/metadata may differ from
resource-derived POC output; compare public semantics, not private type markers.

No `any()` escape hatches, diagnostic suppressions, or untyped fallbacks may be
used to obtain a pass. Open/untyped definitions and unvalidated constraints
must have an explicit evidence disposition; absence of a diagnostic is not
proof that meaningful checking occurred. Unproven required support is UNKNOWN.

Finite cases cannot establish universal semantic equivalence, every recursive
value, or every deployment graph. PASS still requires complete contract
accounting and evidence for each claimed guarantee. Keep workflow composition,
compiler hosting, legacy behavior, and ARM/live service evidence separate.

The [team review brief](bicep-team-design-review.md#questions)
summarizes the design and questions for the Bicep team. Existing POC
compiler/template probes demonstrate selected mechanics, not this complete
protocol; their disabled linter and private-metadata checks are not the
production qualification boundary.

### Outcomes and refresh

| Outcome | Meaning | Eligible |
| --- | --- | --- |
| PASS | Complete resource representational capability is demonstrated for the pinned combination. | Yes, subject to invocation checks and the separate compiler-host gate. |
| FAIL | Fields or semantics are missing, narrowed, dropped, incorrect, or unsupported. | No |
| UNKNOWN | Coverage or a discrepancy remains unproven. | No |

Report the resource/version, source/toolchain pins, failing stage, and affected
property paths. Distinguish absent fields from incorrect visibility,
requiredness, nullability, or constraint propagation. Do not normalize a
demonstrated metadata or constraint bug away to award PASS.

All compiler diagnostics block positive qualification even if emission succeeds
or the compiler exits successfully. Never silently change API versions to
obtain compatibility.

Refresh qualification when the specification, relevant IR or generation logic,
bindings, compiler distribution, or compilation configuration changes. Regression
cases must include nested-name metadata defects and numeric-bound loss on
nullable properties.

PASS does not prove command customization correctness or live service
acceptance. Command fixtures and end-to-end tests remain necessary, but a few
compiling examples cannot replace the complete-contract gate.

## Invocation lifecycle

### 1. Prepare command intent without provisioning

Customization applies command defaults, normalizes inputs, and explicitly
selects each resource to create/update or dependency to reference. Static
resource descriptions belong in IR; invocation-specific choices and values
belong in the prepared deployment input. Composition must not invent defaults
or reinterpret policy.

Preparation is read-only. The POC's HTTP-write interception and synthetic
responses are not the production planning contract.

| Value category | Example | Handling |
| --- | --- | --- |
| Known before deployment | Inputs, selected names, resource IDs | Compute in customization and bind as values. |
| Discoverable through reads | Image metadata, existing-resource properties | Retrieve without provisioning. |
| Available only during deployment | A new resource's system-assigned identity `principalId` | Use a supported typed resource reference or deployment expression. |

For example, customization can select an existing subnet with a new NIC and VM,
or an existing NIC with a new VM. A new subnet in an existing VNet must be
expressed as the intended child resource, not a preparatory write or a partial
parent-resource overwrite.

Supplying an ID does not make ARM skip a declared resource. Create/reference
choices and relationships must be explicit; arbitrary strings that resemble IDs
do not establish dependencies or ownership.

If a post-provisioning value is needed to choose the resource set or run
imperative customization, the workflow requires explicit qualification. Reject
it if it cannot be expressed safely in the selected single-deployment design;
do not invent values or silently introduce staged/API writes.

### 2. Validate finalized values and dependencies

The shared validator runs after customization/defaulting, not just against the
original command-line arguments. API execution validates each outgoing request
after its values are finalized; template execution validates prepared resource
values. Sharing validation does not require refactoring all API customization.

| Owner | Checks |
| --- | --- |
| Shared contract validator | Types, nested structures, requiredness, omission/nullability, ranges, lengths, patterns, collections, literals, fixed/extensible enum semantics, and unions. |
| Customization | Additional command-specific policy consistent with intended behavior. |
| Read-only preflight | Known existing dependencies and compatibility properties required by command policy. |
| Template-specific checks | Qualified resource/API/toolchain combinations, scopes, requested semantics, composition, parameter/reference bindings, and compiler diagnostics. |
| Deployment backend/resource provider | Rules absent from TypeSpec, including availability, quota, permissions, and current service state. |

Do not silently drop, coerce, or replace invalid values. Extensible enums must
accept values beyond their documented members. Customization and
template-specific checks must not duplicate ordinary declarative contract rules.
Validate sensitive values without exposing them in errors or logs.

Deployment-time expressions are not concrete values. Check their types,
bindings, and supported forms without claiming to validate future resolved
values. Required constraints must be enforceable through shared logic,
generated templates, or the deployment backend; otherwise report the limitation
during qualification rather than silently skipping the rule.

#### Existing-dependency preflight

Read-check known existing-resource dependencies before provisioning. Verify
existence and obtain the compatibility properties required by the command.
Reuse command preparation/read helpers across API and template paths where
applicable, and reuse a metadata read when it already verifies a dependency.

| Dependency/value | Required handling |
| --- | --- |
| Known existing resource | Verify through a read. |
| Resource created in this deployment | Validate declaration and graph; do not require it to exist beforehand. |
| Deployment-time expression | Validate supported type/binding; resolved-value checks occur when available. |
| Not found for an explicitly existing resource | Fail; do not silently create it or reinterpret the reference. |
| Authorization failure | Report unauthorized verification, not absence. |
| Other read failure | Surface the failure; do not treat verification as successful. |

An applicable create/reuse policy can explicitly choose creation; the framework
must not infer that policy from a failed read. Required preflight therefore adds
read-permission requirements.

ARM preflight is best effort, not an all-references-before-all-writes guarantee.
A deployment can create resources and then fail on a later reference,
expression, or resource operation. A separate ARM Validate call does not
eliminate that possibility. Local reads reduce avoidable partial deployments
but cannot eliminate races or runtime service failures.

#### Invocation capability checks

Build-time resource qualification does not qualify every workflow. Reject
unsupported or unproven scopes, bindings, composition, and requested semantics
before provisioning, with a specific explanation.

Examples requiring explicit qualification include atomic HTTP preconditions,
local artifact uploads, and imperative key-generation actions. Do not drop an
option, substitute weaker semantics, or switch provisioning strategies to make
the invocation appear supported.

### 3. Compose and compile

Compose parameterized Bicep from the selected typed resource inputs and
references, including/importing the required generated source types. Parameter
type declarations come from our generation artifacts, not `resourceInput<>`.
Pass the completed source to the opaque compiler. It provides symbol resolution,
ARM expression generation, parent/name translation, dependency inference,
checking against its own Azure catalogue, and lowering of conditions and loops.
ARM, not the compiler, executes the resulting resource dependency graph.

Actual values, especially secrets, remain separate deployment parameters rather
than being interpolated into Bicep source. Successful compilation does not
validate every runtime parameter value or prove API/template compatibility.

Use a narrow internal compiler adapter over the same pinned stock distribution
and explicit configuration as qualification. Public CLI compilation is the
reference; the shipping interface remains subject to Bicep-team review and the
compiler-host gate. Documented JSON-RPC supports process reuse and stable
request/result contracts. `Azure.Bicep.Core` is public but explicitly unsupported
as a stable SDK; do not presume it is the preferred production host.

Package the qualified compiler assets together, inspect all diagnostics, and
qualify upgrades. Do not depend on remote restoration or implicit downloads.
Actual CLI and supported PowerShell hosts must pass the host gate. Failure
requires an explicit hosting/packaging decision, not silent substitution.

### 4. Submit and complete according to mode

Normal execution submits one incremental deployment after preflight and
composition checks. Reuse ARM long-running operations and applicable existing
authentication, HTTP/processor, polling, cancellation, and host facilities
rather than introducing another execution engine.

Waited execution tracks the ARM operation to its result and then performs only
the reads and shaping required by the command's output contract. Reuse generated
HTTP read processors where appropriate.

Normal creates do not unconditionally issue an additional ARM Validate request.
ARM validates during deployment submission, and another round trip does not
guarantee success. Use a separate request where legacy validation-only behavior
or demonstrated command-specific checking requires it.

## Command results and execution modes

### Legacy-compatible results

The output baseline is each corresponding legacy Azure CLI and Azure
PowerShell command, including its parameter set and execution mode. This is a
framework compatibility requirement, not a command-replacement policy.

- Verify field names/types, nesting, collections, omitted/null behavior, derived
  fields, relevant CLI projections, and PowerShell object types.
- Preserve transformed results, operation responses, or no output when that is
  the legacy behavior. Do not force a resource GET or ARM deployment object as
  the universal result.
- A resource GET is not automatically equivalent to a create response or legacy
  customization output. Readback is an implementation detail.
- Shared internal results can feed surface-specific shaping. Add focused
  compatibility tests and explicitly review unavoidable differences.
- Use deployment outputs for identities or other values required by the command,
  not to expose all dependencies or sensitive values indiscriminately.

If provisioning succeeds but result retrieval fails, report those stages
separately using safe deployment/resource identifiers. Do not label provisioning
as failed or redeploy automatically to recover output.

### Mode behavior

Modes apply where the corresponding command supports them; this design does
not add every mode to every command.

| Mode | Required behavior |
| --- | --- |
| Normal execution | Preflight, submit, wait using ARM operation status, and produce the legacy-compatible result. |
| CLI no-wait | Preflight and submit, then return according to the legacy command. ARM continues without a local worker. |
| PowerShell job | Use the host job mechanism for the command workflow. ARM supplies the deployment operation, not a PowerShell job object. |
| Legacy validation-only | Perform read-only preparation/composition and ARM Validate as required by that mode; return the legacy-compatible result without provisioning. |
| PowerShell WhatIf | Preserve ShouldProcess behavior; do not automatically substitute an ARM what-if change preview. |
| Deployment change preview | Use ARM what-if where that is the intended command behavior. |

Verify return timing, outputs, and immediate versus deferred errors for each
supported mode. Do not introduce one common asynchronous result shape.
Preflight must precede provisioning writes, but it can run inside a background
job. Do not confuse HTTP acceptance with successful deployment completion.

## Reliability and failure handling

### Retry-stable resource identity

A retry of the same intended deployment must preserve each resource's scope,
resource type, and name, including dependencies whose names the user omitted.

- Prefer deterministic default names derived from stable inputs, such as the
  target identity and dependency role.
- Resolve any required randomness once, pass the result as an explicit
  deployment parameter, and reuse it on later attempts.
- Do not derive resource identities from a changing deployment name, timestamp,
  or freshly evaluated random default. A deployment history name may change
  without changing resource identities.
- After a command/process restart, recover the resolved identities or receive
  them explicitly; do not silently generate replacements and call it a retry.

The same template is insufficient: a `newGuid()` default can be reevaluated on a
new attempt, and `uniqueString()` changes when its seed changes. If a NIC
succeeds and the VM fails, a new NIC name on retry can leave the first NIC behind.

This identity contract does not add automatic retries or a recovery-state store.
Stable identities are necessary, not sufficient, for safe retries; providers
can reapply configuration, and provider-generated artifacts still require
command-specific qualification.

### Incremental deployment and partial failure

Use incremental mode on the first attempt and any redeployment. It creates or
updates declared resources without deleting others merely because they are
absent from the template. It is neither a transaction nor a property-level
patch: reapplying a declared resource can reset omitted properties according to
provider behavior.

Surface deployment and resource-level failures and leave partial successes in
place. A declaration or reference does not establish ownership or permission
to delete. Do not generically delete successful resources or referenced/
pre-existing dependencies.

Preserve established command-specific cleanup where applicable. Demo
resource-group cleanup is not product rollback behavior. Inspected legacy
template-backed paths likewise use incremental deployment without general
resource rollback.

Do not silently fall back to API provisioning after writes begin. Any later
retry must satisfy the resource-identity contract.

### Cancellation and error stages

Stopping a local wait does not stop provisioning in Azure. Explicit ARM
cancellation is a separate action and is not rollback; partial resources can
remain.

| Failure stage | Required treatment |
| --- | --- |
| Preparation, validation, preflight, or compilation | Surface the specific failure without provisioning writes. |
| Submission or deployment execution | Report the ARM/deployment/resource error; provisioning may have partially occurred. |
| Result retrieval after successful deployment | Preserve the successful provisioning outcome and report output retrieval failure separately. |
| Local wait stopped | Do not imply ARM cancellation or rollback. |

## Operational constraints

- Package all required compiler/catalogue assets for offline compilation; no
  runtime TypeSpec processing, remote module restoration, or implicit downloads.
- Isolate the unstable compiler SDK behind its internal boundary and verify
  dependency loading in actual hosts, not only a standalone console probe.
- Keep actual parameter values out of generated source and diagnostic logs.
  Preserve sensitivity metadata in applicable bindings and ensure validation
  errors do not disclose secrets.
- Surface qualification, preflight, compiler, deployment, and result-retrieval
  failures distinctly, with safe identifiers and affected paths where useful.
- A failed compiler-host gate requires revisiting hosting or packaging
  explicitly. It must not enable an undocumented external compiler or API path.

## Qualification and test strategy

### Compiler-host production-readiness gate

This gate is separate from resource capability and has not yet passed.

| Area | Required evidence |
| --- | --- |
| Host compatibility | Compile inside the actual CLI and each supported PowerShell host. |
| Dependency loading | Required assemblies load without conflicting with host or extension dependencies. |
| Correctness | Representative compositions produce semantically equivalent ARM/parameters and corresponding diagnostics with the pinned CLI and proposed shipping adapter using the same qualified distribution/configuration. |
| Offline operation | Packaged assets suffice without runtime downloads or remote restoration. |
| Reliability | Repeated/concurrent invocations, cancellation, and diagnostic failures behave correctly. |
| Performance | Measure Public IP/VM cold and warm latency and memory; define and verify measurable budgets from those baselines. |

Preserve the zero-diagnostic qualification rule when comparing interfaces.
Performance budgets and the tested host/dependency matrix must be established
before production readiness is claimed; this design does not invent thresholds.

### Behavioral evidence

| Area | Focused qualification cases |
| --- | --- |
| Generation baseline | Reject mismatched source revisions, API-version selections, and stale artifacts; block unproven provenance while allowing different resources to use their selected versions. |
| Contract preservation | Full writable paths, nested-name metadata, nullable numeric bounds, collections/dictionaries, unions, and fixed/extensible enums. |
| Public compiler qualification | Coverage against the existing IR create contract, valid variants, warning-only negative controls, same-typed binding swaps/drops, emitted ARM/parameters, and actual parameter serialization without private metadata dependencies. |
| Shared validation | Finalized API/template values, nested constraints, requiredness, omission/null, symbolic-value handling, and safe sensitive-input errors. |
| Reference preflight | Existing/missing/unauthorized/failed reads, compatibility checks, no existence probe for same-deployment resources, and no writes on preflight failure. |
| Composition | Create/reference combinations, new subnet in an existing VNet, and repeated resources where claimed; preserve parameter values and bindings. |
| Execution and results | Legacy outputs, mode-specific timing/errors, no-output/operation-result cases, and successful deployment followed by output retrieval failure. |
| Reliability | Partial failure then retry with omitted dependency names, unchanged resource identities, and local-wait versus ARM cancellation. |
| Compiler hosting | Actual hosts, offline assets, semantic/diagnostic parity, concurrency, cancellation, and measured performance budgets. |

Verify values through validation, binding, compilation, deployment, and command
output. Compilation alone does not establish correctness. Keep resource
capability evidence, compiler-host evidence, command compatibility tests, and
live service evidence distinct from the historical POC report.

### Template generation and scenario record/playback

Reuse the existing HTTP recording infrastructure for template-backed commands;
do not introduce a separate response-playback framework. A deployment submission
already carries the compiled ARM template and parameters in its request body.
Record the surrounding preflight reads, deployment responses, polling, and
result-retrieval exchanges through the same pipeline.

Use two complementary test layers:

| Layer | Evidence |
| --- | --- |
| Template-generation tests | Deterministic inputs produce the expected ARM structure, resource relationships, API versions, parameter bindings, and omission/null behavior. Bicep source can be retained as a safe diagnostic aid, but is not the sole correctness assertion. |
| Scenario record/playback | The real command workflow performs preflight, generates and submits the expected deployment payload, handles recorded ARM responses, and produces the legacy-compatible result. |

In record mode, execute against Azure and persist sanitized HTTP exchanges for
review. In playback, run real customization, validation, composition, and the
pinned compiler locally; replay only external HTTP interactions, without
contacting Azure.

```mermaid
sequenceDiagram
    accTitle: Template scenario playback
    accDescr: Real command generation runs while the HTTP recorder supplies captured responses. A changed deployment payload fails playback instead of receiving a recorded success.
    autonumber
    participant T as Scenario test
    participant C as Real command pipeline
    participant R as HTTP recorder + recording

    T->>C: Command inputs
    C->>R: Preflight HTTP requests
    R-->>C: Matched recorded preflight responses
    Note over C: Real customization, validation,<br/>composition and pinned compilation
    C->>C: Generate template and parameters
    C->>R: Deployment request with generated payload
    R->>R: Sanitize and normalize<br/>Compare structural JSON
    alt Expected request and deployment payload
        R-->>C: Recorded deployment response
        loop Polling and readback requests, as required
            C->>R: HTTP request
            R-->>C: Matched recorded response
        end
        C-->>T: Command result
        T->>T: Assert legacy-compatible<br/>output
    else Unexpected request or meaningful payload difference
        R--xC: Safe playback mismatch error
        C--xT: Test fails
    end
    Note over C,R: Only external HTTP interactions are replayed<br/>No Azure access<br/>No recorded-template substitution
```

Never load a recorded template instead of generating it during scenario
playback. That would bypass the implementation the test is intended to verify.

#### Deployment payload matching

The current default HTTP matcher compares method and URI, not request bodies.
That is insufficient for template scenarios: an incorrect template could receive
a recorded successful deployment response.

Require deployment-payload comparison in addition to method and URI. Prefer
structural JSON comparison over formatting-sensitive string equality. Compare
the template, parameter values, deployment mode, and other meaningful submission
properties. Preserve distinctions in resource identity/scope, API versions,
expressions, relationships, bindings, array ordering, and missing versus explicit
null values.

Apply the same narrowly defined sanitization and normalization to recorded and
outgoing requests. Normalize only explicitly identified non-semantic or
run-specific differences; do not strip meaningful fields or broadly ignore
template sections to obtain a match. Unexpected requests or payload differences
must fail playback with safe, useful diagnostics rather than serving a
success-shaped response.

#### Sensitive data and evidence limits

Sanitize secrets before persistence, including deployment parameter values,
responses, and any diagnostic artifacts. Redaction must not collapse ordinary
non-sensitive parameter values in a way that hides binding regressions. Use
separate deterministic tests with synthetic sensitive values to prove their
propagation without persisting live secrets.

Review changes to recorded payloads and generation expectations rather than
automatically accepting regenerated baselines. Record/playback verifies behavior
against captured exchanges; it does not prove current Azure acceptance or
replace live qualification, complete-contract coverage, or compiler-host tests.

## Implementation plan

### Current implementation boundary

The current C# generator emits typed scaffolding, nullable annotations, and enum
value documentation, not comprehensive recursive request validators. CLI
metadata and PowerShell attributes provide some surface checks; they do not
validate every value later populated by customization. Source constraint
extraction and deployment facets provide reusable metadata for Bicep tooling,
not an automatically invoked C# runtime checker.

The shared validator and production typed composition integration are pending
framework work. The POC invokes the Bicep CLI through Node.js; it does not
qualify in-process hosting. Relevant implementation evidence is linked under
[References](#references).

The POC currently emits `resourceInput<>` parameter types. Rendering our own
Bicep source type declarations from the emitted resource definitions, composing
their imports/dependencies, and updating the catalogue-derived test expectations
are pending work; the production boundary above is not already implemented.

The HTTP recorder already captures request/response bodies, and the Public IP
pilot exercises body-matched deployment playback. Structural deployment-payload
matching and the production generation-test coverage described above remain
pending; they are not established by default method/URI playback.

### Workstream dependencies

| Workstream | Dependency |
| --- | --- |
| Contract metadata, projections, and resource gate | Selected TypeSpec contract and existing IR/generation pipeline. |
| Compiler-host qualification | Can start independently of generator implementation. |
| Legacy output/mode baselines | Can start independently of generator implementation. |
| Production runtime integration | Qualified resource contracts, compiler-host gate, shared validation, and read-only preflight. |
| End-to-end qualification | Integrated execution plus command compatibility baselines. |

All checklist items below are pending production work, not completed POC claims.

### Contracts, projections, and resource qualification

- [ ] Reuse/extend existing IR metadata for complete writable create contracts,
  identity/scope mappings, source correspondence, constraints, and provenance.
- [ ] Enforce a shared pinned source/version/toolchain baseline for HTTP and
  template generation; test rejection of mismatched, stale, and unproven
  artifacts without requiring one global resource API version.
- [ ] Resolve a compiler-rooted lock manifest for the stock distribution,
  packaged dependencies, explicit configuration, and our generation inputs.
  Qualify offline public compilation without catalogue injection or upstream
  catalogue-history reconstruction.
- [ ] Generate HTTP/template input projections and typed bindings from that
  contract, preserving omitted/null semantics and supporting symbolic values
  without a parallel hand-maintained schema or universal orchestration planner.
- [ ] Render reusable Bicep source type declarations from our emitted resource
  types and verified IR contract; use them instead of `resourceInput<>` for
  generated parameter types.
- [ ] Compose required type definitions/imports with shared dependencies and
  collision-free names across resource/API selections, preserving existing
  parameter granularity, resource relationships, and value bindings.
- [ ] Implement the build-time PASS/FAIL/UNKNOWN gate with property/stage
  diagnostics and invalidation on relevant source/toolchain changes.
- [ ] Implement coverage checks against existing IR create contracts, valid
  variant fixtures, zero-diagnostic public builds, negative controls, and
  ARM/parameter binding checks through the actual generated/composition path
  and runtime serializer, without private resource-derived metadata assertions.
- [ ] Exercise legacy/generic declarations, nested naming metadata, nullable
  numeric bounds, collections, dictionaries, and fixed/extensible enums.

### Compiler-host qualification

- [ ] Load and compile in the actual CLI and supported PowerShell hosts, checking
  dependency compatibility and packaged offline assets.
- [ ] Compare ARM semantics and diagnostics with the pinned CLI for Public IP
  and representative VM compositions, including invalid source/diagnostic cases.
- [ ] Compare dynamic Bicep with equivalent reusable ARM templates for the
  selected Public IP/VM graphs, recording construction/maintenance complexity,
  package and host dependencies, and cold/warm latency and memory.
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

- [ ] Add deterministic template-generation tests for ARM structure,
  relationships, API versions, bindings, omission/null, and synthetic sensitive
  values.
- [ ] Reuse HTTP record/playback with structural deployment-payload matching,
  narrowly scoped normalization, and safe sanitization; run real composition
  and compilation during playback and reject changed meaningful payloads.
- [ ] Verify actual parameter values through validation, binding, compilation,
  deployment, and command output; compilation alone is not sufficient.
- [ ] Exercise missing existing dependencies with no provisioning writes, partial
  failures and retry-stable identities, and local-wait versus ARM cancellation.
- [ ] Verify claimed async/validation/preview modes against legacy behavior and
  keep this production evidence separate from the historical POC report.

## Alternatives and rationale

Template-construction alternatives are compared in
[Why dynamic Bicep composition](#why-dynamic-bicep-composition). Other
cross-cutting choices are summarized below.

| Alternative | Assessment |
| --- | --- |
| Universal backend-neutral planner | Not required: template-native customization can share contract metadata and helpers without forcing API workflows into common orchestration. |
| Separate API/template contract validators | Not selected: reusable contract rules should have one implementation, with template-only checks in a separate phase. |
| Unconditional ARM Validate before every create | Not selected: extra round trips do not guarantee deployment success; retain mandatory local/reference preflight and command-specific validation modes. |

## Risks and unresolved implementation details

| Risk | Mitigation or release condition |
| --- | --- |
| Lost or incorrect source semantics | Complete-contract gate, explicit source correspondence, regression cases, and UNKNOWN blocking eligibility. |
| Compiler/catalogue drift or unstable SDK behavior | Pin the stock distribution/configuration, qualify complete resource contracts through public behavior rather than version ordering or catalogue internals, isolate the compiler boundary, and refresh evidence on relevant changes. |
| Host dependency conflicts or compilation overhead | Actual-host qualification and measured cold/warm latency/memory budgets. |
| Late service validation or state races | Mandatory read preflight reduces avoidable failures; preserve explicit partial-failure and retry-identity behavior. |
| Legacy behavior differs from generic resource output | Inspect and test each selected command, surface, parameter set, and execution mode. |

The following implementation details remain to be resolved within the agreed
boundaries:

- Exact generated C# input wrappers/builders, presence representation, and typed
  symbolic-reference API.
- Shared-validator generation/accessor mechanism and integration points,
  including tests for API-visible validation changes.
- Qualified host/dependency matrix, compiler packaging details, and measured
  performance budgets.
- Bicep-team confirmation of the public qualification protocol, validation
  blind spots, supported emitter source correspondence, and the shipping
  compiler interface and lock-manifest packaging mechanism.
- Per-workflow capability evidence and output/mode baselines. Resource
  qualification alone does not establish that every legacy workflow is
  expressible in one deployment.

## References

### Bicep team review

- [Design confirmations and integration questions](bicep-team-design-review.md)

### Existing implementation evidence

- [C# model emission](../../toolkit/packages/generator/src/Generation/Generators/ModelGenerator.cs)
- [IR-to-C# type mapping](../../toolkit/packages/generator/src/Generation/IrTypeMapper.cs)
- [TypeSpec constraint extraction](../../toolkit/packages/typespec-emitter/src/constraints.ts)
- [HTTP record/playback interceptor](../../tests/Tests.Recording/RecordPlaybackInterceptor.cs)
- [Current request matching](../../tests/Tests.Recording/RequestMatcher.cs)
- [Public IP pilot live recording and playback](../../tests/Scenario.Tests/Network/PublicIpBicepLiveScenarioTests.cs)

### Bicep compilation and resource semantics

- [Bicep compilation and comparison with ARM JSON](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/overview#how-bicep-works)
- [Public CLI build, parameter compilation, configuration, and diagnostics](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/bicep-cli)
- [Programmatic compilation with JSON-RPC](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/bicep-cli-jsonrpc)
- [ARM template structure and languageVersion 2.0](https://learn.microsoft.com/en-us/azure/azure-resource-manager/templates/syntax)
- [ARM explicit and implicit resource dependencies](https://learn.microsoft.com/en-us/azure/azure-resource-manager/templates/resource-dependency)
- [Inspected compiler release catalogue dependencies](https://github.com/Azure/bicep/blob/v0.49.2/src/Directory.Packages.props)
- [Inspected Azure.Bicep.Types.Az 0.2.972 source snapshot](https://github.com/Azure/bicep-types-az/tree/e899dc9a90c3e22771577f4eb295bce3b95102dc)
- [Official catalogue generation and resource update workflow](https://github.com/Azure/bicep-types-az/blob/51f2b3c91102d8294481435f6b8d1575fad3bee6/.github/workflows/update-types.yml)
- [TypeSpec breaking-change and compatibility policy](https://typespec.io/docs/handbook/breaking-change-policy/)
- [TypeSpec service and versioned-library projections](https://azure.github.io/typespec-azure/docs/getstarted/azure-core/step09/)
- [Resource dependencies](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/resource-dependencies)
- [NuGet compiler support warning](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/install#install-the-nuget-package)
- [Evaluated Azure.Bicep.Core 0.49.2 package](https://www.nuget.org/packages/Azure.Bicep.Core/0.49.2)
- [Name generation pattern](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/patterns-name-generation)
- [`newGuid()` redeployment behavior](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/bicep-functions-string#newguid)

### ARM validation, execution, and failure behavior

- [Preflight validation](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/deploy-preflight)
- [Preflight limitations](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/deploy-preflight#limitations)
- [Documented partial deployment from a missing reference](https://learn.microsoft.com/en-us/azure/azure-resource-manager/troubleshooting/quickstart-troubleshoot-arm-deployment#fix-deployment-error)
- [Resource IDs do not verify existence](https://learn.microsoft.com/en-us/azure/azure-resource-manager/troubleshooting/error-not-found#solution-2-set-dependencies)
- [Deployment create/update operation](https://learn.microsoft.com/en-us/rest/api/resources/deployments/create-or-update?view=rest-resources-2025-04-01)
- [Asynchronous ARM execution](https://learn.microsoft.com/en-us/azure/azure-resource-manager/management/async-operations)
- [Deployment modes](https://learn.microsoft.com/en-us/azure/azure-resource-manager/templates/deployment-modes)
- [Incremental deployment behavior](https://learn.microsoft.com/en-us/azure/azure-resource-manager/templates/deployment-modes#incremental-mode)
- [Deployment cancellation](https://learn.microsoft.com/en-us/rest/api/resources/deployments/cancel?view=rest-resources-2025-04-01)

### Historical legacy execution references

These support the inspected execution/failure behavior; they do not replace
per-command output and mode qualification.

- [CLI VM deployment](https://github.com/Azure/azure-cli/blob/cca7474e4aeaeb9ea9b666cf7a6f95dbcaf69a74/src/azure-cli/azure/cli/command_modules/vm/custom.py)
- [PowerShell Service Fabric deployment](https://github.com/Azure/azure-powershell/blob/17f8c7ffad7dda8bb7a6de27d056cb134cefbee7/src/ServiceFabric/ServiceFabric/Commands/NewAzureRmServiceFabricCluster.cs)

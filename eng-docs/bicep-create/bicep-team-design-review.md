# Bicep-backed create commands: Bicep team design review

**Status:** Discussion brief; assumptions and integration choices are subject to
review. Production implementation and qualification are pending.

**Audience:** Bicep and TypeSpec-to-Bicep maintainers.

**Prepared:** 2026-12-15.

## Purpose

Ask the Bicep team to challenge the critical choices below, identify
counterexamples, and distinguish fundamental limitations from current tooling
gaps. Confirm the architecture before discussing specific extension APIs.

The [production design](bicep-create-design.md) provides the broader context.
The [POC evidence](bicep-create-poc-design.md) demonstrates selected cases, not
complete resource coverage or production readiness.

## Design overview

AzClips is building resource-create commands using dynamically composed Bicep.

1. **Build time:** Process selected TypeSpec resource-create contracts and
   generate Bicep types, reusable typed resource inputs, and explicit bindings
   between their representations. Qualify the selected resource/API version
   against the pinned generation and compilation toolchain.
2. **Runtime composition:** Command customization selects resources, supplied
   properties, create/reference choices, and relationships through typed inputs.
   The composition layer generates parameterized Bicep; customization authors
   do not construct Bicep strings or ARM expressions manually. TypeSpec does not
   run during command execution.
3. **Compilation and execution:** Compile the selected graph to ARM JSON and
   submit one incremental ARM deployment after read-only preparation. Bicep
   handles language-level processing; ARM executes the graph.

The graph shows the proposed process, not completed implementation. Each step
names its task and tool/dependency. Dashed amber boxes mark integration choices
for Bicep team review.

```mermaid
flowchart LR
    accTitle: Resource-create process and critical tool dependencies
    accDescr: Build-time TypeSpec processing generates Bicep types and typed inputs. A pinned compiler and catalogue qualify the resource contract. Runtime customization composes and compiles Bicep, while separate parameter values join ARM JSON only at deployment submission.
    subgraph build["Build time - generate, qualify and package"]
        direction TB
        contract["Compile TypeSpec<br/>Tool: compiler + ARM libraries<br/>Pinned sources + API version"]
        emit["Emit types + source map<br/>Tool: typespec-bicep<br/>POC patch; official hook open"]
        generate["Generate typed inputs + bindings<br/>Tool: AzClips codegen<br/>Preserve create semantics"]
        toolchain["Pin compiler + catalogue<br/>Dependency: compatible versions<br/>Open: type alignment"]
        audit["Audit full writable contract<br/>Tool: AzClips gate + compiler probes<br/>FAIL / UNKNOWN blocks use"]
        assets["Package qualified assets<br/>Inputs, bindings + provenance<br/>Include offline compiler assets"]
        contract --> emit --> generate --> audit
        toolchain --> audit
        audit -->|PASS| assets
    end

    subgraph runtime["Runtime - no TypeSpec processing"]
        direction TB
        prepare["Prepare typed resource graph<br/>Tool: AzClips customization<br/>Read-check existing references"]
        compose["Compose parameterized Bicep<br/>Tool: AzClips composer<br/>Symbols, scopes + references"]
        compile["Compile + inspect diagnostics<br/>Tool: pinned Bicep compiler<br/>Core vs JSON-RPC: open"]
        parameters["Bind concrete parameter values<br/>Tool: generated bindings<br/>No secrets in Bicep source"]
        deploy["Submit incremental deployment<br/>Tool: ARM deployments<br/>Execute resource graph"]
        prepare --> compose --> compile
        prepare -->|Values| parameters
        compile -->|ARM JSON| deploy
        parameters -->|Separate parameters| deploy
    end

    build --> runtime

    classDef dependencyNode fill:#dbeafe,stroke:#2563eb,color:#172554
    classDef processNode fill:#f3e8ff,stroke:#9333ea,color:#3b0764
    classDef artifactNode fill:#dcfce7,stroke:#16a34a,color:#14532d
    classDef gateNode fill:#fef3c7,stroke:#d97706,color:#78350f
    classDef reviewNode fill:#fef3c7,stroke:#d97706,color:#78350f,stroke-dasharray:5 3
    classDef serviceNode fill:#cffafe,stroke:#0891b2,color:#164e63
    class contract,toolchain dependencyNode
    class generate,prepare,compose processNode
    class assets,parameters artifactNode
    class audit gateNode
    class emit,compile reviewNode
    class deploy serviceNode
    style build fill:#f8fafc,stroke:#64748b,color:#0f172a
    style runtime fill:#f8fafc,stroke:#64748b,color:#0f172a
```

Generated Bicep types do not automatically populate the compiler catalogue.
Our preferred direction, pending team endorsement, is to supply a catalogue
generated from the selected TypeSpec contracts. A qualified stock catalogue is
the explicit build/release fallback, not an automatic runtime substitution.
Qualification must establish contract alignment, and runtime compilation uses
the same qualified compiler/catalogue lock manifest. Source correspondence and
compiler hosting remain the review topics in sections 6 and 7.

Concrete resource values, including secrets, remain separate deployment
parameters rather than being interpolated into Bicep source. Incremental
deployment is not a property-level patch, transaction, or rollback mechanism.
The design does not assume that every resource or workflow must use this path.

## Architecture confirmations

### 1. Complete TypeSpec-to-Bicep type fidelity

**Decision:** The selected TypeSpec create contract is authoritative. Generated
Bicep types must preserve all meaningful information needed to create the
resource correctly, rather than only common properties or sampled inputs.

> Does the TypeSpec-to-Bicep emitter preserve that complete create contract?
> What information is omitted, narrowed, transformed incorrectly, or dependent
> on supplemental metadata?

Topics to confirm:

- Complete writable properties, including nested objects, arrays, dictionaries,
  unions, and discriminators.
- Requiredness, create/read visibility, write-only properties, and omission
  versus explicit `null`.
- Value types, fixed/extensible enums, constraints, and sensitivity metadata.
- Selected API version, resource identity, parent, and scope.
- Handwritten corrections or resource-specific knowledge needed beyond
  TypeSpec.

Distinguish fixable emitter defects from fundamental limitations of the Bicep
type representation. Required create context outside the body may not belong
in a resource-type property; identify any resulting semantic gap explicitly
rather than assuming every HTTP input maps to a Bicep field.

### 2. Contract consistency through compilation

**Decision:** Qualify generated types and compiler resource definitions together
for the selected resource API version. Do not silently downgrade versions or
treat missing/untyped definitions as demonstrated contract support.

The compiler's bundled Azure catalogue comes from the official
`Azure/bicep-types-az` repository, which supports both TypeSpec and
Swagger/AutoRest generation. Emitting our own types through its TypeSpec
emitter does not automatically make the compiler consume them.

**Preferred direction, subject to review:** Supply our generated Azure resource
catalogue to the compiler, preserving ordinary ARM resource emission and
resource-derived typing such as `resourceInput<>`. The fallback is a qualified
stock compiler/bundled catalogue combination selected at build/release time.
Neither route permits silent runtime switching or unproven contract coverage.

Use one Bicep release as the root compilation baseline and resolve a lock
manifest containing compiler/catalogue identities and hashes, upstream source
revisions, selected resource contracts, and actual generation dependencies.
This simplifies version selection without assuming every catalogue entry was
generated from one TypeSpec or specification revision.

> Is supplying our own catalogue a sound, supported production choice? Can the
> compilation path faithfully support the generated contract at the selected
> API version, without additional narrowing, undocumented transformations, or
> untyped gaps?

Confirmations:

- Which supported integration loads a supplied Azure catalogue offline while
  retaining normal ARM output and resource-derived types? What compatibility
  commitments apply to its package format and compiler transformations?
- Can a compiler release be the root of a reliably resolvable provenance chain
  to its bundled catalogue, generation dependencies, and specification inputs?
  Which metadata is guaranteed, including for partial catalogue updates?
- Is per-resource contract qualification the right boundary rather than a rule
  that our TypeSpec compiler cannot be newer than the catalogue's generation
  toolchain? New API fields do not inherently require new TypeSpec syntax, and
  newer TypeSpec processing does not inherently change an existing contract.

Eligibility requires complete writable-contract evidence for the pinned
resource/API/source/toolchain and active catalogue combination. Check complete
field semantics, required source features, catalogue loading/format, and ARM
lowering; matching version labels or a few compiling examples are insufficient.
Missing or unproven coverage blocks eligibility. Compiler warnings and errors
also block qualification, even when ARM JSON is emitted successfully. Please
challenge whether these checks miss important failure classes.

### 3. Bicep versus ARM templates as the construction layer

**Decision:** Generate reusable resource building blocks at build time, then
compose and compile Bicep for the invocation's selected graph.

Existing modules using reusable, prewritten ARM templates are an important
comparison point. We want to challenge why Bicep is the better construction
layer, not merely confirm that runtime Bicep generation is possible.

> For our dynamically selected resource graphs, should we compose Bicep rather
> than author, generate, or compose parameterized ARM templates directly? Which
> concrete benefits justify shipping and running the Bicep compiler, and when
> would you recommend ARM templates instead?

Compare:

- How much symbolic references, dependency inference, scope/name handling, type
  checking, and expression lowering reduce our implementation work compared
  with reusable ARM templates, and what logic we still need in either approach.
- Why existing modules choose prewritten ARM templates, and whether those
  reasons also apply to our resource graphs, reuse, and maintenance needs.
  Distinguish directly authored ARM templates from ARM JSON published after
  Bicep compilation when reviewing examples.
- Whether those benefits outweigh compiler packaging, host integration,
  compatibility, runtime latency/memory, and diagnostic obligations.

The deployed artifact remains an ARM template. This choice adds compiler
packaging and runtime compilation costs; it does not change ARM execution
semantics or provide transactional guarantees.

### 4. Typed resources and explicit relationships for composition

**Decision:** Customization supplies command policy, resource selection, and
explicit relationships. The composition layer translates those choices without
guessing policy or inferring relationships from arbitrary ID strings.

Existing parents and dependencies remain references unless an update is
explicitly intended. Deployment-time values, such as a newly created identity's
`principalId`, use typed references or expressions rather than invented
concrete values.

> Are these abstractions sufficient, or are there important resource-specific
> composition rules that generated types do not describe?

Review representative cases:

- A new subnet under an existing VNet without redeploying the VNet.
- An existing subnet with a new NIC and VM, or an existing NIC with a new VM.
- Child and extension resources, cross-scope relationships, and repeated
  resources.
- Dependencies on values available only during deployment.

Identify cases that inherently require separate provisioning stages or
imperative operations rather than assuming every workflow fits one deployment.

### 5. Parameterization and validation boundaries

**Decision:** Keep concrete resource values separate from generated source.
Preserve omission/null semantics, nested structures, and sensitivity through
binding and compilation.

Concrete inputs receive contract validation. Deployment-time expressions
receive type/binding checks; compilation alone does not establish that their
future values or service-side conditions are valid.

> Are there meaningful create inputs or constraints that this parameterized
> approach cannot preserve correctly? Are there additional validation blind
> spots that undermine the design?

Confirm our understanding of what Bicep checks versus what remains for ARM or
the resource provider. We are not asking Bicep to guarantee service acceptance
or detect every failure before provisioning.

## Integration and support

Discuss these after the architectural assumptions above.

### 6. Supported source-correspondence hooks

> Can you provide or endorse a supported mechanism to associate generated Bicep
> resource/type properties with their originating TypeSpec declarations,
> without patching the emitter?

The POC's [integration patch](../../toolkit/tools/typespec-bicep/integration.patch)
exports resource discovery and generation functions and adds a property-source
observer. It patches the TypeSpec-to-Bicep emitter, not the Bicep compiler.

The correspondence needs to identify:

- The emitted property and its containing type, not merely its name.
- Corresponding PUT/GET source properties, including merged or inherited
  properties.
- Resource-name, synthesized-identity, and discriminator properties, including
  cases with no direct source property.
- Source correspondence across API-version projections and shared/recursive
  models, with collection and union context preserved where needed.

Questions:

- Would you recommend a callback, public programmatic generation API, or emitted
  mapping file?
- Can resource discovery and type generation expose supported public entry
  points?
- What source-identity and compatibility guarantees could the mechanism
  provide, including across version projections?

We are open to the team's preferred design, not asking for adoption of the exact
patch. Resource-discovery correctness fixes in that patch need separate
upstream triage.

### 7. Recommended compiler integration

> What compilation interface do you recommend for a shipping application that
> repeatedly composes and compiles Bicep at runtime?

Our provisional preference was a pinned in-process `Azure.Bicep.Core` adapter.
The official documentation describes Core as unsupported as a stable SDK,
whereas the documented JSON-RPC interface offers protocol compatibility
guarantees. Hosting remains open to review; public availability alone is not a
support commitment.

Questions:

- Should we use JSON-RPC and `Azure.Bicep.RpcClient` instead? Is a stable
  in-process interface available or planned?
- Can the recommended approach use packaged, pinned local compiler/catalogue
  assets with no automatic downloads or remote restoration?
- What lifecycle, concurrency, cancellation, and failure-recovery guarantees
  apply?
- What compatibility commitments apply to structured diagnostics and
  configuration? We must inspect diagnostics rather than only process success.
- Are there host-isolation, dependency, or cold/warm performance considerations
  that should change the architecture?

The documented RPC metadata/graph methods describe Bicep files; they do not
themselves provide the TypeSpec-source correspondence requested above.

## Desired meeting outcomes

- Confirmed or corrected architectural assumptions, with concrete exceptions.
- A distinction between fundamental limitations and actionable tooling defects.
- An endorsed direction for source correspondence and compiler integration.
- Named owners and follow-up work for extension proposals, defects, and any
  questions requiring ARM or resource-provider confirmation.
- Clear compatibility expectations for the selected integration boundaries.

## Supporting references

- [POC source-correspondence bridge](../../toolkit/tools/typespec-bicep/create-bindings.mjs)
- [Compiler/catalogue association and diagnostic probes](../../toolkit/tools/typespec-bicep/compiler.mjs)
- [Inspected upstream emitter entry point](https://github.com/Azure/bicep-types-az/blob/51f2b3c91102d8294481435f6b8d1575fad3bee6/src/typespec-bicep/src/index.ts)
- [Inspected upstream type generator](https://github.com/Azure/bicep-types-az/blob/51f2b3c91102d8294481435f6b8d1575fad3bee6/src/typespec-bicep/src/type-generator.ts)
- [Inspected compiler release catalogue dependencies](https://github.com/Azure/bicep/blob/v0.49.2/src/Directory.Packages.props)
- [Inspected Azure.Bicep.Types.Az 0.2.972 source snapshot](https://github.com/Azure/bicep-types-az/tree/e899dc9a90c3e22771577f4eb295bce3b95102dc)
- [TypeSpec compatibility policy and emitter caveats](https://typespec.io/docs/handbook/breaking-change-policy/)
- [Programmatic Bicep usage with JSON-RPC](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/bicep-cli-jsonrpc)
- [Core NuGet package support warning](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/install#install-the-nuget-package)

The upstream links pin the source inspected during preparation. They are
evidence of that revision, not a claim that every limitation persists in a
future release or that the team has endorsed this design.

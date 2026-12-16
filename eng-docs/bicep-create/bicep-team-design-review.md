# Bicep-backed create commands: Bicep team design review

**Status:** Proposed architecture for Bicep-team confirmation. Production
implementation and qualification are pending.

**Audience:** Bicep and TypeSpec-to-Bicep maintainers.

## Review request

Please confirm or challenge this proposal: generate typed resource inputs and
bindings from our selected TypeSpec create contracts, qualify them against a
pinned stock Bicep compiler through public compilation interfaces, and compose
parameterized Bicep at runtime.

Treat the compiler and its bundled Azure catalogue as one opaque, qualified
distribution. We want to establish observable compatibility without depending
on catalogue internals, reconstructing its generation history, or replacing its
resource definitions. Identify unsound assumptions, missing qualification
evidence, and supported integration boundaries.

The [production design](bicep-create-design.md) provides the broader context.
The [POC evidence](bicep-create-poc-design.md) demonstrates selected cases, not
complete resource coverage or production readiness.

## Proposed architecture

AzClips is building resource-create commands using dynamically composed Bicep.

1. **Build time:** Process selected TypeSpec resource-create contracts and
   enrich the existing codegen IR. Reuse the official `typespec-bicep` emitter
   for derived schemas/source correspondence and generate reusable typed
   resource inputs and explicit bindings. Our emitted type files are generation
   inputs; they do not replace the compiler's bundled catalogue.
2. **Build-time qualification:** Independently audit source/IR coverage and
   generate valid variant fixtures through the actual typed inputs, composer,
   validator, and parameter serializer. Derive compiler-negative controls by
   mutating those Bicep/parameter fixtures. Run public compiler probes; require
   zero diagnostics for positive cases and expected diagnostics for negative
   controls. Check positive ARM/parameter outputs against
   independently expected source paths and values. Package assets only after
   complete source/case coverage and all checks pass; FAIL / UNKNOWN blocks use.
   The [qualification protocol](#proposed-qualification-protocol) details these
   architectural stages.
3. **Runtime composition:** Command customization selects resources, supplied
   properties, create/reference choices, and relationships through typed inputs.
   The composition layer generates parameterized Bicep; customization authors
   do not construct Bicep strings or ARM expressions manually. TypeSpec does not
   run during command execution.
4. **Compilation and execution:** Use the same qualified compiler distribution
   and configuration to compile the selected graph to ARM JSON. Submit one
   incremental ARM deployment after shared input validation and mandatory
   read-only existing-reference preflight. Bicep processes the language; ARM
   executes the graph.

The graph shows the proposed process, not completed implementation. Each step
names its task and tool/dependency. Dashed amber boxes mark integration choices
for Bicep team review.

```mermaid
flowchart LR
    accTitle: Resource-create process and critical tool dependencies
    accDescr: An independent source and IR inventory drives variant and negative-control fixtures through the real generated composition path. Public compiler probes feed diagnostic and positive ARM/parameter checks. Only complete passing coverage can package assets for runtime.
    subgraph build["Build time - generate, qualify and package"]
        direction TB
        contract["Compile TypeSpec + extract IR<br/>Tool: compiler + ARM libraries<br/>Pinned sources + API version"]
        emit["Emit types + source map<br/>Tool: typespec-bicep<br/>POC patch; official hook open"]
        generate["Generate typed inputs + bindings<br/>Tool: AzClips codegen<br/>Preserve create semantics"]
        inventory["Audit source + IR coverage<br/>Independent expected contract<br/>Writable paths + semantics"]
        cases["Build valid variant fixtures<br/>Actual typed inputs + composer<br/>Exercise validator + serializer"]
        negatives["Derive compiler-negative controls<br/>Mutate Bicep or parameter fixtures"]
        toolchain["Pin stock compiler distribution<br/>Bundled Azure catalogue<br/>No custom catalogue injection"]
        probes["Compile typed fixtures<br/>Public build + build-params<br/>Pinned config; no restore"]
        diagnostics["Check diagnostics<br/>Positive: zero diagnostics<br/>Negative: expected diagnostics"]
        outputs["Check ARM + separate parameters<br/>Expected wire paths + marker values<br/>Reject dropped or swapped values"]
        audit{"Complete source + case coverage<br/>and all checks pass?"}
        assets["Package qualified assets<br/>Inputs, bindings + provenance<br/>Include offline compiler assets"]
        blocked["Not eligible<br/>Resolve missing or unproven support"]
        contract --> emit --> generate --> cases
        contract --> inventory --> cases
        cases -->|Positive fixtures| probes
        cases --> negatives -->|Negative fixtures| probes
        toolchain --> probes
        probes --> diagnostics --> audit
        probes -->|Positive outputs| outputs --> audit
        inventory --> outputs
        inventory --> audit
        cases -->|Coverage evidence| audit
        audit -->|PASS| assets
        audit -->|FAIL / UNKNOWN| blocked
    end

    subgraph runtime["Runtime - no TypeSpec processing"]
        direction TB
        prepare["Prepare typed resource graph<br/>Tool: AzClips customization<br/>Read-check existing references"]
        compose["Compose parameterized Bicep<br/>Tool: AzClips composer<br/>Symbols, scopes + references"]
        compile["Compile + inspect diagnostics<br/>Tool: same pinned compiler<br/>Shipping interface: open"]
        parameters["Bind concrete parameter values<br/>Tool: generated bindings<br/>No secrets in Bicep source"]
        deploy["Submit incremental deployment<br/>Tool: ARM deployments<br/>Execute resource graph"]
        prepare --> compose --> compile
        prepare -->|Values| parameters
        compile -->|ARM JSON| deploy
        parameters -->|Separate parameters| deploy
    end

    assets --> prepare
    assets -.->|Same packaged compiler| compile

    classDef dependencyNode fill:#dbeafe,stroke:#2563eb,color:#172554
    classDef processNode fill:#f3e8ff,stroke:#9333ea,color:#3b0764
    classDef artifactNode fill:#dcfce7,stroke:#16a34a,color:#14532d
    classDef gateNode fill:#fef3c7,stroke:#d97706,color:#78350f
    classDef blockedNode fill:#fee2e2,stroke:#dc2626,color:#7f1d1d
    classDef reviewNode fill:#fef3c7,stroke:#d97706,color:#78350f,stroke-dasharray:5 3
    classDef serviceNode fill:#cffafe,stroke:#0891b2,color:#164e63
    class contract,toolchain dependencyNode
    class generate,cases,negatives,probes,prepare,compose processNode
    class assets,parameters artifactNode
    class inventory,diagnostics,outputs,audit gateNode
    class blocked blockedNode
    class emit,compile reviewNode
    class deploy serviceNode
    style build fill:#f8fafc,stroke:#64748b,color:#0f172a
    style runtime fill:#f8fafc,stroke:#64748b,color:#0f172a
```

Pin the compiler release, distribution/dependency hashes, explicit configuration,
our source/API selections, and our resolved generation dependencies. The bundled
catalogue is part of that compiler distribution, not an independently upgraded
dependency. We do not require its per-entry TypeSpec/Swagger provenance to
qualify our artifacts. Our own generation provenance must remain reproducible.

If the stock compiler does not support a selected contract, qualification fails
or remains UNKNOWN. Do not silently downgrade API versions, inject another
catalogue, drop inputs, or switch provisioning strategies to obtain a pass.
Source correspondence and shipping compiler hosting remain open below.

Concrete resource values, including secrets, remain separate deployment
parameters rather than being interpolated into Bicep source. Incremental
deployment is not a property-level patch, transaction, or rollback mechanism.
The design does not assume that every resource or workflow must use this path.

## Proposed qualification protocol

The coverage oracle is the selected TypeSpec contract and its verified IR
inventory, not the generated bindings being tested. Preserve source/IR
structural checks and shared contract validation; compilation is additional
evidence, not a replacement for them.

| Gate | Required evidence |
| --- | --- |
| Complete source coverage | Account for every writable member, type/constraint, identity, scope, and relevant create input outside the body. Exclude response-only fields. Detect omissions before generating test expectations from bindings. |
| Valid variant coverage | Exercise the actual generated inputs/composer with every writable field represented in valid cases. Cover nested objects, arrays/maps, union/discriminator branches, and omission/null. One all-parameters fixture cannot represent mutually exclusive cases. |
| Strict public compilation | Compile typed resource declarations and `.bicepparam` fixtures with a pinned, explicit configuration. Require successful output and zero diagnostics, including warnings. Enable appropriate linter rules, but do not mistake linting for schema/type validation. |
| Binding and ARM output preservation | Use distinguishable parameter references/values and independently expected wire paths. Inspect resource properties and separate parameters for drops, swaps, unwanted defaults, and changed structure. Do not depend on private compiler metadata. |
| Negative controls | Require expected diagnostics for compiler-visible wrong types, missing required values, invalid branches, and unknown properties where a closed shape is expected. Test constraints outside compiler enforcement through the shared validator. Unexpected acceptance needs investigation, not an automatic pass. |

Illustrative build-time invocations, using a proposed qualification configuration:

```powershell
bicep build .\probe.bicep --stdout --no-restore --config .\qualification.bicepconfig.json --diagnostics-format sarif
bicep build-params .\probe.bicepparam --stdout --no-restore --config .\qualification.bicepconfig.json --diagnostics-format sarif
```

Inspect structured diagnostics rather than only the exit code: missing-schema,
wrong-type, and unknown-property diagnostics can be warning-only. Do not use
`any()`, diagnostic suppressions, or untyped escape hatches to obtain acceptance.
The policy is explicit checks plus zero diagnostics, not an assumed universal
"strictest mode" switch.

`build-params --stdout` returns an envelope containing serialized `templateJson`
and `parametersJson`; parse and inspect both. These parameter files are
qualification fixtures, not a requirement to use `.bicepparam` at runtime.
Compiling Bicep does not validate arbitrary external ARM JSON parameter values.
Also test the actual runtime parameter serializer and shared value validator.

Resource outcomes remain PASS / FAIL / UNKNOWN; missing or unproven coverage
blocks eligibility. Requalify relevant changes to our contract, generator,
bindings, compiler distribution, or configuration.

### Limits and separate release conditions

- Finite fixtures are not a proof over all values, recursive structures, or
  workflows. PASS requires complete source-contract accounting and explicit
  evidence for each claimed guarantee, not merely passing examples.
- A compiler may accept same-typed swapped fields or omitted optional fields.
  Binding/output checks must catch these; source coverage must detect fields
  missing from both generation and its fixtures.
- Untyped/open definitions and constraints not enforced by Bicep need explicit
  treatment. Do not call them compiler-validated or silently waive missing
  evidence. Known metadata loss remains a defect.
- Resource qualification does not qualify every graph. Test claimed
  create/reference, parent/scope, dependency, and symbolic-value combinations.
- Shared concrete-value validation, read-only reference preflight, focused ARM/
  live deployment evidence, legacy command compatibility, and the compiler-host
  readiness gate remain separate responsibilities. Neither compilation nor this
  proposal guarantees service acceptance, transactional execution, or rollback.

The existing [compiler probes](../../toolkit/tools/typespec-bicep/compiler.mjs)
and [template tests](../../toolkit/tools/typespec-bicep/test/template.test.mjs)
demonstrate selected mechanics, not this full protocol. The
[POC configuration](../../toolkit/tools/typespec-bicep/compiler-config.json)
currently disables the core linter, and some POC checks use catalogue/private
metadata; the production gate must not inherit those as required interfaces.

## Alternatives considered

These are not selected as the proposal's compatibility foundation. They are
not claims that the alternatives are technically impossible.

| Alternative | Why not selected |
| --- | --- |
| Supply our own TypeSpec-generated Azure catalogue to the compiler | Adds catalogue-format/loading/support obligations and requires proving ordinary ARM emission and resource-derived typing still work. Unnecessary if the stock distribution qualifies. Deferred; reconsider only through an explicit design change, not automatic fallback. |
| Recover exact catalogue sources/dependencies and replay official generation | Couples qualification to mixed TypeSpec/Swagger pipelines, partial updates, and historical metadata availability. Useful for investigation, but not required to test the compiler we actually ship. Retain provenance for our own generation and packaged compiler assets. |

## Questions for the Bicep team

### 1. Is this qualification boundary sound, and what public checks are missing?

> Is source-derived coverage plus strict public compilation, negative controls,
> and ARM/parameter binding checks a sound way to qualify our generated
> artifacts against your stock compiler without reproducing catalogue internals?

- What additional evidence would you require, or which guarantees would you
  explicitly say this cannot establish?
- Which supported commands, configuration, and analyzer rules provide the
  strongest applicable checks? Does `.bicepparam` validation exercise all
  relevant nested/resource-derived types, unions, nullability, and constraints?
- Where do open/untyped definitions, inferred widening, missing schemas,
  parameter boundaries, or compiler transformations permit acceptance without
  meaningful validation? Which blind spots have no diagnostic?
- Are there recommended public tests for sensitivity and constraint propagation
  without relying on compiler-generated metadata? Identify known catalogue/
  compiler defects and checks that belong in our validator, ARM, or the provider.

We are not asking finite samples to prove universal equivalence or asking the
compiler to guarantee service acceptance.

### 2. Which dynamic compositions or create semantics do not fit this approach?

> Should runtime composition of parameterized Bicep for a selected resource
> graph work as proposed? Which language, ARM, or resource-provider restrictions
> require us to reject a workflow even if individual resources compile?

Please challenge these representative cases:

- A new subnet under an existing VNet without redeploying the VNet.
- An existing subnet with a new NIC and VM, or an existing NIC with a new VM.
- Child/extension resources, repeated resources, cross-scope relationships, and
  dependencies on deployment-time values such as a new identity's `principalId`.
- Required create context outside the body, HTTP preconditions, or imperative
  actions that cannot be represented faithfully by an ARM resource deployment.

Customization supplies policy and explicit relationships; it does not infer
them from arbitrary ID strings. Existing dependencies remain references unless
an update is intended. Identify fundamental limitations versus current defects,
known ARM-versus-service API gaps, and cases needing separate stages. Point to
issues/guidance and ARM or provider owners where appropriate.

### 3. Can we obtain supported source correspondence from the emitter?

> Can `typespec-bicep` provide or endorse public resource-discovery/generation
> entry points and a mechanism mapping emitted properties to their originating
> TypeSpec declarations, without our patching the emitter?

The gates verify mappings; they do not supply the correspondence needed to
generate them. This request concerns our own pinned emitter run, not recovery of
the compiler catalogue's sources.

The POC's [integration patch](../../toolkit/tools/typespec-bicep/integration.patch)
adds a property-source observer and exports generation/discovery functions. We
need containing-type/property identity, merged PUT/GET sources, inherited
members, resource-name/identity/discriminator roles, and correspondence across
version projections and shared/recursive collection/union shapes. Some
synthesized members have no direct source property.

Would you recommend a callback, emitted mapping file, or another API? What
source-identity and compatibility guarantees can it offer? We are open to your
preferred mechanism; separate resource-discovery fixes in the patch need
independent triage.

### 4. What supported compiler integration should we ship?

> For repeated runtime compilation from our CLI and PowerShell hosts, should we
> use the documented JSON-RPC interface and `Azure.Bicep.RpcClient`, or another
> supported interface?

The documentation describes stable JSON-RPC request/result contracts and reuse
of a compiler process. `Azure.Bicep.Core` is public but unsupported as a stable
SDK; we no longer presume in-process Core is the preferred shipping boundary.

- Can the recommended integration use only pinned, packaged offline assets,
  with explicit configuration and no automatic downloads/restoration? How
  should we preserve parity with the CLI qualification reference?
- What lifecycle, concurrent-request, cancellation, recovery, and process/
  dependency-isolation practices do you recommend?
- What compatibility guarantees apply to configuration and complete structured
  diagnostics? Success alone is insufficient; we must see warnings as well.
- Are there caching, cold/warm latency, memory, or host-platform considerations
  that should change the architecture?

The host remains subject to actual CLI/PowerShell compatibility, offline,
reliability, and measured performance gates. RPC metadata/graph methods do not
replace the TypeSpec source-correspondence hook requested above.

## Desired meeting outcomes

- Confirmation or correction of the proposal and qualification protocol, with
  concrete counterexamples, required evidence, and limits on resulting claims.
- Recommended strict public validation configuration and known blind spots.
- Known composition and ARM/API parity boundaries, separated from tooling bugs.
- Supported directions for emitter source correspondence and compiler hosting.
- Named owners and follow-up work for extension proposals, defects, and any
  questions requiring ARM or resource-provider confirmation.
- Clear compatibility expectations for the selected integration boundaries.

## Supporting references

- [POC source-correspondence bridge](../../toolkit/tools/typespec-bicep/create-bindings.mjs)
- [Public Bicep CLI compilation, configuration, and diagnostic options](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/bicep-cli)
- [TypeSpec compatibility policy and emitter caveats](https://typespec.io/docs/handbook/breaking-change-policy/)
- [Programmatic Bicep usage with JSON-RPC](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/bicep-cli-jsonrpc)
- [Core NuGet package support warning](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/install#install-the-nuget-package)

The POC is selected feasibility evidence, not implementation of all proposed
gates. Documentation and public availability do not imply that the Bicep team
has endorsed this architecture or committed to a new support surface.

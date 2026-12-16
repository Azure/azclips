# AzClips: Bicep-backed resource creation

We propose implementing Azure CLI and PowerShell resource-create commands by
composing Bicep at runtime and submitting the compiled ARM template. We would
appreciate your feedback on the design, qualification approach, and supported
integration points below.

## Design

1. **Generate at build time.** Process selected TypeSpec create contracts through
   our existing intermediate representation (IR). Use `typespec-bicep` to emit
   resource-type definitions; our codegen consumes them with IR correspondence
   to generate reusable Bicep source types, typed resource inputs, and bindings.
2. **Qualify before packaging.** Check complete writable-contract coverage
   against the selected create contract in the existing IR. Exercise valid
   variants using our generated Bicep types, derive compiler-negative controls,
   and run public `build` / `build-params` probes. Require zero diagnostics for
   positive cases, expected diagnostics for negative controls, and correct
   ARM/parameter bindings. Only PASS assets are eligible; FAIL / UNKNOWN blocks use.
3. **Compose and deploy at runtime.** Command customization selects resources,
   properties, create/reference choices, and relationships through typed inputs.
   Validate concrete inputs and read-check existing references. Compose Bicep
   source using the required generated types and parameter/resource declarations,
   then pass it to the opaque compiler using its own catalogue and the qualified
   configuration. Submit the resulting ARM template as one incremental
   deployment. TypeSpec does not run at runtime.

```mermaid
flowchart TB
    accTitle: TypeSpec-derived Bicep resource creation
    accDescr: Our TypeSpec-derived types drive Bicep source generation and IR-based qualification. Runtime composition uses those generated types, then passes finished source to an opaque compiler with its own Azure catalogue. Concrete deployment parameters remain separate.
    subgraph build["Build time"]
        source["Selected TypeSpec contract<br/>Captured in existing IR"] --> generate["Generate our Bicep types<br/>Typed inputs + bindings<br/>typespec-bicep + AzClips"]
        generate --> qualify["Qualify generated Bicep<br/>Valid + negative probes<br/>Opaque compiler checks<br/>IR + ARM/parameter coverage"]
        source -->|"Create contract<br/>from existing IR"| qualify
        qualify -->|PASS| assets["Qualified assets"]
        qualify -->|FAIL / UNKNOWN| blocked["Not eligible"]
    end
    subgraph runtime["Runtime"]
        prepare["Prepare typed graph<br/>Validate inputs<br/>Check existing references"]
        compose["Compose Bicep source<br/>Use our generated types"]
        compile["Opaque Bicep compiler<br/>Own Azure catalogue<br/>Same pin + config"]
        parameters["Separate parameter values"]
        deploy["Incremental ARM deployment"]
        prepare --> compose --> compile -->|ARM JSON| deploy
        prepare --> parameters --> deploy
    end
    assets --> prepare
```

## Critical decisions

- **TypeSpec remains authoritative.** Every writable create input and its
  semantics must be accounted for. Unsupported or unproven contracts are not
  eligible; we do not silently drop fields, downgrade API versions, or change
  provisioning strategies.
- **Keep generation separate from compilation.** Our generated types define
  the Bicep parameter/input contract. The pinned stock compiler checks the
  finished source using its own Azure catalogue. We neither derive our input
  types from that catalogue nor install our types into it.
- **Verify more than compilation success.** Compare generated inputs, bindings,
  and ARM/parameters against the existing IR create contract, not expectations
  inferred from those generated bindings. Catch omissions and same-typed swaps;
  finite fixtures alone do not prove complete semantic parity.
- **Keep values and execution responsibilities separate.** Concrete values,
  especially secrets, remain deployment parameters rather than Bicep source.
  Shared value validation and reference preflight remain necessary. Compilation
  does not guarantee future expression values or service acceptance, and ARM
  deployment is not transactional.

We considered two alternatives to the stock-compiler boundary:

- **Supply our own Azure catalogue:** adds catalogue-format, loading, and
  support obligations that are unnecessary if the stock compiler qualifies.
- **Reconstruct and replay official catalogue generation:** ties compatibility
  to mixed TypeSpec/Swagger pipelines and historical metadata rather than
  verifying the compiler distribution we ship.

The [detailed design and qualification protocol](bicep-create-design.md#public-compiler-qualification-protocol)
provide additional context.

## Questions

### 1. Is this a sound qualification approach?

Would coverage against the existing IR create contract, public compilation,
negative controls, and ARM/parameter binding checks adequately qualify our
artifacts against the stock compiler? What additional evidence would you require?

- Which public commands, configuration, and analyzer rules provide the strongest
  checks for generated/imported types, nested parameters, and their assignments
  to catalogue-typed Azure resource declarations?
- Which blind spots lack diagnostics, such as open/untyped definitions, inferred
  widening, or incomplete union, nullability, constraint, and sensitivity checks?
  Which checks must remain in our validator, ARM, or the resource provider?

### 2. Which compositions or create semantics do not fit?

Does dynamically composing and compiling parameterized Bicep at runtime fit its
intended usage? Which language, ARM, or provider restrictions invalidate a
workflow even when its resources compile? In particular:

- New children under existing parents without redeploying the parents, such as
  a subnet under an existing VNet; new NIC/VM graphs using existing dependencies.
- Child/extension resources, repeated resources, cross-scope relationships, and
  deployment-time references such as a new identity's `principalId`.
- Required request context, HTTP preconditions, or imperative actions supported
  by create APIs but not representable in an ARM deployment.

Known gaps, examples requiring separate stages, and relevant issues or guidance
would help us define the supported boundary.

### 3. Can the emitter provide supported source correspondence?

Can `typespec-bicep` expose supported resource-discovery/generation APIs and a
callback or mapping file associating emitted properties with TypeSpec sources,
without requiring a patch?

We need containing-type/property identity, merged PUT/GET and inherited sources,
resource-name/identity/discriminator roles, and correspondence across version
projections and shared/recursive collection/union shapes. How should synthesized
members be represented, and what compatibility guarantees could this API offer?
This concerns our emitter run, not recovery of the compiler catalogue's sources.

### 4. Which compiler integration should we ship?

For repeated compilation from .NET CLI and PowerShell hosts, which integration
do you recommend?

- Invoke a standalone Bicep CLI as a child process for each compilation.
- Reuse a compiler process through JSON-RPC with `Azure.Bicep.RpcClient`.
- Embed the compiler through a supported in-process API, if available or planned.

For CLI-based options, would you recommend a separately installed compiler or a
pinned distribution packaged with AzClips? In either case, we would verify the
executable against our qualified baseline and use explicit configuration.

We need offline operation, complete structured diagnostics, and reliable
concurrency, cancellation, and recovery. What
process/dependency-isolation and caching practices do you recommend, and are
there cold/warm latency, memory, or host-platform constraints we should plan for?

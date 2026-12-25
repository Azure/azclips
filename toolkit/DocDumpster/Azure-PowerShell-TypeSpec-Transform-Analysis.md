# Azure PowerShell TypeSpec transforms: analysis and Azclips behavior proposal

## Purpose and status

Inventory the transforms actually called by Azure PowerShell's **TypeSpec
generation path**, explain what each does, decide whether Azclips needs the
same or similar work, and propose the behavior of Azclips's PS transformer.
Swagger pipeline wiring and the alternate C# SDK pipeline are out of scope.

This is a **new analysis and proposal**, separate from the existing
[AutoRest PowerShell transformer notes](./Autorest_PowerShell_transformers.md).
Those notes provide detailed background on five underlying implementations;
their source citations have been converted to pinned GitHub links, and the
reorder and named-stream sections now record the reviewed Azclips findings
and decisions.
This document establishes the TypeSpec execution sequence from
pinned upstream sources, assesses all eight called transforms, and makes its own
recommendations; informal skip annotations in the older notes are not decisions
for this proposal.

Read section 2 for the executed steps, section 3 for the per-behavior assessment,
and sections 6-7 for the proposed Azclips behavior and single-stage design.

**Architecture requirement:** Azclips should have **one registered PowerShell
transformer step**, after `create-command`, containing ordered internal passes
for all approved PowerShell transformations. Internal helpers and passes are not
separately configurable compiler stages.

**Status:** the adopt/reuse/reject choices and desired behavior below are
proposals for review, not implementation approval or a claim that Azclips has
full Azure PowerShell parity. The tables distinguish observed upstream behavior,
existing coverage, proposed decisions, and work owned outside the PS transformer.
In particular,
implementation PR [#805][pr805] does not yet implement the directive, identity,
completion, or model-presentation capabilities identified below.

**Merge order:** merge this standalone documentation PR into `main` before
#805. The analysis does not depend on merging #805; references to its behavior
describe an unmerged proposal at the pinned revision, not capabilities on `main`.

## 1. Evidence and scope

Sources inspected on 2026-12-16; scope narrowed to TypeSpec on 2026-12-17:

| Baseline | Revision and role |
| --- | --- |
| Azure PowerShell UX examples | [`Azure/azure-powershell@6b9135e7fee102c7593c270185af367546b597a1`][azps]. The [shared Azure configuration][azure-config] and [ElasticSan configuration][elasticsan] illustrate desired defaults and overrides, not proof that their AutoRest configuration executes through the TypeSpec bridge. |
| Generator | [`Azure/autorest.powershell@e1eb117872e89b64227131f8dbaf7fe5cfa2e466`][upstream]. This was upstream `main` at inspection; citations below are immutable links to that revision. |
| Azclips shared source inspected | `721060a8cff9ec1db348ea929d07636e69c1da80`. Shared IR, emitter, flattening, command projection, and generation contracts. The standalone doc branch is based on `main`, not #805. |
| Azclips proposed PS work | [`Azure/azclips#805`][pr805], source baseline `0b1250d60553074cf8202ea0e9c4a6af808197f8`. Includes resolved-cmdlet grouping and family-wide parameter collision fixes; not yet merged. |

This is the **TypeSpec emitter and its direct generator bridge** in
`autorest.powershell`. It is not an inventory of handwritten Azure PowerShell
cmdlets, every service's custom scripts, build/release tasks, or the whole
TypeSpec compiler.

Source inspection establishes behavior; this analysis did not regenerate an
Azure PowerShell module or claim runtime parity.

## 2. Actual TypeSpec path and the Azclips counterpart

### 2.1 Executed call sequence

The [TypeSpec emitter][tsp-emitter] obtains clients, merges configuration, converts
TypeSpec into `PwshModel`, then calls the [generator bridge][tsp-bridge]:

```text
TypeSpec / client-generator context
  -> transformPwshModel
  -> tweakM4Model
  -> tweakModelV2
  -> tweakModelAzure
  -> Inferrer.createCommands
  -> createVirtuals
  -> nameStuffRight
  -> psNamer
  -> modifier
  -> llcsharpV2
  -> powershellV2
```

The bridge calls **eight model transforms (T1-T8) and two generators (G1-G2)**.
The function calls, not Swagger plugin registration or YAML wiring, establish
the inventory and order.

Scope details:

- The adapter [constructs a Modeler-Four-shaped model][tsp-converter]; it does
  not run the Swagger Modeler Four stage. It records HTTP parameters, schemas,
  responses, API versions, paging, and LRO extensions for the common passes.
- The bridge imports the completer implementation but **does not call it**.
  Therefore `add-azure-completers-v2` is **not a TypeSpec transform** and is not
  included in the responsibility inventory. Enum completion emitted by the
  cmdlet generator is a separate behavior, reviewed below.
- The bridge invokes generators directly rather than routing their output
  through the YAML graph's AutoRest-core `text-transform`/`emitter` nodes.
  A Swagger/source-file directive cannot simply be assumed to run on this path.
- Output cleanup and protected custom/test/docs folders are generation
  orchestration, not PS dialect transformation.

### 2.2 What corresponds to the Azclips PS transformer?

The TypeSpec path is the relevant end-to-end comparison, but **not every call
belongs inside the Azclips PS transformer**:

| Upstream work | Azclips counterpart |
| --- | --- |
| TypeSpec conversion plus shared model preparation, flattening, and execution-surface projection in T1-T6 | TypeSpec emitter, shared IR, `seed-ir`, `tweak-ir`, `flatten-model`, `create-command`, and C# source generation, according to ownership. |
| PS naming, invocation/presentation metadata, and authored overrides in T4/T7/T8 | The **one PS transformer after `create-command`**, consuming shared facts. |
| G1/G2 source emission and runtime support | Generators and runtime/host adapters, not additional PS transforms. |

This prevents both duplicating existing Azclips work and dropping PS behavior
merely because upstream happens to implement it in a shared-looking pass.
The detailed review below classifies sub-behaviors, not whole files.

### 2.3 Called implementation inventory

| ID | Called function / implementation | What it produces |
| --- | --- | --- |
| T1 | `tweakM4Model` / [M4 compatibility pass][m4] | Normalized operation parameters, header models, dictionary version annotations, descriptions, exceptions, and no-inline markers. Still called on the TypeSpec-produced model despite its legacy name. |
| T2 | `tweakModelV2` / [general model pass][model] | Service metadata, universal identity model, response/header annotations, polymorphism metadata, and constants. |
| T3 | `tweakModelAzure` / [Azure model pass][azure] | Paging/unwrapping and LRO annotations, adjusted LRO responses, API-version handling, and by-reference markers. |
| T4 | `Inferrer.createCommands` / [command projection][commands] | A separate command-operation collection: verb, noun, variant, cloned parameters, body/expanded/identity/JSON variants, and selected GET+PUT workflows. |
| T5 | `createVirtuals` / [virtual surfaces][virtuals] | Owned/inherited/inlined model properties and operation/body virtual parameters with access paths and lifecycle flags. |
| T6 | `nameStuffRight` / [CLR naming][csnamer] | CLR client/model/enum/member/operation names, namespaces, interfaces, and response-handler declarations. |
| T7 | `psNamer` / [PowerShell naming][psnamer] | Deduplicated nouns, sanitized parameter/property names and aliases, and final virtual-member collision resolution. |
| T8 | `modifier` / [authored modifiers][modifiers] | Selected command/parameter/model/enum presentation overrides, hiding/removal, script metadata, input handlers, format views, and lifecycle notices. |
| G1 | `llcsharpV2` / [low-level generation][llcsharp] | HTTP client/model/serialization C# plus runtime resources. **Generation, not a dialect transform.** |
| G2 | `powershellV2` / [PowerShell generation][powershell] | Cmdlet C#, scripts, project/module assets, and copied PS runtime/dependencies. **Generation, not a dialect transform.** |

## 3. Responsibility review, behavior by behavior

Disposition legend:

- **PS:** include the behavior in the single PS transform, as an internal pass.
- **Shared:** consume existing neutral IR/projections; correct or extend their
  owner when necessary, rather than duplicating that work in PS.
- **Adapter:** execution, binding, formatting, or source generation belongs in a
  host/generator/runtime; PS may describe the intended surface.
- **Skip:** an upstream compatibility workaround or destructive rewrite that
  should not be carried over.
- **Design:** preserve the requirement, but agree a contract/policy before
  implementing it. This is not permission to silently ignore the feature.

These are recommended decisions: **PS** means do the same or similar
presentation work; **Shared/Adapter** means the work is still needed but belongs
elsewhere; **Skip** means do not reproduce the upstream behavior; **Design**
means not supported by the initial transformer until its contract is approved.
Conditional branches in upstream functions are capabilities, not proof that
every TypeSpec service exercises them.

### T1. Modeler Four compatibility

Source: [pass order and implementation][m4].

| ID | Actual upstream behavior | Azclips recommendation / coverage |
| --- | --- | --- |
| T1.1 | Reorders `operation.parameters` against the first request's URL path, using serialized placeholder names. | **Reuse shared; do not port the reorder.** `buildPath()` already emits ordered URI segments whose parameter references resolve by unique name to `IRCommand.parameters`. Future parent/child identity analysis should consume those segments and surrounding literals, not reorder canonical operation or command parameter arrays or add another linking field. See the reviewed reorder decision in the [existing notes](./Autorest_PowerShell_transformers.md). PS positions remain explicit per-set metadata, not an array-order binding rule. |
| T1.2 | Creates a separate header schema for responses without a body schema, storing it in response metadata. | **Skip** this synthetic wire-model change. **Shared/Adapter** for header-aware output: retain canonical response headers and explicitly decide the public result shape. |
| T1.3 | Copies missing API versions onto dictionary schemas; marks certain unversioned dictionary parents skippable. | **Skip.** An M3/M4 generator representation workaround, not a PowerShell command behavior. |
| T1.4 | Removes narrowly matched Modeler Four-generated array/dictionary descriptions. | **Skip** the regex cleanup. Preserve source docs; derive PS help from those docs and explicit overrides. |
| T1.5 | Drops explicit exception responses, keeping only the first-code `default` exceptions. | **Skip.** Keep all source error/status information; the transport/generator owns error handling. |
| T1.6 | Reads `no-inline` directives and marks matching object schemas `skip-inline`. | **Shared.** Reuse `flatten-model`'s `noInline` option; do not maintain a second PS flattening graph. |

### T2. General code-model preparation

Sources: [service/identity/inheritance/header work][model],
[multipart/polymorphism/constants][model-details].

| ID | Actual upstream behavior | Azclips recommendation / coverage |
| --- | --- | --- |
| T2.1 | Normalizes title/service name, initializes command collections, and builds `<Service>Identity` from the union of path parameters; Azure mode adds `id`. | **Shared** for target identity; `seed-ir` already owns it. **Design -> PS/Adapter** for InputObject support: reuse canonical path mappings and an agreed identity binding contract, not a universal model injected into API schemas. Not in #805. |
| T2.2 | Marks object response schemas as return objects. | **Shared.** Read canonical command response/surface types; no second reachability flag is needed solely for PS. |
| T2.3 | Removes duplicate inherited properties, using wire names and limited schema comparisons; conflicting object schemas fail. | **Shared.** Preserve inherited references/overrides in IR and validate there. Do not repair shared models after command generation. |
| T2.4 | Merges response headers into object response models as Header or HeaderAndBody properties, except in storage-pipeline mode. | **Skip** merging headers into wire body models. **Design/Adapter** for compatibility output wrappers or enrichment when legacy output actually requires it. |
| T2.5 | Marks selected multipart binary body members as named streams. | **Skip the legacy annotation.** `isNamedStream` only feeds `namedStreamPropertyName`, which has no active consumer in the pinned repository. A controlled flag comparison produced byte-identical cmdlet C#; a real TypeSpec multipart operation lost its body earlier in the upstream adapter. See the execution findings in the [existing notes](./Autorest_PowerShell_transformers.md). Multipart support remains a separate **Shared/Adapter** concern using canonical part/filename/encoding facts, not these annotations or parameter spelling. |
| T2.6 | Records discriminator roots, descendants, and discriminator values. | **Reuse shared; do not port the annotations.** The added upstream language metadata has no active reader; model generation uses canonical schema fields instead. Reuse existing IR discriminator/subtype maps, parent links, and inherited/overridden property identities. Shared C# inheritance/polymorphism generation is still unimplemented, not PS transformer work. See the verified finding in the [existing notes](./Autorest_PowerShell_transformers.md). |
| T2.7 | Treats required constants and one-value choices as fixed values, and marks certain single-value sealed enums skippable; optional uses prevent skipping the shared enum. | **Command generation, not PS transformation.** Keep single-value enums by default; make omission an option. Hidden required inputs must still send their fixed value. Preserve omitted optional inputs and do not treat open enums as fixed. Keep shared enum schemas; constants in unexpanded bodies also need shared model/serialization support. |

### T3. Azure-specific model preparation

Source: [Azure model pass][azure].

| ID | Actual upstream behavior | Azclips recommendation / coverage |
| --- | --- | --- |
| T3.1 | Converts `x-ms-pageable` into paging metadata; otherwise recognizes direct arrays and selected one-array / array-plus-nextLink object shapes. | **Reuse shared; skip shape inference.** Declared paging and items-only output already use shared IR/projection/runtime; next-link execution currently uses GET. Direct arrays already carry `kind: "array"` in response/command IR and need no extra annotations. The PS adapter supports enumeration. For wrappers, require explicit collection semantics or command-specific compatibility rules, not shape guesses. |
| T3.2 | Marks LROs as job-capable and records final-state options. | **Reuse shared.** LRO metadata already exists in operation IR and command steps. PS generation can derive `-AsJob` and `-NoWait` for supported LRO commands and parameter sets, without new IR flags or a PS annotation pass. Shared no-wait execution and the PS job adapter still need implementation; reuse existing polling. |
| T3.3 | Removes initial 201/202 LRO responses; adds a synthetic 200 for POST/DELETE when absent. | **Skip** rewriting canonical responses. Model initial/poll/final behavior explicitly and let the runtime interpret it. |
| T3.4 | Makes a single `api-version` a constant; otherwise marks version selection for profile handling. | **Shared.** Use source/operation API-version stamps. **Design/Adapter** if dynamic PS API-version selection is needed; do not invent a latest-version default or add an ordinary public parameter automatically. |
| T3.5 | Under `azure` plus `make-sub-resources-byreference`, marks writable-id models returned from PUT as by-reference, preventing ordinary inlining. | **Design.** Resource-reference input conversion is not implied by every `id` property. Use declared TypeSpec semantics or explicit configuration, plus tested binding/serialization support. Do not silently change shared model types. |

### T4. Command projection and variants

Sources: [classification and GET+PUT pairing][commands],
[name inference][command-names], [body variants][command-bodies],
[identity/JSON variants][command-variants].

| ID | Actual upstream behavior | Azclips recommendation / coverage |
| --- | --- | --- |
| T4.1 | Resolves prefixes and service metadata, infers verbs/nouns, singularizes, splits compound actions, and carries action-derived variant suffixes. | **PS**, partly covered by #805: naming/prefixes exist. Canonical identities remain authoritative. Decide whether extra PS invocation forms need an explicit binding/surface contract rather than copying AutoRest's separate command graph. |
| T4.2 | Synthesizes a GET+PUT Update under specific path/schema/query/PATCH conditions. | **Shared/Design.** IR supports `getPut`, but current `create-command` only emits `atomic`. Pairing and merge semantics affect execution and must be represented in canonical commands or explicit customization, not smuggled into dialect annotations. #805 recognizes an existing `getPut`; it does not create one. |
| T4.3 | Special-cases managed identity: skips certain PATCHes, tags PUT creates, synthesizes identity-aware updates, and errors when its expected GET+PUT design is impossible without an opt-out. | **Design**, not a generic naming rule. Keep managed-identity business logic in canonical composition/customization; PS may expose a compatible adapter when its binding contract is defined. Never drop PATCH solely to mimic upstream. |
| T4.4 | Rewrites an inferred Update verb on PUT to Set; pre-operations force Update. | **PS**, covered by #805 for atomic PUT versus PATCH/`getPut`. Preserve this distinction in tests. |
| T4.5 | Emits body-object and Expanded companion commands; Expanded carries a flag consumed by the virtual-parameter pass. | **Shared** for existing body projection. **Design -> PS** for offering both object and expanded invocation forms: do not duplicate API operations or invent an unbound synthetic parameter. Not implemented by #805. |
| T4.6 | Emits ViaIdentity and optional parent-resource identity variants by walking path parameters outward, subject to configuration and list/get rules. | **Design -> PS/Adapter.** Needed for compatibility review; use canonical resource/path evidence and pipeline binding flags. Current parameter-source kinds cannot directly describe a synthetic InputObject, so agree the contract first. |
| T4.7 | Optionally emits JSON-string/file variants for body operations, excluding selected read-modify-write command types. In this implementation, earlier identity-related returns can also bypass this block. | **Design -> PS/Adapter.** Treat JSON loading as an explicit alternate input binding, not a new REST operation. File I/O is host-owned. State unsupported combinations rather than implying universal availability. |
| T4.8 | Mutates operation descriptions per variant, clones parameters, trims long names, and suffixes duplicate verb/noun/variant identities. | **PS** for presentation descriptions and deterministic set-name validation, **Skip** shared-doc mutation and order-dependent identity changes. Derive only dialect metadata; canonical IDs must not change because PS is enabled. |

### T5. Virtual models and flattened command parameters

Sources: [virtual model surface][virtuals], [parameter expansion and requiredness][virtual-parameters].

| ID | Actual upstream behavior | Azclips recommendation / coverage |
| --- | --- | --- |
| T5.1 | Builds owned/inherited/inlined property collections, preserving private backing members and forwarding/access paths. | **Shared**, already represented by `flatten-model` hints and property references. Consume those projections rather than recreating virtual schemas. |
| T5.2 | Applies no-inline, by-reference, dictionary-parent, recursion, and size rules; default threshold is 24, with a special `properties` exception. | **Shared**, with explicit differences: Azclips defaults to 100 and has its own cycle/noInline behavior. **Design** a compatibility policy if a service needs AutoRest's exact flattened surface; do not silently replace the shared default. |
| T5.3 | Names flattened properties, deduplicates components, finds name alternatives, and resolves selected collisions. | **Shared** for canonical flattened names; **PS** only for public-name overrides and case-insensitive family conflicts. #805 has family-wide checks, not AutoRest-identical property naming. |
| T5.4 | Propagates create/update/read mutability and requiredness through nested/inherited members, excluding read-only/private/header-only/constants from Expanded inputs. | **Shared** for lifecycle/projection truth; consume existing property references and visibility. Verify literal omission and output/header rules separately rather than assuming exact parity. |
| T5.5 | Omits host/API-version/constants from ordinary virtual parameters and exposes the remaining operation/body inputs; retained body parameters are forced required. | **Shared** for transport-owned versus exposed inputs. Do not copy truthy-constant tests or unconditional required-body behavior; preserve explicit `false`, zero, empty-string, null, and optional-body semantics. |
| T5.6 | Makes expanded members optional for GET+PUT / managed-identity updates, except required write-only members. | **Shared/Design** at the workflow/projection owner; PS can express per-set mandatory values but must not claim execution supplies missing values until the canonical read-modify-write workflow does so. |
| T5.7 | Adds external-doc text and uses different underlying description fields for properties, schemas, and parameters. | **PS** for deliberate help projection/overrides; preserve source docs and avoid mutating a shared schema's description as a side effect of one parameter. |

### T6. C# naming and declarations

Source: [schema/member naming][csnamer], [operation/response/client naming][csnamer-operations].

| ID | Actual upstream behavior | Azclips recommendation / coverage |
| --- | --- | --- |
| T6.1 | Chooses CLR-safe schema/member/enum names; creates interface/full/internal names; optionally adds API-version namespaces; resolves collisions. | **Shared/Adapter.** Reuse `tweak-ir`, IR references, and the C# generator's naming/placement rules. Do not introduce a second CLR naming model under PS dialect. |
| T6.2 | Names HTTP methods/parameters, escapes special identifiers, resolves response/header CLR types, and names response callbacks. | **Adapter.** Processor/model rendering, not PowerShell presentation. Keep wire names and generated member references distinct from PS aliases. |

### T7. PowerShell naming and sanitization

Source: [PS naming pass][psnamer].

| ID | Actual upstream behavior | Azclips recommendation / coverage |
| --- | --- | --- |
| T7.1 | Copies missing default-language metadata to the C#-named view; conditionally deduplicates subject-prefix/subject. Sanitization defaults to Azure mode. | **PS**, noun deduplication covered by #805. No wholesale clone of default/C# model metadata is needed: write only `dialect.ps`. Make any compatibility naming policy explicit. |
| T7.2 | Singularizes virtual parameter names, then shortens path names by removing the subject prefix and retaining an alias. | **PS**, partial: #805 shortens path names and checks family-wide names/aliases/proposals. It does **not** generally singularize every parameter. Review that missing behavior with a parity corpus before applying it globally. |
| T7.3 | Singularizes model virtual properties, strips a model-name prefix, adds aliases, and propagates names to shared virtual members. | **Design.** This is a PS-visible model surface, not a command parameter annotation. Current PS dialect has no model/property owner; agree a model-presentation contract or use explicit customization. Do not rename canonical properties after flattening. |
| T7.4 | Runs virtual parameter/property collision resolution after sanitization. | **PS** for final command-family checks, covered in part by #805. Add reserved/common-parameter and model-property cases once their adapters/contracts exist; do not copy upstream's case-sensitive assumptions. |

### T8. Authored modifiers

Sources: [selection and defaults][modifier-selection],
[command/parameter mutations][modifier-command],
[model/enum/removal mutations][modifier-model].

| ID | Actual upstream behavior | Azclips recommendation / coverage |
| --- | --- | --- |
| T8.1 | Supports command/parameter selectors on verb, subject, prefix, variant, and parameter name; supports regex replacement; processes directives sequentially. | **PS**, an internal authored-overrides pass in the same registered transformer. Define selector identity, ordering, diagnostics, and no-match behavior explicitly; this is not implemented by #805. |
| T8.2 | Renames commands/parameters, changes descriptions, adds/clears aliases, hides parameters/commands, sets default/completer script metadata and preview/breaking-change notices, and controls ShouldProcess suppression/client-side paging. | **PS** for representable presentation metadata. **Design** for script defaults/completers, rich breaking notices, and paging controls that do not fit current dialect fields. Do not evaluate arbitrary JavaScript to reproduce AutoRest replacement behavior. |
| T8.3 | Adds synthetic virtual parameters and named/prioritized input-pipeline handlers. | **Design/Adapter.** Require a typed input-binding/customization contract and an execution owner before accepting such directives. No fake query/body source or silently ignored handler. |
| T8.4 | Renames models/properties/enums and authors table formatting: included/excluded properties, order, labels, widths, or suppression. | **Shared** for true model/enum renames, before flattening. **Design -> PS/Adapter** for PS-only property names and format metadata: the current dialect cannot store them, and rendering belongs to the PS output adapter. |
| T8.5 | Removes selected commands; by default in Azure mode also removes PrivateEndpointConnection/PrivateLinkResource subjects unless configured otherwise. | **PS** for explicit exposure selection: omit/hide the PS dialect surface while retaining canonical processors for other clients/customization. **Skip** blanket subject-name-based deletion by default. |
| T8.6 | Ignores directives carrying `transform` because AutoRest core handles those; repairs duplicate variant identities after modifiers. | **Design** a supported declarative subset and reject unsupported imported directives. **PS** must regroup and validate after all renames/removals, keeping canonical identity stable. A skipped upstream code path is not a successful port. |

### Behavior outside those eight transforms

Some important PS behavior is implemented during
[cmdlet generation][cmdlet-class], not in a model-transform plugin. Its absence
from T1-T8 does not make it unnecessary.

| ID | Upstream location / behavior | Azclips recommendation / coverage |
| --- | --- | --- |
| B1 | Enum completion attributes are added while generating parameter properties. | **PS** should project fixed completion literals and closed string `ValidateSet` metadata from IR enums; keep extensible enums open. Current #805 validates authored values but does not derive them. Numeric, nullable, and collection cases need explicit policy/tests. |
| B2 | Cmdlet generation adds ShouldProcess, output types, descriptions, profile/HTTP-path metadata, hidden/export attributes, and lifecycle notices. | **PS** should decide presentation facts once; the generator should render them mechanically. #805 covers mutation detection/confirm impact/internal commands, but not every output/help/lifecycle/API-version field. |
| B3 | Generation emits InputObject/pipeline binding, managed-identity conversions, runtime parameters such as AsJob/DefaultProfile, execution code, and supporting files. | **PS** describes approved binding/capabilities; **Adapter/Shared** executes them using processors/runtime. Do not carry the generated AutoRest runtime wholesale into Azclips. |
| B4 | Cmdlet generation renders script-default/completer metadata supplied by authored modifiers; the existing shared Azure config illustrates a SubscriptionId script default. | **PS** for explicit presentation overrides. **Shared/Adapter** for active-profile defaults and dynamic completion. Current default/completer fields hold literals, not script/provider references. Imported AutoRest configuration must be mapped and verified, not assumed to execute through the TypeSpec bridge. |

## 4. UX examples: not evidence of TypeSpec execution

The pinned [ElasticSan configuration][elasticsan] demonstrates several distinct
presentation requirements in an existing module:

- Removes selected non-Expanded create/update variants.
- Adds aliases such as ElasticSanName/VolumeName and renames awkward generated
  parameters.
- Renames `Backup-...VolumePre` / `Restore-...VolumePre` into
  `Test-...VolumeBackup` / `Test-...VolumeRestore`.
- Hides generated commands so custom script cmdlets can own the public surface.
- Requests model-object cmdlets and suppresses generated model formats.

The [shared Azure config][azure-config] additionally pins an extension version
range, supplies the Az prefix, configures table-view defaults, and supplies a
profile-derived SubscriptionId script default.

These are not all naming transforms. For Azclips, classify each imported rule
by the tables above instead of treating every `directive` entry as an instruction
to mutate command dialect. These examples are compatibility inputs only: the
TypeSpec bridge's executed functions establish capability, not the presence of
a directive in an AutoRest README. Swagger/source-file transforms are outside
this review. Do not claim ElasticSan TypeSpec parity from a test that only
checks uncustomized inferred names.

## 5. Azclips baseline: what can actually be reused

Shared-source facts and proposed #805 coverage are separate:

| Owner | Existing evidence | Consequence |
| --- | --- | --- |
| Source facts | [emitter models](../packages/typespec-emitter/src/models.ts), [properties](../packages/typespec-emitter/src/properties.ts), [HTTP/multipart](../packages/typespec-emitter/src/http.ts), [semantics](../packages/typespec-emitter/src/semantics.ts) | Reuse discriminator, visibility, literal/default, media-type, paging, and LRO facts. Presence in IR does not itself prove a host/generator feature is implemented. |
| Shared naming/placement | [seed-ir](../packages/transformers/src/seed-ir-step.ts), [tweak-ir](../packages/transformers/src/tweak-ir-step.ts) | Target facts and shared model/enum naming are not PS-owned. |
| Shared flattening | [flatten-model](../packages/transformers/src/flatten-model-step.ts) | Reuse model/body projection, property paths, lifecycle intersection, noInline, and collision handling; compare policy differences instead of flattening again. |
| Canonical execution surface | [create-command](../packages/transformers/src/create-command-step.ts), [command contract](../packages/ir/src/command.ts) | Flat commands, atomic request/response mappings, internal transport headers, and resolved pagination exist. `getPut` is a contract, not an automatically generated workflow today. |
| Proposed PS transform in #805 | [step][azclips-ps-step], [derivation][azclips-ps-derive], [surface helpers][azclips-ps-surface], [validation][azclips-ps-validation] | #805 proposes one opt-in stage deriving core presentation and validating families. These pinned links do not require #805 to merge before this document; the code is not yet on `main`. |
| PS metadata limits | [PS dialect](../packages/ir/src/ps-dialect.ts), [shared dialect owners](../packages/ir/src/dialect.ts) | Owners are target, command, and parameter. There is no PS model/property formatting dialect, dynamic/script completer, input-handler graph, or synthetic InputObject source in these contracts. |
| Runtime defaults | [IProfileService](../../src/Core/Core.Abstractions/IProfileService.cs) | Active-profile lookup has an existing owner. A profile-sourced value is not a compile-time literal and should not be encoded as one. |
| Source generation | [generator](../packages/generator), [compiler stage catalog](../packages/compiler/src/stages.ts) | Source emission belongs outside the PS IR-transform stage. This does not claim that every PS dialect field already has a generator/runtime consumer. |

## 6. Proposed Azclips transformer behavior

This section turns the upstream assessment into an observable behavior proposal.
It is the intended destination, **not a description of everything #805 currently
implements**. Contract-dependent capabilities are called out separately rather
than presented as working features.

### 6.1 Decisions by upstream step

| Step | Should Azclips do the same or similar work? | Proposed boundary |
| --- | --- | --- |
| T1: M4 compatibility | **No** to Modeler compatibility repairs; **reuse** neutral parameter/path and flattening facts. | No synthetic wire-header models, dropped errors, dictionary-version repair, or generated-description cleanup in PS. Explicit PS positions may be authored, not inferred from array order. |
| T2: general model preparation | **Reuse** schema/target facts; **similar PS input behavior later** where required. | Consume shared inheritance, constants, polymorphism, and multipart metadata. InputObject needs a typed binding contract; do not inject an identity schema or header fields into API models. |
| T3: Azure model preparation | **Reuse** paging/LRO/version facts; **similar host UX later**. | Do not rediscover paging by naming heuristics or rewrite response codes. Jobs, profile/version selection, resource references, and output unrolling require explicit semantics and adapter support. |
| T4: command projection | **Yes** to PS names, verb policy, sets, and presentation; **not** to creating hidden execution workflows. | Map existing commands into cmdlet families. Shared composition/customization owns GET+PUT and managed-identity workflows. Body/Expanded/Identity/JSON alternatives need a binding representation before PS can expose them. |
| T5: virtual surfaces | **Reuse**, not repeat. | Consume the shared flattened surface and lifecycle/requiredness facts. Apply PS naming/aliases afterward; do not reflatten with AutoRest's different threshold. |
| T6: CLR naming | **No** inside PS; **reuse** shared naming/generation. | Public PS names must not rename CLR/wire models or regenerate response handlers. |
| T7: PS naming | **Yes**, with family-wide, case-insensitive validation. | Derive verb/noun/prefixes and safe path shortening. Preserve canonical parameter names otherwise; broader singularization/model-property renaming requires compatibility evidence or explicit overrides. |
| T8: authored modifiers | **Yes**, for a supported declarative subset inside the same stage. | Allow typed PS presentation overrides, finalize families afterward, and reject unsupported directives. Do not copy arbitrary script evaluation, shared-model mutation, or automatic private-link command deletion. |

### 6.2 Initial supported surface

The proposed transformer should accept command-projected IR plus typed options
and authored PS presentation metadata, and return the same canonical graph with
validated target/command/parameter `dialect.ps` metadata:

| Area | Proposed observable behavior |
| --- | --- |
| Activation | Keep #805's explicit opt-in. Disabled runs leave PS metadata alone; enabled emit-only runs remain no-ops. Enabled execution requiring command projection must report missing prerequisites. |
| Target and names | Derive module/service prefixes and approved verb/subject names from canonical facts plus configuration. Atomic PUT updates become Set; PATCH and existing GET+PUT updates remain Update. Do not infer extra operations from a desired verb. |
| Family identity | Group by final case-insensitive public verb/subject, including Get and List when they resolve to the same cmdlet. Use canonical variants for dispatch; never change command IDs to repair public collisions. |
| Parameters | Consume shared projection and requiredness. Shorten a subject-prefixed path name only when safe throughout the family, retaining the original name as an alias. Leave other parameter names unchanged unless explicitly overridden. |
| Sets and defaults | Derive per-set membership/mandatory values from the commands actually exposed. Honor a valid authored family default; otherwise prefer the fewest required visible inputs with canonical-identity tie-breaking. Leave a default unstated when no visible parameter can declare the selected set; never synthesize an API parameter just to name it. |
| Positions and pipeline binding | Preserve valid explicit per-set values. Do not infer positions from parameter-array order or fabricate InputObject support by marking an unrelated path parameter as pipeline input. |
| Exposure and safety | Keep internal commands hidden. Explicit PS exposure rules must not remove canonical processors. Derive ShouldProcess from all executable steps, not the verb or first step alone; a public family containing a mutation needs consistent mutation-safety metadata, with validated explicit overrides. |
| Authored overrides | Support command/parameter names, aliases, descriptions, hiding, valid set metadata, and other representable typed PS fields. Use deterministic rule order and documented selectors. Explicit values, including `false` and empty alias lists where allowed, override inferred defaults. A selector that unexpectedly matches nothing should be diagnosed, not silently counted as applied. |
| Enums and values | Preserve one-value enums by default. Propose fixed completions from enum literals and `validateSet` only for representable closed scalar string enums; extensible enums remain open. Numeric, nullable, and collection validation needs an explicit policy, not coercion into string validation. Preserve literal false/zero/empty/null without truthiness-based omission. |
| Help and output | Fill missing description/help/output metadata from canonical facts where the mapping is unambiguous. Preserve authored values. Do not copy a raw resource GET result shape as presumed legacy cmdlet output, or claim a generator consumer exists merely because a field is valid IR. |
| Final validation | Validate the final exposed family after overrides: names/aliases, set identities and references, defaults, per-set requiredness, and representable values. Diagnose ambiguous or unsupported requests without changing canonical identities or silently dropping requested behavior. |

The override subset and enum projection extend beyond #805's current scope.
They belong in the same registered PS stage, but require their own focused
implementation and composition tests.

### 6.3 Explicitly deferred until contracts exist

The initial transformer should **not automatically generate** InputObject,
parent-identity, JSON-string/file, body-versus-expanded, model-object cmdlet,
dynamic completer, script-default, job, or model-formatting surfaces.
They are compatibility requirements to assess, not features rejected forever:

1. Define the typed binding/presentation metadata and its link to canonical
   commands/models; do not disguise a synthetic input as a wire parameter.
2. Identify the generator/host/runtime that consumes it and implements behavior.
3. Verify the actual legacy command contract and add parity tests.
4. Only then derive or accept the corresponding configuration. Until supported,
   an explicit request for it must fail clearly; ordinary generation should
   continue with the supported canonical surface.

Likewise, the transformer should not synthesize GET+PUT/managed-identity
execution, query Azure during generation, load files as an input-binding
substitute, change shared flattening policy, or delete canonical commands.

## 7. Recommended single-stage design

Use the stage id `ps.derive` proposed in #805; no second public `ps.directives`,
`ps.naming`, or `ps.completers` compiler stage. If that id is later changed after
shipping, provide an intentional configuration migration.

```text
tsp-emit
  -> seed-ir -> tweak-ir -> flatten-model -> create-command
  -> ps.derive [one registered PS transform]
       1. resolve/validate options and supported authored directives
       2. derive target metadata and initial command/parameter presentation
       3. project approved additional PS input bindings, if supported
       4. apply authored presentation overrides in declared order
       5. regroup final cmdlet families; reconcile sets, aliases and defaults
       6. fill missing help/output/enum/completion/capability metadata
       7. validate the complete final PS surface
  -> source generation / extension-index emission
```

This is a recommended pass order, not a claim that all seven passes exist.
Precedence must be explicit:

1. Inferred defaults are weaker than authored metadata.
2. Overrides that rename/hide/fold commands invalidate earlier family decisions.
   Recompute memberships/defaults against the final exposed family; honor
   explicit per-set overrides rather than overwriting them.
3. Default completion/help providers fill only missing values.
4. Validate after all passes, not just before directives. Report unsupported
   directives/bindings rather than accepting a partially transformed surface.

Invariant boundaries:

- One canonical graph, one TypeSpec-derived metadata source, one registered PS
  step, and one final PS semantic validation boundary.
- PS writes its own dialect/binding metadata; it must not change CLI metadata,
  API operation IDs, wire types, HTTP routes, or canonical parameter sources to
  simulate a missing feature.
- Existing neutral preparation remains separate. "One PS transformer" does not
  mean moving every shared transform or the C#/PowerShell generators into it.
- If extra invocation forms require new canonical commands or a new binding
  representation, review that contract first. Do not hide execution workflows in
  untyped dialect data or recreate `IR.ps`.
- Preserve #805's proposed opt-in behavior, null/default option convention,
  explicit diagnostics, and no-op support for emit-only runs.
- Internal passes can have focused unit tests, but add end-to-end stage tests
  proving their composition and output-contract validity.

This means the useful authored-override behavior planned in
[`Azure/azclips#807`][pr807] should be integrated as internal passes of this PS
stage, not shipped as a second independently enabled PS stage. This document does
not modify that PR or implement the consolidation.

## 8. Proposed implementation slices and acceptance evidence

The single-stage architecture is the requirement. The following scope choices
are **recommendations for review**, not already-approved parity commitments:

| Slice | Behavior IDs | Recommendation |
| --- | --- | --- |
| A. Core PS presentation | T4.1, T4.4, T7.1-T7.2, T7.4, B2 | Keep #805's foundation. Add a parity corpus before general parameter singularization; project missing representable help/output metadata. |
| B. Declarative overrides | T8.1-T8.2, T8.5-T8.6 | Highest-value next capability. Incorporate the supported command/parameter subset internally, preserve authored precedence, and finalize families afterward. No arbitrary JS evaluation or source-file rewrites. |
| C. Enum metadata | T2.7, B1 | Derive literal completion/closed-string validation from IR; keep extensible enums open. Decide omission of single-value enums independently, defaulting to preservation. |
| D. InputObject and alternate inputs | T2.1, T4.5-T4.7, T8.3, B3 | Review synthetic/binding contracts and execution support before implementation. This is not solved by setting pipeline flags on an existing path parameter. |
| E. Azure UX providers | T3.2, T3.4-T3.5, T8.2, B4 | Review authored dynamic completion, profile defaults, resource references, and job capabilities against existing host/runtime contracts. The uncalled Azure-completer pass is not a TypeSpec parity requirement. Do not encode provider names or scripts as literal completions/defaults. |
| F. Model/output presentation | T2.4, T7.3, T8.4, B2 | Review PS-visible property names, object-construction cmdlets, table formats, and output compatibility. Keep shared API types intact; extend typed presentation contracts only where necessary. |
| G. Shared workflow gaps | T4.2-T4.3, T5.6 | Handle canonical read-modify-write/managed-identity semantics at the shared composition/customization owner; PS consumes the resulting surface. |
| H. Legacy workarounds | T1.2-T1.5, T3.3, T8.5 default removal | Do not port Modeler compatibility shims, dropped responses, or automatic private-link command deletion as generic PS defaults. |

Suggested implementation order: B and C after core naming review, then D-F as
their contracts are agreed. G is prerequisite work for any PS surface promising
those execution workflows. None of these future slices is implicitly completed
by [Azure/CLIPS#1277][issue1277] or #805's current tests.

### Acceptance evidence for the eventual combined stage

- **Composition:** actual stage execution after command projection, valid
  `TransformedIR` output, no CLI/canonical wire/identity changes.
- **Names/sets:** Get/List folding; PUT versus PATCH versus GET+PUT; reordered
  commands; case-insensitive aliases; repeated public parameters; conflicting
  set names; hidden commands; and directives that merge or split families.
- **Precedence:** authored names/defaults/completions survive finalization;
  unsupported and invalid directives produce diagnostics rather than partial
  success; one service configuration cannot leak into another run.
- **Values:** fixed/extensible enums, literal `false`/zero/empty/null, optional
  bodies, per-set requiredness, and closed-enum validation versus completion.
- **Bindings:** resource/parent InputObject, body versus expanded input, JSON
  string/file, pipeline flags, and missing execution support, once approved.
- **Real module:** compare both inferred and configured ElasticSan surfaces,
  including its custom-command exposure rules, not just inferred cmdlet names.
- **Boundaries:** no-op/disabled/emit-only behavior, missing-command error, and
  clean rejection of schema gaps. Final source-emission tests remain a separate
  requirement once the corresponding generator work is available.

## 9. Analysis validation

- Checked the inventory against the TypeSpec emitter and the bridge's eight
  transform calls and two generator calls; excluded uncalled imports and other
  pipelines.
- Read the active implementations rather than treating comments, filenames, or
  every registered plugin as proof of execution.
- Compared recommendations to current Azclips source and dialect contracts.
- Preserved the existing AutoRest analysis text, converted its source citations
  to pinned GitHub links, and added the reviewed Azclips findings and decisions
  under parameter reordering and named-stream annotation. Linked those notes
  as background; this document remains a separate TypeSpec analysis and behavior
  proposal.
- Executed the pinned upstream TypeSpec adapter, transforms, and generators
  for Speech Transcription `transcribe`, plus a controlled binary-property
  comparison with and without a diagnostically forced named-stream flag.
  The existing notes summarize the findings.
- Validated local links, reference definitions, pinned upstream file/line
  anchors, and T1-T8 inventory coverage; `git diff --check` passed.
- Documentation only: no transformer code changed. Apart from the isolated
  upstream source-generation checks above, no product builds/tests, generated
  module compilation, or live service calls were performed.

## Pinned upstream references

[azps]: https://github.com/Azure/azure-powershell/tree/6b9135e7fee102c7593c270185af367546b597a1
[upstream]: https://github.com/Azure/autorest.powershell/tree/e1eb117872e89b64227131f8dbaf7fe5cfa2e466
[azure-config]: https://github.com/Azure/azure-powershell/blob/6b9135e7fee102c7593c270185af367546b597a1/src/readme.azure.noprofile.md#L1
[elasticsan]: https://github.com/Azure/azure-powershell/blob/6b9135e7fee102c7593c270185af367546b597a1/src/ElasticSan/ElasticSan.Autorest/README.md#L27
[tsp-emitter]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/packages/typespec-powershell/src/emitter.ts#L13
[tsp-converter]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/packages/typespec-powershell/src/convertor/convertor.ts#L28
[tsp-bridge]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/utils/tsp-generator.ts#L53
[m4]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/plugin-tweak-m4-model.ts#L26
[model]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/plugin-tweak-model.ts#L71
[model-details]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/plugin-tweak-model.ts#L238
[azure]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/plugin-tweak-model-azure-v2.ts#L18
[commands]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/create-commands-v2.ts#L164
[command-names]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/create-commands-v2.ts#L283
[command-bodies]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/create-commands-v2.ts#L396
[command-variants]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/create-commands-v2.ts#L561
[virtuals]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/plugin-create-inline-properties.ts#L56
[virtual-parameters]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/plugin-create-inline-properties.ts#L341
[csnamer]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/cs-namer-v2.ts#L20
[csnamer-operations]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/cs-namer-v2.ts#L168
[psnamer]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/ps-namer-v2.ts#L50
[modifiers]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/modifiers-v2.ts#L339
[modifier-selection]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/modifiers-v2.ts#L347
[modifier-command]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/modifiers-v2.ts#L455
[modifier-model]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/modifiers-v2.ts#L652
[llcsharp]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/llcsharp-v2.ts#L17
[powershell]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/plugins/powershell-v2.ts#L109
[cmdlet-class]: https://github.com/Azure/autorest.powershell/blob/e1eb117872e89b64227131f8dbaf7fe5cfa2e466/powershell/cmdlets/class.ts#L183
[azclips-ps-step]: https://github.com/Azure/azclips/blob/0b1250d60553074cf8202ea0e9c4a6af808197f8/toolkit/packages/transformers/src/ps/step.ts
[azclips-ps-derive]: https://github.com/Azure/azclips/blob/0b1250d60553074cf8202ea0e9c4a6af808197f8/toolkit/packages/transformers/src/ps/derive.ts
[azclips-ps-surface]: https://github.com/Azure/azclips/blob/0b1250d60553074cf8202ea0e9c4a6af808197f8/toolkit/packages/transformers/src/ps/surface.ts
[azclips-ps-validation]: https://github.com/Azure/azclips/blob/0b1250d60553074cf8202ea0e9c4a6af808197f8/toolkit/packages/transformers/src/ps/validation.ts
[pr805]: https://github.com/Azure/azclips/pull/805
[pr807]: https://github.com/Azure/azclips/pull/807
[issue1277]: https://github.com/Azure/CLIPS/issues/1277

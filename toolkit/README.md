# Azure Client Engine compiler

## Dependency Management

### Emitter

The `@azure-client-engine/typespec-emitter` package uses the **peer + dev duplication** pattern for TypeSpec compiler and related libraries:

- **`peerDependencies`** declare the broad version ranges that consumers must provide (e.g. `"@typespec/compiler": ">=1.7.0 <2.0.0"`). These describe compatibility, not what gets installed when developing this package.
- **`devDependencies`** mirror every peer entry with a specific version that satisfies the peer range (e.g. `"@typespec/compiler": "^1.12.0"`). This is what actually gets installed locally so that `tsc`, tests, and IDEs can resolve the modules during development.

Both lists must stay in sync. To guard against drift, the workspace uses [`syncpack`](https://jamiemason.github.io/syncpack/) at the root, configured in `.syncpackrc.json` with two rules:

1. Every dependency that appears in `peerDependencies` must also appear in `devDependencies`, and the dev version must satisfy the peer range.
2. `peerDependencies` versions must remain ranges (no pinned or caret/tilde-only versions).

**Workflow for adding or upgrading a TypeSpec / Azure peer dependency:**

```bash
# from repo root
npm install -w @azure-client-engine/typespec-emitter --save-dev <pkg>@<version>
# then add or update the matching entry in "peerDependencies" by hand
npm run lint:deps   # verify both lists agree; non-zero exit fails CI
```

**Useful scripts (run from repo root):**

| Script              | Purpose                                                        |
|---------------------|----------------------------------------------------------------|
| `npm run lint:deps` | Fail if a peer dep is missing from devDeps or versions drift. |
| `npm run fix:deps`  | Auto-rewrite mismatched versions where safe.                  |
| `npm run build`     | Build all workspace packages via TypeScript project references.|
| `npm run schema`    | Emit the IR JSON Schema artifact from the Zod IR schema.      |
| `npm run schema:check` | Fail if the emitted IR JSON Schema is stale vs. the Zod schema (CI). |

## Building the whole toolkit

`npm run build` (`tsc -b`) builds only the **TypeScript** packages (`ir`,
`typespec-emitter`, `compiler`, `transformers`, `cli`). The **C# generator** under
`packages/generator` is a standalone .NET package and is *not* part of that build.

For the full cross-toolchain build — TypeScript **and** the .NET generator +
its out-of-process host — run the toolkit build script from the toolkit root:

```powershell
./build.ps1                       # Debug
./build.ps1 -Configuration Release
```

This is the single entry point CI/pipelines should call; it wraps `npm run build`
and `dotnet build` so callers need not know the per-package commands. `npm run
build` stays the fast inner loop for TypeScript-only work.

## Configuration: `aceconfig.yaml`

`ace compile` reads one file per generated extension: `ace compile <path>`, where
the path names the file or a folder holding `aceconfig.yaml`. Without a path it
reads `./aceconfig.yaml`, and fails when there is none: every run has a file. The
CLI takes the keys it uses itself, the run inputs, and passes every other key to
the compiler untouched:

```yaml
schema-version: 1                   # required

# Run inputs, taken by the CLI. Relative paths resolve against this file's folder.
tsp-location: ../azure-rest-api-specs/specification/widget/Contoso.Widgets   # the folder to copy
additional-directories:             # folders it imports from outside it; relative to tsp-location
  - ../Contoso.Widgets.Shared
entrypoints:                        # one, for now
  - path: client.tsp                # relative to tsp-location; tsp-location itself when absent
    api-version: 2024-05-01
output-dir: ./generated             # default: this file's folder

# Document facts, for seed-ir.
root-namespace: Contoso.Widgets
description: Widgets for AzClips

# The compiler's own setting: disable a stage, or set its stage config.
stages:
  flatten-model:
    options:
      inliningThreshold: 24
```

- **Paths** resolve against the file's folder, so the same file works from any
  directory, and output goes next to it unless `output-dir` says otherwise. The
  path given to `ace compile` resolves against the current directory.
- **Flags** (`--tsp-location`, `--entrypoint`, `--api-version`, `--out-dir`)
  override the file's run inputs; no flag sets a stage or a fact.
- **Staging:** a local `tsp-location` must be inside an azure-rest-api-specs checkout:
  the first folder at or above it that holds `specification/`, `.github/` and
  `.azure-pipelines/`. It is copied into `<output-dir>/source` at its path in the
  repo, and each `additional-directories` entry at its own, so imports between
  them keep working; a folder outside the repo lands directly under `source/`, by
  name. `node_modules`, `.git` and `tsp-output` are never copied, and ACE reads no
  `tspconfig.yaml`. `ACE_ALLOW_STANDALONE_SPEC=1` copies a spec from outside a
  checkout as is, for tests and ad-hoc specs.
- **GitHub:** `tsp-location`, `--tsp-location` and each `additional-directories`
  entry may be a GitHub URL instead of a path:
  `https://github.com/<owner>/<repo>/tree/<ref>/<path>` for a folder, or
  `.../blob/<ref>/<path>` for a file. git, which must be on `PATH`, fetches one
  commit holding only the folders listed, using your own git credentials; the
  repo then stands for the specs repo root. A relative entry, or a URL in the same
  repo at the same ref, lands at its path in the repo; any other URL, or a local
  folder, lands by name. A `<ref>` that is not a full commit draws an
  `unpinned-ref` warning naming the commit fetched, and each run prints what it
  fetched (`Fetched <owner>/<repo>@<commit>: <folders>`). `ACE_FETCH_TIMEOUT_MS`
  limits each git command (10 minutes by default).
- **Checks:** the CLI checks its own keys as every stage checks its stage config.
  A key it does not know inside an entrypoint is a warning; an invalid or missing
  value, or a YAML syntax error, is an error that stops the run before anything is
  staged. Staging checks every folder before it touches `<output-dir>/source`.

The design and its rationale:
[`DocDumpster/Aceconfig-Generation-Time-Config.md`](DocDumpster/Aceconfig-Generation-Time-Config.md).

## VM composition POC

The opt-in [VM POC](tools/typespec-bicep/vm-composition.mjs) extends the same
source-aware approach to VM, NIC, VNet with inline subnets, NSG with inline
rules, and Public IP. It uses the VM workflow's existing APIs (Compute
`2025-11-01`, Network `2025-05-01`), without changing product pins or defaults.

[Generated fixtures](tools/typespec-bicep/test/fixtures/vm-composition) contain
five standalone parameterized ARM templates and four compositions: new
Windows/Linux graphs, an existing NIC, and reused network dependencies.
Checked-in parameters contain synthetic test data only. These are offline
fixtures, not a registered VM deployment backend or certification of every VM
option.

The [design and evidence](../openspec/changes/explore-vm-bicep-composition/design.md)
explain source qualification, reproduction, actual customization request
capture, dependency checks and independent snapshots. Secure OS-profile
parameters remain unresolved by the independent evaluator; their binding and
compiled values are verified separately. This snapshot limitation is distinct
from the bounded live comparison below.

The [output parity tests](../tests/Scenario.Tests/Compute/VmBicepCompositionTests.cs)
also compare full returned VM objects and serialized JSON against direct
customization for all four plans on CLI and the real PowerShell cmdlet. An
explicitly selected test-only fixture submits the compiled assets to a fake
deployment service, then reuses existing detailed VM read/enrichment. It is
fixed-plan offline evidence, not general runtime binding or live output parity;
the design records the service-response model and failure/input guards.

The separately authorized [live test](../tests/Scenario.Tests/Compute/VmBicepLiveScenarioTests.cs)
also passed for the existing Windows Server 2022 CLI-create input in `westus2`
with `Standard_D2ds_v6`: two independent fresh VMs, each matching its own detailed
read, and complete cross-backend output equality after only owned VM/NIC IDs,
public IP and MAC normalization. Both owned groups were confirmed deleted.
The first attempt exposed explicit null tags being bound to a non-nullable ARM
parameter; captured null fields now generate nullable resource-derived parameters,
without substituting empty values. The test is skipped unless explicitly
authorized, keeps live credentials/parameter values in memory, and does not
enable product routing, arbitrary input shapes or live PowerShell coverage.

Run the focused asset checks from the repository root:

```powershell
node --test toolkit\tools\typespec-bicep\test\vm-composition.test.mjs
```

## Upstream-derived deployment audit inputs

Deployment contracts are **build-only prerequisites**, not a Bicep backend switch.
Existing atomic/customization commands, CLI/PowerShell surfaces and generated
processors remain unchanged. TypeSpec remains the API source of truth; the
optional IR section references canonical operations, inputs and types rather
than maintaining a second resource schema.

The ordinary TypeSpec emitter no longer discovers deployment resources.
The former `deploymentContract` and `deploymentResources` options are retired;
the compiler rejects them instead of silently using the old extraction path.
Its build-only source observer exposes canonical identities and original SDK
input types, and requires a complete, concrete selected-version projection.

The opt-in Public IP probe uses the pinned upstream converter and its actual
version-projected resource/PUT models and property correspondence to produce
the audit metadata. With an already prepared isolated toolchain/source checkout,
run from the repository root:

```powershell
node toolkit\tools\typespec-bicep\project-public-ip.mjs <toolchain> <source> <audit-ir.json> --audit-ir
```

This separate process emits the full ordinary canonical IR and appends only
`deployment`; it does not generate C# or register a backend. The current probe
selects only `Microsoft.Network/publicIPAddresses@2026-03-01` from the approved
newer source. Normal Network and toolchain pins remain unchanged. The original
unregistered 2025 source is not supported by upstream discovery, and is not
silently restored through a custom fallback.

IR `deployment` remains absent from ordinary generation. Its existing `1.0.0`
schema and .NET readers are retained for the live audit consumer and historical
inputs, not as a second schema converter. Ordered name/scope inputs reference
canonical path parameters joined to the actual official PUT. The current
producer requires one resource-group-scoped, non-nested resource with a
parameterized name; broader schema expressiveness is not supported extraction.

The remaining canonical writable-dependency selector is necessary to isolate
source constraints from read-only descendants; upstream correspondence includes
output models too. It does not interpret Bicep schema. Source facets use the
observed inputs rather than rescanning SDK clients/property caches. Collection
element/value constraints, exact numeric bounds/literals, sensitivity, inheritance
and recursive dependencies remain checked. Missing writable source correspondence
fails rather than producing incomplete metadata.

Canonical models, operations and command/output generation remain intact.
Read-only and resource-shaped dependencies do not select additional provisioning
operations. Unselected operations are outside the audit, not compatible by
omission. Synthetic HTTP accept/content-type literals are not source facets;
protocol roles remain explicit in the command bridge and protocol behavior
remains an unchecked transport gate.

Provenance contains a deterministic SHA-256 of loaded TypeSpec source contents
and file identities plus resolved toolchain versions and the pinned upstream
revision. The probe independently verifies its source commit and tracked
cleanliness. The ordinary emitter still accepts the host's `sourceCommit`
pass-through, preserving the existing acquisition protocol. This digest is not
a hash of every compiler implementation or Bicep compiler certification.

Unsupported/lossy projections fail explicitly instead of emitting a partial
audit contract. Examples include explicit wire encodings, nested collection
nullability, constrained structural union variants and length/item counts above
the .NET reader's Int32 range. Numeric bounds remain exact decimal strings.
Broader scopes, nested names and unregistered legacy sources require separately
verified upstream support and source linkage; their former custom extractor
and implementation-specific fixtures have been removed.

## Offline Bicep catalogue audit

Build the standalone tool once with the pinned repository .NET SDK, then audit
validated emitted or transformed IR. Run from the toolkit directory:

```powershell
npm run build
dotnet build packages\generator\tools\Ace.DeploymentAudit\Ace.DeploymentAudit.csproj
npm run audit:deployment -- --ir .\generated\ir.json --catalogue Azure.Bicep.Types.Az@0.2.972 --select Microsoft.Network/publicIPAddresses@2025-07-01
```

The selection is illustrative, not a certified resource or approved pilot.
Repeat `--select` to audit multiple descriptors. Select an existing unambiguous
`resourceType@apiVersion`; resource type casing is insensitive, API versions are
exact. Unknown/ambiguous selections and missing catalogue versions never fall
back to another version. The entry invokes the existing Debug build and performs
no restore, compilation, Azure request or live deployment.

The standalone tool pins official `Azure.Bicep.Types`/`Azure.Bicep.Types.Az`
loader/catalogue packages with restore locks. These are not product/runtime
dependencies, and `Azure.Bicep.Core` is not required. The Node entry validates IR
with the existing Zod schemas before starting the .NET worker.

To audit generated upstream Bicep type-definition JSON against the same canonical
contract, add `--upstream-types <types.json>` to the command above. The official
type serializer/loader resolves its resource references, and the same comparison
walker runs; no separate schema converter is used. The report identifies this
input as `generated-upstream-types-json` with its own content hash, **not** as the
independent pinned catalogue. Run both modes separately when both are required.

Results compare normalized names/scopes/envelopes, writable field membership,
requiredness, nullability, collections/object openness, supported constraints,
string enum openness and nested model discriminator structures. Recursive
references are recorded without skipping later siblings. Floating point is
never narrowed to integer; unsupported unions, lexical formats, numeric literals/
enums and polymorphic resource envelopes receive explicit diagnostics.
Catalogue unions containing one unconstrained, non-sensitive string type and
string literals are normalized to that open string after checking nullability.
Closed source enums, source constraints and sensitivity still receive their
ordinary comparisons. Constrained, sensitive or mixed-type catalogue unions and
constrained exact literals remain unsupported rather than being flattened.
Writable root API identity fields require explicit value-preserving declaration
bindings; optionality does not make them read-only. Integer comparisons preserve
source intrinsic widths and explicit/exclusive bounds, using Bicep Int64 limits
for unspecified catalogue endpoints and reporting both effective ranges.

JSON reports carry deterministic diagnostics, compared/recursive/unsupported
paths, input/catalogue hashes and source/audit tool provenance. When metadata was
explicitly scoped, `extractionSelection` records those exact roots independently
of the requested audit selections. It must match the emitted descriptors;
unselected resources are outside the report's compatibility claim. Exit zero means
**every selection is structurally compatible within the reported coverage**;
incompatible or unsupported results return nonzero. Input/invocation failures
also produce structured diagnostics and a nonzero exit. Unsupported paths are
not counted as compared coverage. `compilerAssociation: "unverified"` is
intentional: a compatible audit is not migration approval.

Template compilation, command input derivation, permissions, deployment
transport/query/header behavior, outputs, existing-resource handling and live
regression gates still require a separately approved implementation/pilot.

## Pinned build-only Bicep compiler association

The isolated [compiler pin](tools/typespec-bicep/compiler.json) selects official
Windows x64 Bicep CLI `0.49.2` at source revision
`b34271ac51d820e7d448555fe7a6c1dbdb9e82c8`. Its tagged compiler dependencies use
the same `Azure.Bicep.Types.Az@0.2.972` / `Azure.Bicep.Types@0.6.144` as the audit.
No compiler-core API, runtime dependency or global/PATH installation is added.

From the repository root:

```powershell
npm --prefix toolkit\tools\typespec-bicep run compiler:setup
npm --prefix toolkit\tools\typespec-bicep run compiler:verify
npm --prefix toolkit\tools\typespec-bicep run test:compiler
```

Setup uses `gh` to acquire only the pinned official asset into the ignored
artifact cache. Every invocation verifies its size, SHA-256 and full version
banner before execution. Missing/modified binaries fail explicitly; verification
does not download a replacement, use PATH or fall back to another version.
The compiler tests are opt-in and require setup; ordinary toolkit/upstream
tests do not acquire a compiler.

The association fixture is an **offline schema probe**, not the generated
command-specific template. It declares one exact March Public IP and
property-derived parameters. `build --no-restore --config <fixed-config>
--diagnostics-format Sarif` avoids module restore and parent-config discovery.
The fixed config disables lint only; resource schema diagnostics remain enabled.

Exit zero is insufficient: Bicep returns zero with `BCP081` for unavailable
May types, `BCP036` for a wrong timeout type, and `BCP037` for an unknown
property. The helper rejects every diagnostic, not just compiler errors.
Resource-derived parameter metadata alone does not prove schema availability;
the real declaration and negative probes are required.

The [association report](../openspec/changes/pilot-public-ip-bicep-create/public-ip-compiler-association.json)
separately records official binary/source identity, independent audit reference,
probe/config/output digests and positive/negative results. The single-file
CLI's embedded catalogue assembly was not independently extracted/hashed.
Historical raw audits remain unsupported and retain their original
`compilerAssociation: "unverified"` field; this separate selected-resource
evidence does not relabel those reports or qualify runtime/live behavior.

## Bridge-derived Public IP templates

The [generator](tools/typespec-bicep/generate-template.mjs) consumes the
generated [bridge fixture](../tests/Cli.Tests/Fixtures/PublicIpBicepBindings.json),
including its separate pilot eligibility/normalized-requiredness metadata.
It does not infer assignments from command names or apply customization defaults.

From the repository root:

```powershell
node toolkit\tools\typespec-bicep\generate-template.mjs tests\Cli.Tests\Fixtures\PublicIpBicepBindings.json tests\Cli.Tests\Fixtures
npm --prefix toolkit\tools\typespec-bicep run test:template
```

The pinned compiler forbids resource-root spread (`BCP401`). The approved
design therefore generates two variants, each declaring exactly one March
Public IP: [tags absent](../tests/Cli.Tests/Fixtures/PublicIpBicepCreate.TagsAbsent.bicep)
and [tags present](../tests/Cli.Tests/Fixtures/PublicIpBicepCreate.TagsPresent.bicep).
The absent variant has neither a tags parameter nor a tags assignment; the
present variant requires the unchanged normalized tags object, including `{}`.
The future adapter must select by **presence**, not tag count.

An omitted nested SKU tier uses a nullable resource-derived parameter and
conditional object assignment. Other fields remain required by the existing
normalized-input policy. Source Int32 bounds are emitted for the timeout;
all field types come from the exact resource-derived compiler schema.
Unknown policy, ambiguous paths, nullable source inputs and additional
unsupported constraints fail explicitly. No `any` or untyped body bypass is used.
Tests verify regeneration, exact compiled assignments and both direct/nested
wrong-type compiler rejection. This is build-only template evidence, not
immutable ARM packaging, runtime variant selection or live deployment proof.

## Packaged Public IP pilot assets

The [packager](tools/typespec-bicep/package-template.mjs) verifies both checked-in
sources against the bridge before publishing either asset, verifies the pinned
CLI against the separate association evidence, compiles with the fixed config
and rejects every diagnostic. It validates exactly one March Public IP per
resource-group template, no dependencies/alternate scope/nested resources,
exact generated parameter coverage and source-derived types, no resource
defaults and retained Int32 bounds.

From the repository root, after compiler setup:

```powershell
node toolkit\tools\typespec-bicep\package-template.mjs tests\Cli.Tests\Fixtures
npm --prefix toolkit\tools\typespec-bicep run test:package
dotnet test tests\Cli.Tests\Cli.Tests.csproj --no-restore --filter "FullyQualifiedName~PublicIpBicepAssetTests|FullyQualifiedName~PublicIpAddressParameterTests" --verbosity quiet
```

It emits [tags-absent ARM JSON](../tests/Cli.Tests/Fixtures/PublicIpBicepCreate.TagsAbsent.json),
[tags-present ARM JSON](../tests/Cli.Tests/Fixtures/PublicIpBicepCreate.TagsPresent.json)
and a [provenance manifest](../tests/Cli.Tests/Fixtures/PublicIpBicepCreate.Assets.json),
published last. The manifest records source/bridge/compiler/catalogue/config/
association identities, source and compiled digests, and zero-diagnostic results.
Bridge/Bicep/association text digests normalize to UTF-8/LF; config identity
retains the association gate's **raw-byte** digest. Compiled JSON hashes cover
exact UTF-8 bytes, with scoped Git attributes preserving LF checkouts.

The fixture-only [asset reader](../tests/Cli.Tests/Fixtures/PublicIpBicepAssets.cs)
loads embedded immutable JSON by normalized tags **presence** (including `{}`),
checks hashes, bridge/source/compiler/catalogue/config provenance and resource
boundaries, and fails explicitly for missing or invalid selected assets.
It neither invokes/acquires a compiler nor modifies the template. Eligibility
still belongs to the existing binder and must run before deployment.
The recorded association/source digests are build evidence, not runtime
recompilation or independent verification of an embedded CLI catalogue.
No product registration or feature dependency is added. Evaluated declaration,
transport, both-surface and live gates remain separate.

### Independent evaluated declaration proof

The [offline snapshots](../tests/Cli.Tests/Fixtures/PublicIpBicepSnapshots.json)
were produced by `Bicep/get_deployment_snapshot` using `.bicepparam` files
referencing the exact packaged ARM JSON, not recompiled Bicep resource source.
They cover defaults with absent tags/tier, explicit tags/tier/timeout, explicitly
empty tags, and Int32 maximum timeout. Synthetic scope metadata is used without
deployment. The snapshot evaluator's implementation version is **unverified**;
this is independent evaluated-body evidence, not another compiler/catalogue
association or service-acceptance claim.

```powershell
npm --prefix toolkit\tools\typespec-bicep run test:snapshots
dotnet test tests\Cli.Tests\Cli.Tests.csproj --no-restore --filter FullyQualifiedName~BicepTemplate_IndependentSnapshot --verbosity quiet
```

The pinned CLI verifies that all four committed parameter files resolve to the
recorded parameter values and unchanged packaged template. Native tests compare
actual customized direct request bodies and generated bindings serialized by the
existing atomic deployment transport with the independent snapshots. The
transport's additional null `reference`/`expression` fields are asserted
explicitly, not treated as value differences or silently ignored. Asset digests
bind the evidence to both immutable variants. No handwritten ARM expression
evaluator, runtime compiler or new structural mapping is added.

### Default-off execution fixture

The non-packable [Public IP pilot fixture](../tests/Fixtures/PublicIpBicepPilot/Azclips.Tests.Fixtures.PublicIpBicepPilot.csproj)
reuses the same linked binder/asset reader for native and scenario tests. Only an
explicit test-host substitution of its Network index selects the adapter;
normal product commands and public metadata remain unchanged.

```powershell
$env:AZURE_TEST_MODE = "Playback"
dotnet test tests\Scenario.Tests\Scenario.Tests.csproj --no-restore --filter "FullyQualifiedName~PublicIpBicepLiveScenarioTests|FullyQualifiedName~PublicIpBicepPilotScenarioTests|FullyQualifiedName~PublicIpScenarioTests|FullyQualifiedName~ScenarioHostTests" --verbosity quiet
```

The adapter preserves customization, validates inputs/assets before HTTP,
rejects detected existing targets, composes existing Incremental deployment
transport and returns the final typed Public IP GET result. Dedicated in-memory
recordings body-match CLI, PowerShell argument binding and the actual cmdlet.
Failures/cancellation cannot produce deployment-object/resource fallbacks or a
direct-create retry.

Two explicitly authorized **real-service create/read/delete lifecycles** now pass
in Australia East, with sanitized body-matched recordings replayed by the command
above. Owned Public IPs/deployment records were removed; the separately authorized
empty test group is retained. The fixture omits unset deployment fields through
the existing serializer hook; normal Resources serialization is unchanged.
This is **not production activation or newly generated March C# qualification**.
Preflight is not atomic race protection; deployment permissions/history differ
from direct creation. Restricted-principal/least-privilege live behavior remains
unverified, and further live provisioning requires scoped authorization. See the
[live evidence and limitations](../openspec/changes/pilot-public-ip-bicep-create/design.md#completed-authorized-live-gates).
To stay on the default path, use the normal Network assembly without fixture
host options. No product backend selector or runtime compiler is added.

## Orchestration

The **compiler owns the workflow**. `STAGE_CATALOG` in
`packages/compiler/src/stages.ts` declares what stages exist, in what order they
run, and whether each runs by default:

```ts
{ id: "tsp-emit",       kind: "emit",      default: "mandatory" }
{ id: "seed-ir",        kind: "transform", default: "mandatory" }
{ id: "tweak-ir",       kind: "transform", default: "on" }
{ id: "flatten-model",  kind: "transform", default: "on" }
{ id: "create-command", kind: "transform", default: "on" }
{ id: "csharp",         kind: "generate",  default: "on" }
```

The resolved plan is a **single linear sequence**. One IR leaves the emit stage
and flows through every enabled transform in catalog order; each generate stage
renders the IR as it stands when its turn comes. There are no branches, so a run
has exactly one IR and the compiler never copies it. Array position *is* the
order.

A host has exactly one orchestration verb: **disable an optional stage**. It cannot
append, insert, or reorder. A stage's section under `stages` can also carry its
options:

```yaml
# aceconfig.yaml
stages:
  flatten-model:
    disabled: true
  tsp-emit:
    options:
      warnAsError: true
```

Disabling a stage simply removes it from the sequence — there is no tree to
reattach, so position stays intrinsic for free. Naming an unknown stage, or
disabling a `mandatory` one, is an error rather than a silent no-op. A run with
no generate stage is reported as a warning: it runs, but writes no files.
`stages` is the compiler's own setting, so it checks the shape: a non-boolean
`disabled` or non-map `options` is an error before any stage runs, and an unknown
key in a section is a warning. A disabled stage's options are ignored.

### `requires` — dependency, not order

In a linear sequence every stage already runs after every earlier one, so
ordering carries no dependency information. A stage whose output would be
*wrong* without an earlier stage has to say so explicitly:

```ts
{ id: "virtual-params", kind: "transform", default: "on", requires: ["flatten-model"] }
```

Disabling a required stage is an error naming both ends, which turns "I
regenerated and the output was quietly wrong" into a config failure you see
immediately. Each id must name an earlier, IR-producing stage.

### Stage discipline (convention, not enforced)

A generate stage renders whatever the IR looks like at its position, so catalog
order carries a rule that no code checks:

1. **Stages that alter existing IR go before the first generate stage**, so
   every backend renders the same canonical IR.
2. **Stages after the first generate stage are purely additive** — new,
   backend-namespaced fields only — so one backend's annotations are inert to
   another's instead of corrupting it.

Language- and client-specific transforms therefore belong in group 2. This is
upheld by review rather than by a mechanism: the catalog is the single place
ordering is decided, and no host can insert into it.

### What a generator accepts

Because a generate stage renders the IR *at its position*, the orchestrator holds
a plain `IR` and cannot know statically that an earlier transform produced the
richer document a given backend needs. A generator therefore declares its input:

```ts
interface Generator<TIn extends IR = IR> {
  readonly name: string;
  readonly accepts: (ir: IR) => GeneratorAcceptance<TIn>;  // required iff TIn narrows IR
  generate(ir: TIn, context: GeneratorContext): void | Promise<void>;
}
```

`accepts` returns the shape `safeParse` already produces, so a Zod schema *is* an
acceptance check — the built-in `csharp` backend sets `accepts:
safeParseTransformedIR` and receives a genuine `TransformedIR`. The orchestrator
runs the check before dispatch and reports `invalid-generator-input` itself, so
the failure is uniform across backends and names the stage whose position
produced the document.

The requirement is conditional on purpose: a backend happy with a bare `IR` omits
`accepts`, while one that narrows *cannot* omit it, so it can never claim a
richer input than it actually established. That pairs with the catalog's
`requires`, which says the same thing at config time.

### Stage implementations, failure, and output

**The compiler owns the implementation behind every stage id.** It maps each
transform id to its step in `@azure-client-engine/transformers`
(`packages/compiler/src/transforms.ts`), so a host supplies no stage code. The two
external stages (`tsp-emit`, `csharp`) run through the host `Runtime`, which is
all a host provides. Each stage gets only its own stage config, in its context as
`config`: the `options` of its section under `stages`. `tsp-emit` reads
`warnAsError`, `trace`, `nostdlib`, `additionalImports` and `emitter` (the
emitter's own options) from its config; the
API version travels with the entrypoint in `CompileInput`. `stages` is the
compiler's only setting, so every other config key is a document fact, and the
compiler hands those to `seed-ir` as its stage config (see
[Generation target](#generation-target)).

Packages layer as `cli` → `compiler` → `transformers`, and every package depends
on `ir`. The transform contract (`TransformStep`, `TransformContext`) lives in
`transformers`, so that package needs nothing from the compiler.

Stages run to the first failure — in a sequence, every later stage would just
consume the broken IR. An emit or transform stage fails when it throws or reports
an error, so a stage reports every problem it finds and the run stops after it.

Captured IR is labeled by stage id (`ir/0-tsp-emit.json`, `ir/1-seed-ir.json`).
Generate stages take a sequence position but produce no IR, so index gaps are
expected. Because a run mutates one IR from end to end, a sink that *retains* a
snapshot **must** copy it: the in-memory collector does, and the CLI's filesystem
sink serializes before its first `await`, so capture costs nothing there.
Generated artifacts carry the `stage` that produced them, and two stages writing
the same path is an error rather than last-writer-wins.

## Transformers

`packages/transformers` holds the implementations behind the compiler's
transform stage ids, together with the contract they implement. A step
implements `TransformStep` and knows nothing about where it runs — the catalog
already placed it. It reports diagnostics through `TransformContext`'s
`reportDiagnostic` delegate, whose parameter shape is declared here; the
compiler passes its own reporter in, and the compiler stops building if the two
shapes drift apart. A run carries one IR, so returning it mutated in place is the
expected shape; returning a replacement works too.

Every step reads its stage config from `TransformContext.config` and checks it
when it runs. A key it does not know is a warning (`unknown-fact` for `seed-ir`,
`unknown-option` for the others) and is ignored, through one shared function,
`warnUnknownKeys` (`src/stage-config.ts`); a step that takes no options warns about
any key it is given. An invalid value is an error that fails the stage
(`invalid-fact`, `invalid-option`); no default stands in for it. A step is a plain
object: it holds no state between runs.

`seedIrStep` fulfils the mandatory `seed-ir` stage, the first transform. It
turns the document facts, the gen-time config the spec cannot provide, into the
IR's `target` (see [Generation target](#generation-target)). It writes only
top-level IR nodes and never renames anything.

`tweakIrStep` fulfils the `tweak-ir` stage, and is **the only place IR-level
renaming happens**. Today it gives every model and enum a name that is unique
across the two, so same-named declarations from different namespaces cannot
collapse onto one name downstream: a generated model type, a member name
composed from it, or an enum a dialect surfaces by name. It runs before the two
stages below it because they denormalize names — `flatten-model` composes
member names from property and model names, and `create-command` copies names
into commands — so a rename after either would leave a stale copy behind. (An
`IRCommand` is different: commands are created downstream and nothing
denormalizes them, so later steps may name their own output freely.) It never
touches `id`, which stays a record of where a declaration came from.

`flattenModelStep` fulfils the `flatten-model` stage: it hoists nested object
members onto their containing model (`ModelHints.flattened`) and projects a
request body onto its operation's parameter surface
(`RequestBodyHints.parameters`). See [Flattening](#flattening). It is additive —
it writes only rendering hints and leaves `IRModel.properties` exactly as
emitted.

The compiler maps each of these steps to its stage id; hosts register nothing.
Every stage *runs* unless its section sets `disabled: true` (`seed-ir` is
mandatory and cannot be disabled); per-service settings such as
`inliningThreshold` and `noInline` arrive through `stages.<id>.options`. The
package participates in the root workspace build and test commands.

## Source identity

Model, enum, and operation IDs use the original TypeSpec namespace in
`IRId.namespace`, not the SDK namespace selected by `@clientNamespace`.
Nested source namespaces are preserved; global declarations use an empty
namespace array. Model and enum names retain their existing SDK-facing naming.
Property IDs and type references use the same source namespaces as their
defining models and enums, including inherited properties.

Operations remain flat in `IR.operations`. Their `IRId` records the source
`module`, TypeSpec `namespace` segments, optional containing `interface`, and
original operation `name`. Namespace-level operations omit `interface`; SDK
client renaming or regrouping does not change this identity. HTTP parameter IDs
carry the same interface scope and retain their original declaration names.
Inherited operations use their effective service interface, not the reusable
base interface or the source of an `op is` declaration.

`IROperation.name` remains the SDK-facing name. Interface identity is not a
rendering hint, and no separate interface collection or metadata inheritance
pass is introduced. Generators group processors using `id.interface`, not the
last namespace segment.

Source-interface identity was introduced in IR 0.7.0. Regenerate older emitted IR to obtain
source-interface ownership; an older SDK client namespace cannot reliably be
split into a TypeSpec namespace and interface.
Regenerate captures emitted with SDK namespace overrides to obtain consistent
source namespaces for models, enums, and their references as well.

## Shared server definitions

IR 0.8.0 stores endpoint definitions once in the root `servers` collection.
Each entry has an `id` (`IRId`) and an `endpoint`, retaining the existing
`literal`, `parameterized`, or `oneOf` endpoint shape.

Every operation still requires `server`, but its value is now a reference to
one of those definition IDs rather than an inline endpoint. `IRSource.server`
also references the shared definition. The emitter creates one definition per
emitted source, with its source module and namespace and the name `server`;
multiple `@server` declarations remain alternatives in that definition.

IR validation rejects missing server definitions and duplicate server IDs.
Generators resolve the operation's reference before constructing its request
URI. Regenerate older IR captures to obtain this breaking wire-format change;
inline operation/source servers are no longer accepted.

## Multipart bodies

IR 0.9.0 preserves resolved `@multipartBody` definitions on request bodies and
individual response alternatives as `multipart`. This is structural metadata,
not an inference from a `Content-Type` header.

`multipart.kind` distinguishes model and tuple forms, `contentTypes` retains all
allowed outer media types, and `parts` preserves declaration order. Each part
carries its MIME name, optionality, repetition, payload type and content types,
typed part headers, and filename/content-type fields when declared. File bodies
also identify their contents field and whether it carries text or raw bytes.
These fields are separate from outer HTTP headers and JSON property names;
model parts reference their corresponding payload-model property IDs.

Model-based bodies retain their existing `type` reference. Multipart tuples
omit that reference rather than substitute `any`; their body shape is fully
described by the ordered parts. Consequently, consumers must inspect
`multipart` as well as `type` when deciding whether a response has a body.
The ordinary `contentType` field remains the selected/default media type.

The emitter includes models/enums referenced only by parts or their metadata,
including tuple payloads. It also recovers ordinary payload-model properties
that TCGC's multipart-response conversion can omit. JSON serialization of a
file model remains distinct from transporting its raw contents as a MIME part.

This contract supplies downstream transformers and renderers with multipart
definitions; it does not implement multipart encoding/decoding in generated
processors. Generation reports a multipart-serialization warning rather than
claiming the processor scaffold is ready to handle MIME data. MIME boundaries
are runtime serialization details, not emitted constants. Regenerate older
captures to obtain the multipart definitions.

## Paging

IR 0.11.0 carries paging at `operation.semantics.pageable`. Semantics are now
independent fields: `pageable` and `longRunning` can coexist on the same
operation, instead of a mutually exclusive `semantics.kind`.

The emitter uses the original REST operation's compiler paging metadata,
including operations with paging properties but no `@list`. `isList` preserves
that distinction. `input` carries offset, page index, page size, and continuation
token roles; `output` carries page items, next/previous/first/last links, and the
response continuation token. Items-only lists and simultaneous link/token roles
are retained without choosing a navigation strategy or inventing a missing
token counterpart. Invalid paging declarations are diagnosed even without
`@list`; ordinary non-paging operations are not diagnosed as malformed lists.

Each role contains its type, optionality/nullability, complete `sourcePath`, and
resolved HTTP `bindings`. Source segments carry declaration identities and
original names, including HTTP envelope properties not materialized in
`IR.models`; those IDs are provenance, not necessarily model-property references.
Bindings distinguish body/query/header/path/cookie locations, preserve wire paths
as arrays (so a literal dot is not a separator), identify emitted request
parameters where available, and qualify response alternatives by status and
media type. Body paths are relative to the actual payload, not source-only
`@body` wrappers. A path of `[]` means the entire body. An unbound role keeps its
source metadata and produces a diagnostic rather than an invented wire path.

The separate `sdk` block preserves pageable disabling/forcing, the next-link
HTTP verb, and parameters to reinject. SDK presentation choices do not erase
REST paging facts. `metadataSource: "sdk"` identifies legacy forced collections
whose items were inferred by `Legacy.markAsPageable` rather than resolved from
standard paging declarations.

This is an IR/emitter contract change, not a generated paging implementation.
The C# IR POCOs carry the new shape. Existing processor rendering consumes the
independent traits and response-body paths; broader pagination strategies and
combined LRO/paging execution still require customization. Rebuild and stage
the generator host after refreshing POCOs. Older captures must be regenerated
or migrated.

## Discriminators

IR 0.10.0 uses TypeSpec's resolved discriminator definitions rather than relying
on TCGC's narrower subtype and union normalization.

For `@discriminator` models, `polymorphism.discriminator` references the
discriminator property ID; its `wireName` is the JSON field name.
`polymorphism.subtypes` is the resolved value-to-model dispatch map. Targets can
be indirect descendants when an intermediate model does not declare a tag;
`parent` still records the actual inheritance chain. Declarations with no known
variants retain an empty map. Multiple string aliases and empty-string tags
are preserved. The child `discriminatorValue` convenience is emitted only when
an ancestor selects it with exactly one value; use the dispatch map for aliases.
No unknown-value fallback policy is imposed by this metadata.

`@discriminated` unions live in `discriminatedUnions`, referenced through
`{ kind: "discriminatedUnion", id }`. Named definitions preserve shared and
recursive unions without recursively embedding their definitions. They record
`discriminatorPropertyName`, `envelope` (`object` or `none`), and
`envelopePropertyName` for object envelopes.

Each union's `variants` preserves declaration order. `value` is the wire tag;
its absence denotes the unnamed default variant, distinct from an empty-string
tag. The payload has a `type`, `nullable`, and an optional exact `literalValue`.
An exactly-null payload omits `type` and carries `literalValue: { kind: "null" }`.
This keeps tagged null payloads separate from an outer nullable envelope.
Single-variant and enum-like discriminated unions are not flattened, while
ordinary structural unions keep their existing representation.

The emitter bypasses only SDK discriminator restrictions for which TypeSpec
provides a valid definition that this IR represents; unrelated diagnostics
remain errors. Generator code and its generated C# contract are unchanged by
this IR/emitter change, so consuming the new union references in the C#
generator remains unsupported.

## Enum value types

IR 0.16.0 gives `IREnum.valueType` the primitive kind of an enum's values:
`string`, or one of the integer and float kinds (`EnumValueKinds`, a subset of
`PrimitiveKinds`). Before it, every numeric enum collapsed to `number`. The
emitter takes the kind from TCGC, which reports a union's declared scalar and
otherwise guesses from the values: `float32` once one has a decimal point, else
`int32`. A guessed `int32` or `float32` is widened to the first of `int32`,
`int64`, `float32`, `float64` that holds every value: 3000000000 is an `int64`,
`1e-7` (no decimal point, yet no integer) a `float32`, and `1.23456789`, more
digits than a `float32` keeps, a `float64`. A reported kind is never narrowed.
An enum whose values have any other kind is reported
(`unsupported-enum-value-type`) and not emitted.

The C# generator emits no enum types. It renders an enum as that primitive, in
models and processors alike: a string enum is a `string`, an `int64` enum a
`long`. The XML doc of each member an enum types lists the enum's values (see the
generator README), so they stay visible in the generated code. The members also stay
in the IR, for a dialect to offer as completions.

## Flattening

The IR records property flattening as *resolved* rendering metadata, so a
transform decides naming and collisions once and the generator does not
re-derive them.

`ModelHints.flattened` lists the members hoisted onto a model from nested object
properties. Each entry carries the final C#-facing `name`, the leaf `property`
id, the `via` ids of the container properties walked from the containing model
to reach it (outermost first, and at least one, since a flattened member always
crosses a nesting hop), `optional` (true when any hop is optional), and the
`visibility` phases every hop shares. An absent
`visibility` means unconstrained, matching `IRProperty.visibility`. The list
belongs to the model because collision resolution considers the model's whole
member set, and because every payload use site must agree on the result.

`RequestBodyHints.parameters` projects a body onto an operation's parameter
surface when `flatten.into` is `self`. Entries are deliberately not references
into the body model's `flattened` table: the projection filters by HTTP binding
and lifecycle phase, and resolves names against *that* operation's path, query,
and header parameters, so two operations sharing a body model can legitimately
disagree. An empty `via` is a top-level body property promoted as-is.

`IRModel.properties` is untouched by either field. The IR keeps wire truth — the
wire path is each hop's `wireName` — and ids are invariant under renaming
transforms, so the references stay correct however members are later renamed.

`flattenModelStep` populates both fields, and the C# generator consumes them —
see [Flattening](../packages/generator/README.md#flattening) for the emitted
shape. Both fields are optional, so captures predating 0.12.0 remain valid.
IR 0.13.0 split 0.12.0's id `path` into `property` + `via` — the shared
`IRPropertyRef` shape that a command's body-parameter source and pagination
`items`/`nextLink` also use — so 0.12.0 captures carrying flattening or commands
must be regenerated. Regenerate the IR JSON Schema and the C# POCOs to pick up
the new types.

### When a nested model is flattened

Each object property typed as a named model is decided bottom-up, so a nested
model has already flattened its own members by the time its container considers
it:

- A `properties` or `error` container — the ARM resource and error envelopes —
  always flattens, whatever its size.
- Any other container flattens only while the nested model renders fewer members
  than the **inlining threshold, 100 by default**.

The count is cumulative: the nested model's own properties that were not
themselves flattened, plus every member flattened into it. A model declaring 98
scalars and one 2-member nested model therefore counts 100 and stays nested,
although it declares only 99 properties.

The threshold is a generation-time setting only — `inliningThreshold` in the
`flatten-model` stage options, beside `noInline`, which keeps named models nested
whatever their size. An absent threshold is 100; a value that is not a number, 0
or more, fails the stage. Spec decorators such as `@flattenProperty` do not raise
or bypass it.

### Visibility of what was flattened through

Flattening would otherwise *double* a surface rather than reshape it: the
container and every member hoisted out of it would both be public. Two existing
IR fields resolve that, and the generator reads both:

- **The container leaves the public surface.** A property the transform hoisted
  carries `flatten.into = "self"`, and the generator emits it `internal` with
  `[JsonInclude]` — it is still what serializes, and System.Text.Json skips a
  non-public member without being told otherwise. Hoisting is all-or-nothing per
  container, so nothing becomes unreachable. The container's *type* stays public;
  only the member is hidden, matching what AutoRest PowerShell does.
- **A read-only member gets no setter.** When `FlattenedMember.visibility` names
  no create or update phase, the member is server-owned, so only a getter is
  emitted. Deserialization is unaffected: it fills the nested properties, never
  the `[JsonIgnore]` accessor — which is why this needs none of AutoRest's
  explicit-interface machinery.

Body parameters need no equivalent rule: `projectBodyParameters` already filters
by lifecycle phase, so a read-only member never reaches an operation's parameter
surface.

## Generation target

IR 0.14.0 lets `target` (`IRTarget`) sit on `IR` as an optional field, while
`TransformedIR` still requires it. A root field is required on `IR` only if the
emitter produces it, and a target is resolved from generation-time configuration
by the `seed-ir` stage.

`IRTarget` holds the root namespace and the project name, plus optional
`serviceName` and `description`: facts about the generated extension that the
spec cannot provide. They live on the target only for now; a dedicated node may
replace that as more such facts arrive. The C# generator does not read the two
optional facts yet.

IR 0.15.0 removed `directories` and `version` from `IRTarget`. Where files land in
the generated project (`Models`, `Processors`) is the C# generator's own
convention, and an extension's version is decided at release, not at generation:
the generated `.csproj` carries no `<Version>`, and finalizing an extension adds
one. `IRTarget` is strict, so a 0.14.0 capture that carries either field no longer
parses; regenerate it.

### Document facts and `seed-ir`

The facts are config keys, written as in the config file (kebab-case). The CLI
and the compiler each take their own keys; every other top-level key is a fact,
and the compiler hands those to `seed-ir` untouched:

```yaml
# aceconfig.yaml: the compiler's `stages` beside document facts
stages:
  flatten-model:
    disabled: true
root-namespace: Contoso.Widgets
project-name: Contoso.Widgets.Client
description: Widgets for AzClips
```

| Fact | Target field | Default when absent |
|---|---|---|
| `root-namespace` (dotted) | `rootNamespace` | the first source's namespace, else `Generated` |
| `project-name` | `projectName` | the root namespace |
| `service-name`, `description` | `serviceName`, `description` | unset |

Facts come only from config: no CLI flag sets one. A missing fact gets its
default. A fact with the wrong type or an empty value is an `invalid-fact` error
that fails `seed-ir`: every such error is reported, no default stands in, and the
run stops. A key `seed-ir` does not know is an `unknown-fact` warning, which is
how a misspelled key surfaces, and how a leftover `version` or `directories` is
reported. `create-command` carries the target into the `TransformedIR`, and
fails on a document without one; so does the C# generator
(`ace-generator/missing-target`), which has no namespace of its own to fall back
on.

## IR JSON Schema (cross-language contract)

The IR is defined once, in TypeScript, as [Zod](https://zod.dev) schemas under
`packages/ir/src` — that is the single source of truth. Non-TypeScript consumers
(notably the C# generator) must **not** hand-duplicate those types. Instead, a
JSON Schema is *derived* from the Zod schema; downstream languages code-generate
their own types from it (e.g. C# via NJsonSchema / a Roslyn source generator).

`ir.schema.json` is a **build artifact, not source** — it is not committed.
Generate it on demand into wherever a consumer needs it via `--output-dir`
(default: the package's gitignored `dist/`):

```bash
# Emit to a chosen directory (note the `--` separating npm's args from the script's):
npm run schema -w @azure-client-engine/ir -- --output-dir <dir>

# Verify a previously-emitted artifact is in sync with the Zod schema (CI):
npm run schema:check -w @azure-client-engine/ir -- --output-dir <dir>

# With no --output-dir, both default to packages/ir/dist/ir.schema.json:
npm run schema
```

The `--` is required so npm forwards `--output-dir` to the script rather than
consuming it as its own option. (In PowerShell, invoke through `cmd /c "…"` or
call `node packages/ir/scripts/emit-json-schema.mjs --output-dir <dir>` directly,
since PowerShell strips a bare `--`.)

**Workflow:** a build/codegen step regenerates the artifact into its output
location as needed; `schema:check` guards against drift between the emitted
artifact and the Zod source.

**Fidelity caveat:** JSON Schema is a *structural* contract only. Cross-field
refinements expressed with Zod `.superRefine` (e.g. a `custom` LRO polling
strategy requires `customPollingUrlPath`) cannot be represented and are **not**
carried across. Authoritative validation stays in the Zod emitter; generators may
trust that any IR they receive has already been validated, and should gate on the
`schemaVersion` field (see `IR_SCHEMA_VERSION`).

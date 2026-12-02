## Context

See [proposal.md](proposal.md) for the third POC target. Public IP established a single-resource schema/binding path and default-off execution fixture, not a general composition engine.

The initial source trace shows:

- [NewVMProcessor_Orchestrator.cs](../../../src/Extensions/Compute/Customization/NewVMProcessor_Orchestrator.cs) normalizes tags/storage/authentication, resolves image metadata and security policy, chooses existing NICs or creates a NIC, then delegates VM creation. Its final output hook retrieves and enriches the VM.
- [NewNetworkInterfaceProcessor_Orchestrator.cs](../../../src/Extensions/Compute/Customization/NewNetworkInterfaceProcessor_Orchestrator.cs) resolves new/existing/disabled NSG and Public IP choices, resolves or creates a VNet/subnet, creates dependencies and submits the NIC.
- Subnet selection supports an ID, a name in an existing VNet, reuse of a default/first subnet, or VNet creation with subnet definitions. These are command policies, not consequences of the VM resource schema.
- Compute currently uses its own atomic [NewVMProcessor.cs](../../../src/Extensions/Compute/Processors/NewVMProcessor.cs) and network processors. Do not assume their command properties are already canonical TypeSpec identities. The VM processor targets `2025-11-01`; the inspected network lookup paths use `2025-05-01`. These observations are not source/compiler qualification.
- The Public IP [template generator](../../../toolkit/tools/typespec-bicep/generate-template.mjs) explicitly accepts one resource type and a limited optional-root-field design. Its source/binding/asset checks cannot simply be relaxed to obtain a multi-resource result.

On 2026-12-01 the user approved extending this change and proceeding with an isolated offline implementation. That initial approval did not authorize VM live execution; the separately approved bounded live extension is recorded below.

### Qualified source inventory

The initial real-source probe reused the already pinned source `965a33b4c632fb1aaf5f2ea02e6d603e1c81baa6`, patched upstream converter `754a33f2ddc902afe583acb6e46316afbd59bc5d`, and the existing isolated compiler 1.18.0 / Azure libraries 0.74.0 closure. Neither product pins nor the Public IP March fixture change.

| Resource | Current VM-workflow API, also selected for this POC | Generated types | Property correspondence records | Writable scope |
| --- | --- | --- | --- | --- |
| VM | `2025-11-01` | 495 | 375 | ResourceGroup (8) |
| VNet, including inline subnets | `2025-05-01` | 585 | 565 | ResourceGroup (8) |
| NIC | `2025-05-01` | 540 | 517 | ResourceGroup (8) |
| NSG, including inline rules | `2025-05-01` | 540 | 516 | ResourceGroup (8) |
| Public IP | `2025-05-01` | 541 | 519 | ResourceGroup (8) |

Both service programs compiled with zero errors and no incompatible-library diagnostics; each selected resource had readable and writable scope 8. This establishes source projection/conversion availability, not canonical binding, official compiler association, evaluated-body or live parity.

### Workflow inventory and selected boundary

The VM orchestrator (lines 90-218) parses tags/storage/network arguments, resolves image OS/plan/security/authentication, selects existing NICs or invokes the NIC orchestrator, and constructs the atomic VM input. Image-version and image-metadata reads (lines 257-331) remain read-only policy work. The final output hook (lines 338-364) reads the VM and enriches NIC/Public IP/instance-view information; a deployment does not replace that hook.

The NIC orchestrator (lines 41-89, 92-188, 259-295) resolves NSG/Public IP create/reference/omit policy, resolves or creates the VNet/subnet, and creates the NIC. Subnets and NSG security rules are inline in the current atomic request bodies and remain inline in this POC. Image resources, disk encryption sets and existing NICs are references when supplied, not implicitly created resources. OS managed-disk settings are part of the VM body; no separate disk, storage account, resource group or image is created by the traced workflow.

Command tags/location fan out to created dependencies; VM name determines default NIC/NSG/Public IP names; OS metadata selects the NSG rule and authentication profile. Network IDs flow into NIC IP configurations and then the VM network profile. These are explicit customization decisions, not generated schema relationships. The handwritten atomic processors do not have canonical command provenance: the adapter boundary is their captured normalized JSON body, joined through canonical operation/property sources to upstream Bicep correspondence, not guessed C# property identities.

The first composition uses one resource-group Bicep source with symbolic references and the five resource types above. Per-resource parameterized sources are generated before composition. Existing dependencies must not become writable declarations. Baselines cover an all-new graph and existing references; additional authentication/network options are qualified only when explicit evidence is added.

Existing evidence to preserve includes [atomic VM body tests](../../../tests/Extensions.Compute.Tests/NewVMProcessorTests.cs), the Compute resolver/security/tag tests in that project, [CLI/PS metadata tests](../../../tests/Cli.Tests/VmCreateTests.cs), [PowerShell binding tests](../../../tests/Cmdlets.Tests/NewVMCmdletTests.cs), and [network lifecycle playback](../../../tests/Scenario.Tests/Compute/VMNetworkScenarioTests.cs). The POC adds direct normalized-body capture and template comparison rather than treating those existing tests as template proof.

## Goals / Non-Goals

**Goals:**

- Determine whether a bounded existing VM workflow can be represented as generated declarations plus an explicit composition recipe.
- Identify which command-to-atomic-input transformations remain customization and which structural mappings can be generated.
- Produce parameterized per-resource templates and a composed offline prototype with reproducible evidence, or explicit blockers, before recommending a runtime implementation.

**Non-Goals:**

- Inferring a complete VM workflow from API schema relationships alone, replacing all customization, or claiming all VM options work.
- Regenerating/building all Compute/Network C#, fixing unrelated generation collisions or upgrading product toolchains.
- Implementing a product execution framework, changing the existing Public IP fixture, deploying resources outside the separately approved live extension, changing roles or storing real credentials.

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

Use captured, normalized requests from the unchanged orchestration for the first prototype. Whether shared pure helpers or a narrow planning seam should later be extracted is a conclusion of this POC, not permission to refactor product code now.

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

## Implemented Offline POC (2026-12-01)

The user approved extending this existing change and proceeding with offline implementation. The selected APIs match the current VM workflow, the source/upstream/compiler pins are unchanged, and the recipe preserves the current inline-subnet/inline-rule representation. This records the implementation boundary approval; it does not authorize runtime integration or live execution.

### Per-resource generation and composition

[vm-composition.mjs](../../../toolkit/tools/typespec-bicep/vm-composition.mjs) generates five independent parameterized resource templates and four composition cases in [the fixture directory](../../../toolkit/tools/typespec-bicep/test/fixtures/vm-composition). Each has Bicep source, compiled ARM JSON, synthetic parameters and an ARM-JSON-referencing `.bicepparam` file. The report records source/upstream/toolchain/compiler identity and schema, binding, baseline, source and template hashes. Scoped Git attributes preserve LF for hashed generated assets and the normalization baseline across checkouts. Raw correspondence remains in memory; no VM correspondence dump or competing schema converter was added.

The [normalized-body adapter](../../../toolkit/tools/typespec-bicep/create-bindings.mjs) resolves each captured wire path through the canonical operation/model/property identities, then joins those actual TypeSpec sources to upstream Bicep correspondence. Missing, ambiguous or read-only assignments fail explicitly. This is not a claim that handwritten Compute C# properties have canonical command provenance. Ordinary public command generation and the Public IP-specific binding path remain unchanged.

Parameters represent normalized resource fields/blocks, not a second CLI argument dialect. Examples include `vm_properties_storageProfile`, `vm_properties_osProfile`, and `nic_properties_ipConfigurations`. Source-derived sensitivity makes the entire VM OS profile a secure object. Compiled parameter values are compared with the exact normalizer values; templates have no credential outputs. All committed credentials/key material are synthetic offline fixtures.

The composition recipe owns only the reviewed VM-to-NIC and NIC-to-subnet/NSG/Public IP links. It substitutes symbolic references inside generated normalized-body assignments, preserving other nested values and fields. Inline subnet IDs depend on both the generated VNet symbol and its subnet-name parameter. Compiler-emitted `dependsOn` edges are checked, not inferred merely from ID-shaped strings. Unresolved existing references, cycles, duplicate symbols/identities/parameters and unmapped fields fail rather than being silently dropped.

| Case | Writable resources | What is exercised |
| --- | --- | --- |
| NewWindows | VNet/subnet, NSG/rule, Public IP, NIC, VM (5 resources) | Default Windows image, password profile, RDP rule, shared tags, storage SKU and disk delete option |
| NewLinux | Same five resources | Synthetic fixed-version Linux image metadata, SSH profile and SSH NSG rule |
| ExistingNic | VM only (1) | Existing NIC remains a reference; primary-NIC settings are retained |
| ExistingDependencies | NIC and VM only (2) | Existing subnet/VNet, NSG and Public IP are not writable resources |

### Independent evidence and its limits

[VmBicepCompositionTests.cs](../../../tests/Scenario.Tests/Compute/VmBicepCompositionTests.cs) invokes the real CLI parser, existing VM/NIC orchestration, normalization helpers and atomic serializers through a strictly bounded fake HTTP backend. The backend supplies synthetic read metadata and service-shaped create responses, including child subnet IDs. It never uses live authentication or an actual provisioning endpoint. The checked-in [request baseline](../../../tests/Scenario.Tests/Compute/Fixtures/VmBicepNormalizedRequests.json) is rechecked against that unchanged customization.

The Bicep snapshot tool independently expanded all four parameter inputs against the **compiled ARM JSON**, not a second Bicep compilation. The [frozen snapshots](../../../toolkit/tools/typespec-bicep/test/fixtures/vm-composition-snapshots.json) have zero diagnostics and exactly match expected resource inventory, API versions, dependency IDs and non-secure normalized bodies. Nested nulls, empty collections and existing-reference bodies are preserved. Root `id`/`name` nulls in the old wire envelopes are deliberately replaced by declaration-owned identity; every non-null caller-supplied root identity is rejected. This is normalized resource-body parity, not byte-identical HTTP-envelope replay.

The snapshot evaluator deliberately leaves secure `osProfile` parameters unresolved. Tests require that exact placeholder and compare secure parameter binding/compiled values separately. **Independent secure-profile expansion is not proven.** The evaluator implementation version remains unverified; official compiler version/digest and each exact ARM input hash are verified.

The newer isolated ARM 0.74.0 closure is locally exercised, not upstream-peer-range certified. Full writable-schema/constraint parity, arbitrary VM options, other graph shapes, multiple NIC/IP-configuration cardinalities, create/update races, and service acceptance are not implied by the four cases. Parameterized values do not make topology runtime-dynamic: resource create/reference/omit modes and arrays containing symbolic links are compiled for the captured plan. Unknown new top-level fields require regeneration/source verification.

### Command output parity extension (2026-12-02)

The user requested full output comparison in addition to normalized request comparison. The explicitly selected [output fixture](../../../tests/Scenario.Tests/Compute/Fixtures/VmBicepOutputFixture.cs) lives only in the scenario test assembly. It preserves the current CLI/PowerShell command metadata except for the selected processor type; normal hosts still load the product Compute index and direct customization.

For each fixed captured plan, the fixture submits the actual compiled ARM JSON and parameter file through the existing `NewResourceGroupDeploymentProcessor`, waits for simulated asynchronous deployment completion, then invokes `GetVMProcessor_Orchestrator` with `ShowDetails = true`. That read uses the same `VirtualMachineDetailEnricher` helpers and instance-view expansion as the current VM-create output hook. Deployment metadata/outputs are captured internally, not returned as the VM. The fixture verifies final resource identity and emits only the enriched `VirtualMachine`.

The fake deployment service constructs its resource state from the frozen independent Bicep snapshot, **not from the direct command's output or normalization baseline**. Both template and parameter bytes are SHA-256-associated with that snapshot. The existing snapshot resources are unchanged; parameter digests additionally identify the already evaluated inputs. The service explicitly supplies the unresolved synthetic secure OS profile from the submitted parameters; this is simulated ARM parameter binding, not new independent secure-profile evaluation.

The direct service constructs its state from real customization PUT bodies. Both services then apply the same small service-response model: provisioning state, VM instance-view statuses, assigned NIC IP/MAC addresses, Public IP/DNS data, and password omission. Their resulting VM objects are independently read and enriched by product processors. The normalization baseline remains a request baseline; output comparison runs fresh against current customization, without copying an expected VM object into either response.

`TemplateDeployment_MatchesCompleteCustomizationOutput` compares the complete typed result and its entire serialized JSON with no field exclusions for NewWindows, NewLinux, ExistingNic and ExistingDependencies, separately on CLI and on the real `New-AzVM` cmdlet runspace (eight paired comparisons). It additionally requires populated power state/private IP/MAC/provisioning fields, public IP/FQDN or their expected absence, a cleared nested instance view, and no administrator password. This certifies the returned public VM object and JSON serialization for these fixtures, not a spawned CLI process, every console output format/query, or PowerShell display formatting.

Six failure cases cover failed deployment, forbidden/empty/wrong-identity final VM reads, and failed NIC/Public IP enrichment. Each requires failure with no VM output and no direct-create fallback; failed deployment must not trigger the final VM read. Four further cases reject changed size, password, zone or tags before any HTTP. The fixture validates all bound command properties against the selected captured plan (including the fixed PowerShell JSON encoding of tags), and deliberately does not implement general parameter binding/planning for arbitrary VM inputs.

**Verdict:** the template-backed fixture can return the same complete output as current customization for all four plans on both surfaces under this service-response model. Actual Azure provisioning/assigned values, service-side defaults/redaction, deployment permissions/failure ownership, arbitrary options and live output parity remain unqualified. No product processor, normal command registration, source pin or package/project dependency changed.

### Output parity validation (2026-12-02)

| Exact command/check | Result |
| --- | --- |
| `dotnet test tests\Scenario.Tests\Scenario.Tests.csproj --no-restore --filter FullyQualifiedName~VmBicepCompositionTests --logger 'console;verbosity=minimal' --verbosity quiet` with `AZURE_TEST_MODE=Playback` | 19 passed: original request baseline, eight complete-output comparisons, six output failure cases and four fixed-plan guards |
| `node --test --test-concurrency=1 toolkit\tools\typespec-bicep\test\vm-composition.test.mjs` | 7 passed, including exact template/parameter snapshot association, all composed/standalone assets and existing ownership/negative checks |
| `dotnet build azclips.slnx --no-restore --verbosity quiet` | Passed, zero errors; 15 unrelated existing nullable/platform/test-analyzer warnings |
| `dotnet test tests\Scenario.Tests\Scenario.Tests.csproj --no-restore --no-build --filter 'FullyQualifiedName~VmBicepCompositionTests\|FullyQualifiedName~VMNetworkScenarioTests\|FullyQualifiedName~PublicIpBicepPilotScenarioTests\|FullyQualifiedName~PublicIpBicepLiveScenarioTests' --logger 'console;verbosity=minimal' --verbosity quiet` with `AZURE_TEST_MODE=Playback` | 43 passed, including the 19 focused VM checks and unchanged Network/Public IP playback regressions |

This adds 18 tests to the original scenario selection. The final regression selection and asset run cover 50 distinct passing tests; the 19-test focused run is a subset, not an additional 19 tests. No live Azure request or resource provisioning was performed.

### Reproduction

Use the already prepared isolated toolchain/source checkout from the Public IP experiment. The pinned checkout must also contain the Compute `.tsp` subtree under `specification/compute/resource-manager/Microsoft.Compute/Compute`. No dependency restoration, source-pin upgrade or Azure call is part of these commands.

```powershell
# Explicit regeneration only; normal tests compare rather than rewrite the baseline.
$env:AZURE_TEST_MODE = 'Playback'
$env:AZCLIPS_VM_CAPTURE_FILE = Join-Path (Get-Location) 'tests\Scenario.Tests\Compute\Fixtures\VmBicepNormalizedRequests.json'
dotnet test tests\Scenario.Tests\Scenario.Tests.csproj --no-restore --filter FullyQualifiedName~VmBicepCompositionTests
Remove-Item Env:\AZCLIPS_VM_CAPTURE_FILE

node toolkit\tools\typespec-bicep\vm-composition.mjs toolkit\tools\typespec-bicep\dist\newer-network-probe toolkit\tools\typespec-bicep\dist\newer-network-probe\source toolkit\tools\typespec-bicep\test\fixtures\vm-composition
node --test --test-concurrency=1 toolkit\tools\typespec-bicep\test\vm-composition.test.mjs toolkit\tools\typespec-bicep\test\projected-create.test.mjs toolkit\tools\typespec-bicep\test\template.test.mjs toolkit\tools\typespec-bicep\test\snapshot.test.mjs
```

Changing a compiled asset/parameter input requires independent snapshot regeneration and hash review; the generator does not fabricate replacement snapshots from normalizer expectations. Do not copy real credentials into these fixtures.

### Validation results

| Command/check | Result |
| --- | --- |
| The exact `vm-composition.mjs` generation command above | Passed: five standalone resource templates and four composition parameter cases; zero compiler diagnostics, exact resource-derived type associations and unchanged compiled parameter values |
| The exact combined `node --test --test-concurrency=1` command above | 27 passed: source correspondence/constraints, VM composition/ownership/negative cases, and existing Public IP template/snapshot regressions |
| `dotnet test tests\Scenario.Tests\Scenario.Tests.csproj --no-restore --no-build --filter 'FullyQualifiedName~VmBicepCompositionTests\|FullyQualifiedName~VMNetworkScenarioTests\|FullyQualifiedName~PublicIpBicepPilotScenarioTests\|FullyQualifiedName~PublicIpBicepLiveScenarioTests' --logger 'console;verbosity=normal' --verbosity quiet` with `AZURE_TEST_MODE=Playback` | 25 passed, including the four-plan normalization baseline; no live Azure execution |
| `dotnet build azclips.slnx --no-restore --verbosity quiet` | Passed, zero errors; unrelated existing test-analyzer warnings |
| Independent `get_deployment_snapshot` for NewWindows, NewLinux, ExistingNic and ExistingDependencies using the synthetic metadata from the baseline | Four zero-diagnostic snapshots; non-secure resource bodies match exactly. Secure profiles intentionally remain unresolved |
| `openspec validate explore-vm-bicep-composition --strict` and `git diff --check` | Passed |

NewWindows and NewLinux compile to byte-identical ARM templates: OS/image/NSG-rule differences are parameters, not a second handwritten Windows/Linux template implementation. This is 52 focused automated tests plus the four independent snapshot evaluations, not a live-service claim. The seven VM asset tests, 25 scenario tests and solution build were rechecked after making baseline export explicitly LF-stable.

### Feasibility verdict and next boundary

The offline result establishes that five source-qualified resource types can produce individual parameterized ARM assets and a composed graph reproducing four existing customization request plans, with the secure-evaluation qualification above. The approved output extension additionally establishes full returned-object/JSON parity for those four plans on both surfaces under the recorded fake service model. At that offline checkpoint no product processor was switched, no runtime compiler/planner was added and no VM was deployed. The separately approved live extension below adds bounded Windows CLI service/output evidence, not product activation.

The next runtime design should introduce a reviewed planning seam: preserve the existing image/auth/security/network policy and read lookups, but collect normalized resource inputs and explicit create/reference/omit decisions **without sending resource mutations to Azure**. Both the explicit-planner and controlled-capture options below can satisfy this boundary. Feed the resulting plan to qualified generated assets, then reuse the existing enriched final VM read. The fake capture backend is a test oracle, not a production-ready planning executor.

Before a general runtime fixture or product adoption, review API/option coverage, template/parameter sensitivity, deployment permissions/history, existing-resource ownership, error/cancellation behavior, partial creation and non-transactional cleanup. The output fixture is fixed-plan and offline only. Existing references must stay non-writable; no automatic direct fallback, rollback deletion, backend activation or VM live-cost authorization follows from this POC.

## Future Production Planning Options (recorded 2026-12-02)

The user requested retaining the following two options for future implementation and allowing them to coexist. Neither is implemented or selected as the sole production architecture by this POC. Recording them does not extend the approved implementation/live-execution scope.

### Option A: Explicit shared normalization and planning

Extract or reuse command policy and input builders behind an explicit planning interface. CLI/PowerShell inputs and permitted read-only lookups produce normalized resource inputs, resource identities, create/reference/omit choices and dependency references, without invoking resource-create HTTP operations.

```text
Command inputs -> shared policy/input builders -> resource plan
                                                   |-> direct API executor
                                                   `-> template binder/deployment
```

This makes the planning contract explicit and avoids simulated create responses. Direct and template execution can share normalization rather than maintain two copies of business policy. The trade-off is the reviewed refactoring needed to separate existing orchestration into planning and execution while preserving defaults, errors and output behavior.

### Option B: Controlled atomic-operation capture/planning

Run existing customization under an explicitly selected planning executor. At each qualified atomic operation, record the operation identity, API/scope/name and already normalized body instead of performing the mutation. Supply a qualified planned-resource view containing only derivable values needed by the remaining customization, so it can prepare dependent operations.

```text
Existing customization -> atomic-operation planning executor
                               |-> record normalized operation
                               `-> return qualified planned-resource view
                         -> complete resource plan -> template binder/deployment
```

This supports developing direct-API customization first, then qualifying template support with less workflow rewriting. Planning mode must be active before customization begins; each recorded body is post-customization, but waiting until the whole mutating workflow finishes would be too late.

For the traced VM flow, resource IDs can be derived from scope/type/name, and inline subnet IDs from VNet identity plus subnet names. These values let customization carry NIC/NSG/Public IP/subnet references forward without creating resources. Composition rewrites supported references to resources in the plan into symbolic links such as `nic.id`; known existing references stay external.

The production seam should be at atomic-operation execution, before network mutation and LRO polling, rather than a general fake Azure HTTP server. Constructing an in-memory request object is not itself prohibited; sending a resource mutation during planning is. Read-only lookups for actual existing resources/image metadata may remain real, while reads of newly planned resources must use the qualified planned view. Do not invent assigned IPs, provisioning success or other unavailable service-computed values to drive command policy. Unsupported operations or result-dependent branches must fail explicitly unless a separately reviewed deferred-value solution is provided. Defer real resource output/final enrichment until actual deployment succeeds.

The current test backend demonstrates selected planned responses but is not a drop-in production executor or evidence of arbitrary workflow support.

### Coexistence and shared qualification

- Treat A and B as alternative **plan producers**, separate from direct-API versus deployment execution. Different commands, or explicitly qualified subworkflows, may use different producers while targeting the same normalized-plan/composition contract.
- Allow future gradual migration between the options; do not require a repository-wide switch. Select the producer explicitly before planning. Do not silently retry with another producer or fall back to real resource writes when planning fails.
- Both must identify resource scope/type/API/name, normalized writable inputs, create/reference/omit ownership, sensitive values and dependency references. Composing subplans must reject duplicate/conflicting identities, unresolved references and cycles, without mixing real writes into preparation.
- Generate qualified field/type/constraint/sensitivity bindings from TypeSpec/source correspondence at build time. Captured requests exercise and verify these bindings; sample executions are not a complete schema definition. Relationship paths still need schema evidence or reviewed recipe annotations rather than replacing arbitrary ID-looking strings.
- Feed qualified generated assets/template variants and preserve the existing final GET/enrichment contract. Neither producer alone establishes support for every topology, runtime Bicep compilation, all VM options or live Azure parity.
- Before implementing either option, extend the existing body/ownership/output comparisons with explicit no-mutation planning checks, planned-response/lookup coverage and failure/cancellation tests. Resource mutations must be blocked before transmission, and unsupported cases must not produce resource-success output or leak sensitive plan values.

## Bounded Live Parity Extension (approved 2026-12-02)

The user explicitly approved two independent fresh creations, one using the current API customization and one using the generated template, in the authorized active Azure CLI subscription. The subscription and unique owned resource-group names are supplied through explicit live-test environment gates, not checked-in local configuration. The reference is `VmCreateScenarioTests.CreatesVirtualMachine`: CLI, `westus2`, `Standard_D2ds_v6`, Windows Server 2022 Datacenter Azure Edition, `azadmin`, one VNet/default subnet (`10.0.0.0/16`, `10.0.0.0/24`), default NSG/Public IP/NIC and VM. Only scoped group names and the fresh in-memory password differ from the existing input.

Read-only preflight found 20 regional and 20 Ddsv6-family cores available, sufficient for two two-core VMs. The SKU reports zonal restrictions; this scenario does not request a zone. Neither quota nor SKU listing guarantees regional allocation capacity.

The test captures actual direct-customization resource PUT bodies in memory, never exports a recording or real parameter file, and feeds the existing source-qualified composer. Any test-time Bicep compilation remains isolated qualification tooling, not runtime product compilation. The composed symbolic references must resolve in the second deployment's scope, not link back to the API-created resources. Neither a production planner nor general runtime input support is added.

The template path uses the existing deployment/LRO and detailed-read/output fixture with explicitly supplied captured inputs. Required template parameters must be present before submission. The original fixed-plan fixtures retain their exact-input and immutable-snapshot checks.

Compare each create output with its own live detailed VM read, then compare the complete public VM object/serialized shape across the two independent creations. Permit only explicit normalization of owned VM/NIC resource-group prefixes and assigned public/private IP and MAC values, validating those values and reporting the exact paths whose values differ. Preserve missing-versus-null distinctions and all other fields. Generated disk identities are not exposed by the current public VM model; this does not certify every raw REST response field.

Each creation has a 30-minute cancellation deadline. Only unique, previously absent test-owned groups may be created/deleted. Cleanup runs with independent deadlines even after failure and requires confirmed group absence; cleanup errors must be surfaced, not swallowed. Authentication may reuse the current Azure CLI login without changing persistent account/profile settings. Passwords/tokens must never enter operating-system process arguments, logs, checked-in files or reports.

### First live attempt and null-parameter correction

The first attempt created the API-customization VM successfully and its complete output matched its own detailed live read. ARM rejected the template before template-side resource creation: a captured NSG `tags: null` became an explicit `value: null` for a non-nullable object parameter, which ARM treated as a missing required value (`InvalidTemplate`, `nsg_tags`). Both owned groups were deleted and independently confirmed absent by Azure CLI.

The composer now emits a nullable resource-derived parameter (`?`) when the captured field value is explicitly null, preserving the null rather than guessing an empty object or dropping the field. The pinned compiler verifies whether the resource assignment accepts that nullable input. The output fixture rejects missing required parameters and null values for non-nullable parameters before any HTTP submission. A focused regression checks `nullable: true`, the unchanged null parameter value and the retained resource assignment. All original frozen non-null cases remain byte-identical.

Post-correction offline checks passed: nine VM Node asset tests and 23 focused .NET checks, with the explicitly gated live test skipped. Because the first API VM consumed one creation from the original budget, the user explicitly approved one additional two-VM retry in the same scope after this correction.

### Successful independent live retry

The approved retry passed on 2026-12-02, from 09:53:04 UTC through 10:04:01 UTC (10 minutes 56 seconds). Both backends independently created the same five-resource Windows topology in separate fresh groups, including the VM's implicit managed OS disk. The direct create output and the template-backed create output each exactly matched their own subsequent detailed VM read.

The complete public VM object and its serialized JSON then matched across backends after exactly these four reported normalizations:

- `$.id`: the independently owned VM resource-group prefix.
- `$.properties.networkProfile.networkInterfaces[0].id`: the independently owned NIC resource-group prefix.
- `$.publicIps`: independently assigned public IPv4 address.
- `$.macAddresses`: independently assigned NIC MAC address.

Private IPs matched without a differing-value normalization; the comparator still validates them against the qualified subnet. VM size, resolved image/version, OS/storage/security/network profiles, provisioning/power state, FQDN representation, all remaining returned fields and omission/null shape matched. No administrator password or nested instance view was returned. The template host sent one deployment PUT and no direct Compute/Network resource PUTs.

The live compiled template SHA-256 (compact JSON serialization) was `20a9c58f0bbf6d809fdb54082de5e561879ead5881edf10369b4711813e3b475`. The per-run JSON report, written only to the caller-supplied `AZCLIPS_VM_BICEP_LIVE_REPORT` path outside version control, retains both complete public outputs, the resource inventory, dependency edges, exact normalized paths, template hash and cleanup results. It contains no token, password or live parameter file.

Both owned groups were confirmed absent by the test and independently by Azure CLI after completion. The first attempt's scopes were also confirmed absent. The session created three VMs in total across the original attempt and explicitly approved retry; no live test resource remains.

| Exact command/check | Result |
| --- | --- |
| `node --test --test-concurrency=1 toolkit\tools\typespec-bicep\test\vm-composition.test.mjs` | 9 passed, including captured-plan compilation, explicit-null preservation and unchanged frozen assets |
| `dotnet test tests\Scenario.Tests\Scenario.Tests.csproj --no-restore --filter 'FullyQualifiedName~VmBicepCompositionTests\|FullyQualifiedName~VmBicepLiveScenarioTests\|FullyQualifiedName~VmCreateScenarioTests' --logger 'console;verbosity=minimal' --verbosity quiet` with `AZURE_TEST_MODE=Playback` and the live gate unset | 23 passed; 1 explicitly gated live test skipped |
| `dotnet test tests\Scenario.Tests\Scenario.Tests.csproj --no-restore --no-build --filter 'FullyQualifiedName=Scenario.Tests.VmBicepLiveScenarioTests.IndependentTemplateCreation_MatchesCurrentLiveCustomization' --logger 'console;verbosity=normal' --verbosity quiet` with the approved live scope variables | Retry passed: 1 live test; first attempt failed on null tags and cleaned up |
| `az group exists --subscription <authorized-subscription> --name <each-owned-group> --output tsv` | `false` for both original scopes and both retry scopes |
| `dotnet build azclips.slnx --no-restore --verbosity quiet` | Passed, zero errors; 15 unrelated existing warnings |

Reproduction requires a fresh explicit provisioning/cleanup authorization and current read-only quota/SKU checks. Set `AZCLIPS_VM_BICEP_LIVE_AUTHORIZED=1`, `AZCLIPS_VM_BICEP_LIVE_SUBSCRIPTION`, two previously absent `AZCLIPS_VM_BICEP_LIVE_API_GROUP=scenario-vm-bicep-api-<12-hex-run-id>` / `AZCLIPS_VM_BICEP_LIVE_TEMPLATE_GROUP=scenario-vm-bicep-template-<same-run-id>` values and an absolute `AZCLIPS_VM_BICEP_LIVE_REPORT` path. The harness reuses `VmCreateScenarioTests.CliArgs`, generates its password internally, obtains/refreshes ARM tokens from the current Azure CLI login through redirected process output, and never saves a live recording. Do not copy real credentials into source or fixtures.

This proves independent live Windows CLI creation and returned-object/JSON parity for the existing bounded input. It does not prove live Linux/PowerShell execution, every raw REST response field, every VM option/topology, a general no-mutation production planner, or rollback/cancellation behavior under live failure.

Product defaults, normal command registration, source/API/compiler pins, role assignments and the original Public IP pilot remain unchanged.

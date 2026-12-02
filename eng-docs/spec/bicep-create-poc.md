---
title: Bicep create POC
description: Design overview, three-target implementation walkthrough, and live evidence for template-backed Public IP and VM creation.
---

# Bicep create POC

**Evidence through:** 2026-12-02.

For an executable explanation/command/result presentation, use the
[three-target demo](../howto/bicep-create-demo.md).

## Part 1: Design in brief

### Goal

Explore three connected capabilities: generate resource schemas, generate input mappings,
and compose resource templates. Together, they support template-backed creation without
maintaining a second handwritten API definition or replacing existing command customization.

### Methodology: shared customization, generated execution backends

Generate a template-backed counterpart to API resource-create codegen from the same qualified
TypeSpec operation and API version. Keep command policy shared rather than rewrite it in Bicep.

| API-backed implementation | Template-backed counterpart |
| --- | --- |
| Generated request model and serialization | Generated typed template inputs and field bindings |
| Generated resource-create processor | Parameterized resource template plus shared deployment runtime |
| Customization calling dependency processors | Command-specific composition connecting resource building blocks |
| Response handling and enrichment | Resource readback and the same output shaping |

A template alone is not a processor: the equivalent unit includes bindings, deployment
execution, waiting, and a resource-result adapter.

```text
Command inputs -> Shared customization -> Typed resource inputs + dependency graph
                                              |                    |
                                        API processors      Templates + ARM
                                              |                    |
                                         Resource readback and output
```

Shared customization retains defaults, lookups, normalization, create/reuse decisions, and
semantic construction of nested or optional values. This includes decisions currently embedded
in request-field assignments, not just code appearing before them.
**Generate mechanical field placement; retain semantic value construction.**
The generated inputs represent the same qualified writable create intent, not necessarily
identical public parameter lists or every API request field. Preserve omitted, null, and empty
values distinctly, and keep secret inputs secure.

Customization prepares the inputs and create/reference graph without resource writes.
A command-specific recipe selects the resource building blocks and connects their references;
TypeSpec supplies field shapes, not command-specific dependency policy. Existing resources
remain references. ARM takes over provisioning and dependency ordering, not policy or final
output enrichment. Workflows requiring service-generated values may need ARM expressions or
additional phases.

This is the strategy the targets below evaluate, not a claim of a complete production planner.
The current POC composes declarations with symbolic references in one Bicep file; separately
referenced Bicep modules are a possible packaging choice, not an already demonstrated result.

### Target 1: Generate resource schemas from TypeSpec

Use Public IP to prove that an existing TypeSpec API specification can produce a Bicep
resource-type schema: the resource's fields, types, and required inputs.

**Benefit:** Reuse the API specification instead of hand-authoring and maintaining another
resource schema. A resource schema describes what is allowed; it is not yet a deployment template.

### Target 2: Generate input-to-template mappings

Use Public IP to prove that TypeSpec-based inputs can be connected to the corresponding
template fields through generated mapping information.

**Benefit:** Avoid manually maintaining those field mappings. Existing customization still
supplies defaults and command-specific decisions; the mappings carry the resulting values.

### Target 3: Compose templates for complex commands

Use VM create to prove that several resource building blocks can form one deployment,
including the VM, NIC, network, security group, and Public IP, with explicit create/reuse choices.

**Benefit:** Delegate resource creation and dependency execution to ARM while preserving
familiar command inputs and the returned VM object.

```text
Resource schemas + Input mappings -> Resource templates -> Composed deployment
     Target 1          Target 2                                  Target 3
```

### What we proved

Public IP validates targets 1 and 2, including live CLI/PowerShell creation. VM validates
target 3, including independent live API/template creations with matching command output
after narrowly defined normalization.

All three results are bounded POC evidence, not general resource or option coverage.
Normal product commands retain their existing execution path.

## Part 2: Guided implementation walkthrough

The three targets are **capabilities**, not three different resource types. Public IP proves
the first two; VM create extends them to a multi-resource workflow.

### First, distinguish the artifacts

| Artifact | Question it answers | Example |
| --- | --- | --- |
| TypeSpec API specification | What does this API accept and return? | Public IP create request fields |
| Bicep resource-type schema | What fields and types can a Bicep resource use? | `Microsoft.Network/publicIPAddresses@2026-03-01` |
| Generated binding information | Which input corresponds to which resource field? | Idle timeout input to `properties.idleTimeoutInMinutes` |
| Parameterized Bicep template | Which resources will we deploy, and where do inputs go? | A Public IP declaration or a five-resource VM graph |
| Compiled ARM template and parameter values | What do we submit to Azure? | ARM JSON plus `idleTimeoutInMinutes: { value: 4 }` |

A resource-type schema is **not** an executable deployment template. Generating one does not
automatically implement a command or discover its customization policy.

The build/test tooling follows this direction:

```text
                         +-> Canonical API inputs and source identities --+
Selected TypeSpec source |                                                |
                         +-> Upstream Bicep resource types ---------------+
                                                                          |
                                                               Verified bindings
                                                                          |
                                                            Parameterized Bicep
                                                                          |
                                                             Compiled ARM JSON
```

### Target 1: Generate the Public IP resource schema from TypeSpec

#### Step 1: Select an exact resource and API version

Start at [project-public-ip.mjs](../../toolkit/tools/typespec-bicep/project-public-ip.mjs).
It selects one resource and its create-or-update operation from a pinned TypeSpec source.
The selection must be unambiguous and use a concrete API version, not "latest."

The active Public IP experiment selects:

```text
Resource: Microsoft.Network/publicIPAddresses
API:      2026-03-01
Operation: resource-instance PUT
```

The same selected TypeSpec program supplies the canonical command/API representation and the
upstream resource-type generator. This gives both sides common source identities.

**Checkpoint:** We know exactly which API contract we are examining; catalogue presence alone
has not established compatibility.

#### Step 2: Reuse the upstream generator

The relevant ecosystem is:

| Project | Responsibility here |
| --- | --- |
| [azure-rest-api-specs](https://github.com/Azure/azure-rest-api-specs/tree/965a33b4c632fb1aaf5f2ea02e6d603e1c81baa6) | Pinned API specifications |
| [typespec-bicep in bicep-types-az](https://github.com/Azure/bicep-types-az/tree/754a33f2ddc902afe583acb6e46316afbd59bc5d/src/typespec-bicep) | Discover ARM resources and convert TypeSpec models into Bicep resource types |
| [bicep-types](https://github.com/Azure/bicep-types) | Shared resource-type representation and serialization |
| [Bicep](https://github.com/Azure/bicep) | Compile deployment source into ARM JSON |

Our [prepare.mjs](../../toolkit/tools/typespec-bicep/prepare.mjs) pins and verifies the upstream
checkout. The reviewed [integration patch](../../toolkit/tools/typespec-bicep/integration.patch)
exposes the functions and property-source correspondence needed by this experiment and applies
the documented scope correction.

We reuse upstream resource discovery and type conversion; we do not maintain a second
handwritten Public IP schema converter.

#### Step 3: Understand the output and its boundary

A readable, partial view of the resulting resource-type structure is:

```text
Microsoft.Network/publicIPAddresses@2026-03-01
  name
  location
  tags
  sku
    name
    tier
  properties
    publicIPAllocationMethod
    publicIPAddressVersion
    idleTimeoutInMinutes
    ...
```

The actual type definitions also describe field types, access flags, and requiredness.
Source correspondence records connect generated properties back to their TypeSpec origins.

The next stages audit those types against API inputs. They do not assume that every API field
is a valid writable deployment input. The Public IP pilot has a deliberately narrower eligible
input set, rejects unsupported fields, and preserves source Int32 bounds. A supplied root body
`id`, for example, is rejected rather than silently discarded.

**Target 1 result:** A source-derived resource-type schema exists and can be associated with
the official compiler. This is not a full-schema compatibility certification.

### Target 2: Generate and consume the input-to-template mappings

#### Step 4: Follow one mapping from end to end

Open [create-bindings.mjs](../../toolkit/tools/typespec-bicep/create-bindings.mjs), then the
generated [PublicIpBicepBindings.json](../../tests/Cli.Tests/Fixtures/PublicIpBicepBindings.json).

For idle timeout, the meaningful part of the generated binding is:

```json
{
  "parameter": "IdleTimeoutInMinutes",
  "wirePath": ["properties", "idleTimeoutInMinutes"],
  "bicepPath": ["properties", "idleTimeoutInMinutes"],
  "eligibility": "eligible",
  "normalizedRequired": true,
  "deploymentParameter": "idleTimeoutInMinutes"
}
```

This excerpt omits the detailed source identity and type records, not the mapping steps:

```text
Canonical input: IdleTimeoutInMinutes
  -> serialized API body: properties.idleTimeoutInMinutes
  -> Bicep resource field: properties.idleTimeoutInMinutes
  -> deployment parameter: idleTimeoutInMinutes
```

The join uses source identities **and containing paths**, not similar-looking parameter names.
For example, another nested resource can also contain an `idleTimeoutInMinutes` field without
being the same input.

**Checkpoint:** Structural correspondence is generated; eligibility and supported-command
policy remain explicit.

#### Step 5: Reuse customization before binding values

The existing
[Public IP customization](../../src/Extensions/Network/Customization/CreateOrUpdatePublicIPAddressesProcessor_Customization.cs)
still decides defaults and converts command-friendly inputs.

For a minimal supported create, relevant normalized fields are:

```json
{
  "sku": { "name": "Standard" },
  "properties": {
    "publicIPAllocationMethod": "Static",
    "publicIPAddressVersion": "IPv4",
    "idleTimeoutInMinutes": 4
  }
}
```

This is an excerpt; location is supplied separately in the same request body. The mapper did
not invent these defaults. Customization produced them before
[PublicIpBicepInputBinding.cs](../../tests/Cli.Tests/Fixtures/PublicIpBicepInputBinding.cs)
read the normalized serialized body.

It consequently binds:

```json
{
  "idleTimeoutInMinutes": { "value": 4 }
}
```

Keep these cases distinct:

| Situation | Treatment |
| --- | --- |
| Caller omits an argument, customization serializes a default | Capture and bind the resulting value |
| A field is absent from the serialized body | Do not invent a service-side default |
| A serialized value is `false`, `0`, null, or an empty collection | Preserve it where the qualified field permits it |
| A required template parameter has no value | Fail explicitly; do not deploy an unresolved placeholder |

The Public IP variants also distinguish absent tags from present empty tags. Optional SKU
tier is omitted when absent, rather than replaced with a guessed value.

#### Step 6: Generate, compile, package, and execute

[generate-template.mjs](../../toolkit/tools/typespec-bicep/generate-template.mjs) consumes the
bridge. The generated
[tags-absent template](../../tests/Cli.Tests/Fixtures/PublicIpBicepCreate.TagsAbsent.bicep)
contains this resource-derived parameter declaration:

```bicep
@minValue(-2147483648)
@maxValue(2147483647)
param idleTimeoutInMinutes resourceInput<'Microsoft.Network/publicIPAddresses@2026-03-01'>.properties.idleTimeoutInMinutes
```

The resource assigns that parameter to `properties.idleTimeoutInMinutes`. These integer bounds
preserve the source type; they do not claim every such value is accepted by the Azure service.

[compiler.mjs](../../toolkit/tools/typespec-bicep/compiler.mjs) verifies the pinned official
Bicep CLI and requires zero diagnostics. It checks resource-type association rather than
accepting a template that compiled without knowing the resource schema.
[package-template.mjs](../../toolkit/tools/typespec-bicep/package-template.mjs) packages the two
immutable ARM variants and provenance. Missing or tampered assets fail loading; the Public IP
fixture does not compile Bicep at runtime.

Only the selected
[pilot extension index](../../tests/Fixtures/PublicIpBicepPilot/ExtensionIndex.cs) changes the
create processor. The
[pilot processor](../../tests/Fixtures/PublicIpBicepPilot/PublicIpBicepCreateProcessor.cs)
then follows:

```text
Existing CLI/PowerShell binding
  -> Existing customization builds normalized body
  -> Generated bindings + validated packaged ARM variant
  -> Check target absence
  -> Submit incremental resource-group deployment and wait
  -> Require deployment success
  -> GET Public IP
  -> Return PublicIPAddress, not deployment metadata
```

Existing-target preflight is a bounded safety check, not an atomic create-only guarantee
against concurrent writers. Deployment failures do not trigger a hidden direct-API retry.

**Target 2 result:** Generated mappings can feed a real template-backed create while retaining
the existing customization defaults and resource output contract for the qualified inputs.

### Target 3: Compose the resources used by VM create

#### Step 7: Obtain normalized inputs from the existing workflow

VM create is more than a single VM PUT. It selects images and authentication/security settings,
decides which network resources to create or reuse, and passes dependency IDs between operations.
Those are customization decisions, not facts a resource schema can infer.

The [composition tests](../../tests/Scenario.Tests/Compute/VmBicepCompositionTests.cs) first run
the unchanged customization against a fake backend. It records normalized resource request
bodies without provisioning Azure resources. Qualified fake responses supply derivable IDs,
including the inline subnet ID, so later workflow steps can proceed.

```text
Existing VM arguments + unchanged customization
  -> Normalized NSG, Public IP, VNet, NIC, VM requests
  -> Per-resource source-aware bindings
  -> Standalone and composed templates
```

The normalized-body adapter in
[create-bindings.mjs](../../toolkit/tools/typespec-bicep/create-bindings.mjs) resolves each
captured path through canonical operation/model/property identities and actual upstream source
correspondence. It rejects missing, ambiguous, or read-only mappings. It does not pretend that
the handwritten VM customization's C# properties have generated TypeSpec provenance.

This fake backend is a test oracle, **not an implemented general production planner**.

#### Step 8: Generate the five standalone building blocks

[vm-composition.mjs](../../toolkit/tools/typespec-bicep/vm-composition.mjs) generates these
reviewable outputs:

| Standalone template | Important inputs |
| --- | --- |
| [Resource-vm.bicep](../../toolkit/tools/typespec-bicep/test/fixtures/vm-composition/Resource-vm.bicep) | Hardware, storage, OS, network, security, and diagnostics profiles |
| [Resource-nic.bicep](../../toolkit/tools/typespec-bicep/test/fixtures/vm-composition/Resource-nic.bicep) | IP configurations, NSG reference, networking flags |
| [Resource-vnet.bicep](../../toolkit/tools/typespec-bicep/test/fixtures/vm-composition/Resource-vnet.bicep) | Address space and inline subnets |
| [Resource-nsg.bicep](../../toolkit/tools/typespec-bicep/test/fixtures/vm-composition/Resource-nsg.bicep) | Inline security rules |
| [Resource-publicIp.bicep](../../toolkit/tools/typespec-bicep/test/fixtures/vm-composition/Resource-publicIp.bicep) | SKU and allocation method |

For example, the VM hardware profile is a whole normalized block, not a new CLI parameter:

```bicep
param vm_properties_hardwareProfile resourceInput<'Microsoft.Compute/virtualMachines@2025-11-01'>.properties.hardwareProfile
```

For the live input, its parameter value contains:

```json
{
  "vm_properties_hardwareProfile": {
    "value": { "vmSize": "Standard_D2ds_v6" }
  }
}
```

Nested profiles are generally kept together. Source-derived sensitivity makes the VM OS profile
a secure object; the templates have no credential outputs. Real live credentials remain in
memory, not committed parameter files.

These are generated build/test artifacts. A production pipeline could generate and package
qualified assets at build time; a general VM production pipeline is not delivered by this POC.

#### Step 9: Compose from shared inputs, not by pasting files

The standalone templates and the composed
[NewWindows.bicep](../../toolkit/tools/typespec-bicep/test/fixtures/vm-composition/NewWindows.bicep)
are generated from the **same normalized records and verified bindings**:

```text
                         +-> One-resource generation -> Resource-vm.bicep, etc.
Normalized records ------|
+ verified bindings      +-> Recipe + composition ---> NewWindows.bicep
```

The composer does not read and concatenate the standalone Bicep files, nor merge their compiled
ARM JSON. The files are useful independently reviewable views of the same building blocks.

For each resource, composition does the following:

| Resource | What carries through | What composition rewires |
| --- | --- | --- |
| VNet | Address space and inline subnet bodies | No dependency on another created resource |
| NSG | Normalized rule bodies and other fields | No dependency on another created resource |
| Public IP | SKU, allocation method, and other fields | No dependency on another created resource |
| NIC | IP configuration and networking settings | NSG, Public IP, and subnet IDs |
| VM | Hardware/storage/OS/security/diagnostics profiles | NIC ID inside the network profile |

#### Step 10: Replace owned dependency IDs with symbolic references

The reviewed recipe explicitly recognizes four relationships:

| Captured field | Composed Bicep value |
| --- | --- |
| VM NIC reference | `nic.id` |
| NIC NSG reference | `nsg.id` |
| NIC Public IP reference | `publicIp.id` |
| NIC subnet reference | `'${vnet.id}/subnets/${vnet_properties_subnets[0].name}'` |

For example, instead of treating the captured VM network profile as an opaque final assignment,
composition preserves the object but replaces its owned NIC reference:

```bicep
networkProfile: {
  ...vm_properties_networkProfile
  networkInterfaces: [
    {
      ...vm_properties_networkProfile.networkInterfaces[0]
      id: nic.id
    }
  ]
}
```

The NIC similarly preserves existing nested fields while replacing references. Its NSG
assignment becomes:

```bicep
networkSecurityGroup: {
  ...nic_properties_networkSecurityGroup
  id: nsg.id
}
```

The subnet uses the created VNet's ID plus the qualified inline subnet name; a subnet is not
added as a sixth top-level declaration. NSG rules also remain inline.

The resulting dependency graph is:

```text
VNet + inline subnet ---+
NSG + inline rules ----+--> NIC --> VM
Public IP -------------+
```

The recipe owns these relationships. It does not replace arbitrary strings merely because
they resemble ARM IDs. Existing resources remain references, not writable declarations.
Duplicate identities, unresolved links, and cycles fail explicitly.

#### Step 11: Exercise create-versus-reference choices

The offline cases cover:

| Case | Resources declared in the deployment |
| --- | --- |
| New Windows VM | VNet, NSG, Public IP, NIC, VM |
| New Linux VM | VNet, NSG, Public IP, NIC, VM |
| Existing NIC | VM only |
| Existing network dependencies | NIC and VM only |

The all-new Windows and Linux cases have byte-identical compiled ARM templates; their parameter
values differ. This is useful evidence that OS-specific choices can remain input policy rather
than a second template implementation.

The resource APIs deliberately follow the selected workflow:

| Purpose | API version |
| --- | --- |
| Standalone Public IP pilot | `2026-03-01` |
| VM resource | `2025-11-01` |
| VM workflow Network resources | `2025-05-01` |
| Deployment transport | `2025-04-01` |

The deployment transport version does not replace each resource's API version.

#### Step 12: Compile and check what Azure will evaluate

The official compiler turns symbolic references into ARM resource-ID expressions and
`dependsOn` entries. The POC checks the actual compiled inventory and four dependency edges,
secure OS-profile typing, and absence of template outputs.

Independent [frozen snapshots](../../toolkit/tools/typespec-bicep/test/fixtures/vm-composition-snapshots.json)
were obtained by evaluating the **compiled ARM JSON** with parameter inputs. Tests verify their
template/parameter hashes and compare non-secure resource bodies against the captured baseline.
This is not a second generator recreating its own expected output.

One deliberate limit: the independent evaluator leaves the secure OS profile as
`[parameters('vm_properties_osProfile')]`. Its binding and parameter value are checked separately;
we do not claim independently expanded secure-profile parity. The snapshot evaluator's
implementation version is unverified.

An ARM parameter expression in a compiled template is normal. A required parameter that cannot
be supplied is not: the fixture rejects missing values and disallowed nulls before submission.

#### Step 13: Deploy, wait, and return the normal VM output

The explicitly selected
[VM output fixture](../../tests/Scenario.Tests/Compute/Fixtures/VmBicepOutputFixture.cs) uses
qualified assets or an explicitly supplied captured plan. It does not activate a product backend.

```text
Template + validated parameter values
  -> One resource-group deployment PUT
  -> Existing deployment LRO polling
  -> Final deployment GET; require Succeeded
  -> Detailed VM GET and existing enrichment
  -> Return VM command object, not deployment metadata
```

Waiting reuses the shared deployment processor and `HttpRuntime.SendAsyncLRO`: it follows
Azure-AsyncOperation/Location polling as appropriate. Completion is followed by the normal
detailed resource read, including network and instance-view enrichment.

Local cancellation does not guarantee server-side cancellation. An ARM deployment is also
not transactional rollback.

Eight offline paired comparisons cover the four plans through CLI and real PowerShell
cmdlet execution. They compare complete returned VM objects and serialized JSON, with additional
deployment/final-read/enrichment failure tests. Offline equivalence is not a substitute for
independent live creation.

### Final live evidence

#### Public IP: both command surfaces

The [live scenarios](../../tests/Scenario.Tests/Network/PublicIpBicepLiveScenarioTests.cs)
passed two create/read/existing-target-rejection/delete lifecycles:

| Path | Observed result |
| --- | --- |
| CLI, minimal supported inputs | Standard/static IPv4, Regional tier, default timeout 4, allocated IP, Succeeded |
| PowerShell, explicit inputs | Regional tier, timeout 30, `purpose=bicep-pilot` tag, allocated IP, Succeeded |

The live PowerShell path uses the argument provider and synchronous scenario engine; real
cmdlet/runspace coverage is offline. Public IPs and deployment records were deleted and
independently confirmed absent. The authorized empty setup resource group was retained.

Recorded qualification: **135 focused offline checks plus two actual live lifecycles**.
The first live attempt exposed an unset deployment transport field serialized as null; a
fixture-only serializer correction was required. Normal Resources serialization was not changed.
See the [Public IP evidence](../../openspec/changes/pilot-public-ip-bicep-create/design.md#completed-authorized-live-gates).

#### VM: independent direct API versus template creation

The [live parity test](../../tests/Scenario.Tests/Compute/VmBicepLiveScenarioTests.cs) reused the
existing [VM create scenario inputs](../../tests/Scenario.Tests/Compute/VmCreateScenarioTests.cs):

- Windows Server 2022 Datacenter Azure Edition.
- `Standard_D2ds_v6`, `westus2`, administrator `azadmin`.
- New default NIC, NSG, Public IP, and VNet with `10.0.0.0/16` address space and
  `10.0.0.0/24` subnet.
- A fresh password held in memory.

The API path created its own resources and captured its actual serialized resource PUT bodies.
The isolated [live composition helper](../../toolkit/tools/typespec-bicep/vm-live-compose.mjs)
then composed and compiled those inputs. The template path deployed into a **different fresh
resource group**; it did not reuse the first VM or its dependencies.

This helper's compilation is live-test preparation, not a product runtime compiler or a
production mutation-free capture executor.

**A real failure improved the POC.** On the first attempt, API creation succeeded but ARM
rejected a required `nsg_tags` parameter whose captured value was explicitly null. The generator
had incorrectly declared a non-nullable parameter.

The fix preserves the actual value and generates a nullable resource-derived type:

```bicep
param nsg_tags resourceInput<'Microsoft.Network/networkSecurityGroups@2025-05-01'>.tags?
```

The compiled parameter has `nullable: true`. We did not silently replace null with `{}` or drop
the field. A regression checks value preservation, compiled nullability, and retained assignment.
The already qualified non-null frozen assets did not change.

After explicit authorization for another two-VM attempt, the retry passed:

| Evidence | Result |
| --- | --- |
| UTC window | 2026-12-02, 09:53:04 to 10:04:01; approximately 10 minutes 56 seconds |
| Resource creation | Each backend independently created the five-declaration Windows graph; Azure also created the implicit managed OS disk |
| Each output versus its own subsequent detailed read | Exact match |
| API versus template output | Complete public VM objects and serialized JSON matched after the explicit normalization below |
| Template-side resource mutations | One deployment PUT; no direct Compute/Network resource PUTs |
| Cleanup | Both fresh groups deleted; absence independently confirmed |

Exactly four paths had differing original values and were normalized:

```text
$.id
$.properties.networkProfile.networkInterfaces[0].id
$.publicIps
$.macAddresses
```

The comparator checks expected owned identities and validates allocated address/MAC formats;
it does not delete arbitrary differing fields. Private IPs were identical (`10.0.0.4`) and are
also checked against the qualified subnet. Every other public-model field and omission/null
shape participates in comparison. This does not claim comparison of raw REST fields that the
current VM command model does not expose.

The per-run report retains both complete public outputs, the resource inventory, dependency
edges, normalized paths, template hash, and cleanup results outside version control. The live
compiled ARM SHA-256, using compact JSON serialization, is
`20a9c58f0bbf6d809fdb54082de5e561879ead5881edf10369b4711813e3b475`.

The initial attempt's groups were also deleted. Across the two authorized attempts, three VMs
were actually created; no VM-test resource groups remain.

Latest recorded VM checks:

| Check | Result |
| --- | --- |
| Targeted composition/live-harness/current-VM .NET regressions in playback | 23 passed; actual live test skipped when its authorization gate is unset |
| VM composition Node tests | 9 passed |
| Explicitly authorized independent live retry | 1 passed |
| Solution build | Passed, zero errors; 15 unrelated existing warnings |

These are recorded implementation results, not tests rerun while writing this document.
Exact commands and evidence are in the
[VM design](../../openspec/changes/explore-vm-bicep-composition/design.md#successful-independent-live-retry).

### Conclusion and production direction

**Proven:** Source-derived resource types and mappings can feed parameterized templates;
explicit composition can preserve the tested VM resource graph; deployment followed by the
existing detailed read can preserve the tested command output. Reusing customization avoids
rewriting its decisions for these cases, but does not make arbitrary workflows automatically
100% equivalent.

**Not proven:** General resource coverage, arbitrary VM options/topologies, live Linux or live
PowerShell VM parity, least-privilege equivalence, concurrent-writer safety, performance gains,
or production rollout. No production routing switch or general planning executor was added.

Two future plan producers can coexist:

1. **Explicit shared planner:** existing policy/input builders produce normalized resource
   inputs and create/reference choices.
2. **Controlled capture/planning executor:** qualified atomic operations record their normalized
   inputs instead of mutating Azure, supplying only safe, derivable planned-resource responses.

Both must prepare a plan **without resource mutations**, expose the same ownership/dependency/
sensitivity contract, and feed the same qualified composition and output path. The current live
test's real API creation followed by capture is proof tooling, not that production design.
The options are recorded in the
[production planning discussion](../../openspec/changes/explore-vm-bicep-composition/design.md#future-production-planning-options-recorded-2026-12-02).

For the broader tooling investigation that led here, see
[Declarative create tooling research](declarative-create-tooling-research.md).

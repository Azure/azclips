## Why

The Public IP pilot demonstrates TypeSpec-derived resource-type generation and source-aware parameter-to-field bindings, including downstream single-resource deployment. The third target is to explore whether these foundations can generate and compose a multi-resource template for an operation currently implemented by customization, using VM creation as the POC.

## What Changes

- Implement a separate, isolated offline POC rather than reopen the completed Public IP change or enable a new product backend. The user approved extending this change and proceeding with implementation on 2026-12-01.
- Trace existing VM and network orchestration into resource creation, existing-resource resolution, input normalization, service lookups and final output enrichment.
- Establish an explicit TypeSpec source/API/compiler coverage matrix for VM and its selected network resources; do not assume the Public IP March version or toolchain applies to all resources.
- Generate parameterized per-resource templates and source-aware body bindings for VM, NIC, VNet with inline subnets, NSG with inline rules, and Public IP, then compose the generated declarations into one compiled ARM template.
- Distinguish structural generation from workflow policy. Schema relationships alone do not establish which dependencies to create, reuse or omit, nor command defaults, image selection or authentication policy.
- Select a bounded VM topology after inspecting coverage and existing behavior. Evaluate explicit creation/reference modes and parameter fan-out without promising arbitrary VM option support.
- Define offline compilation, evaluated-body, dependency, omission, credential-handling and existing-resource protection evidence before proposing runtime integration.
- Compare offline template resource bodies with requests captured from the unchanged VM-create customization, including creation and existing-resource-reference cases. Keep future runtime execution and any live VM tests behind separate design review and explicit scope/cost/cleanup authorization.
- The user additionally requested output parity on 2026-12-02. Add an explicitly selected test-only template execution fixture for the four captured plans, compare complete returned VM objects and serialized JSON against direct customization on CLI and PowerShell, and check that deployment/final-read/enrichment failures produce no VM output. This does not authorize a general runtime planner, product activation or live provisioning.
- Record two coexisting future production planning options: an explicit shared planner, and a controlled atomic-operation capture/planning executor that reuses existing customization. These are candidate plan producers with shared mapping/composition/output contracts, not implementations or authorization to activate a production backend.
- The user approved a bounded live extension on 2026-12-02: reuse the existing CLI VM-create live scenario's Windows Server 2022 image, `Standard_D2ds_v6` size and `westus2` location for two independent creations in fresh owned resource groups in the explicitly authorized subscription. Capture actual direct requests in memory, compose them through the existing verified bindings, deploy the generated template separately, compare complete returned outputs with explicitly reported resource-identity/IP/MAC normalization, and verify cleanup. Use a fresh in-memory password rather than the committed playback password. Bound each creation to 30 minutes; do not activate a product backend or change roles.

## Capabilities

### New Capabilities

No new product capability. This is an isolated build/test prototype with no product behavior change; `skip_specs: true` records that no normative product delta is introduced.

### Modified Capabilities

None. The completed Public IP pilot requirements and normal VM/Network/Resources command behavior remain unchanged.

## Impact

- Reference implementation: Compute VM/NIC orchestrators, their atomic processors and helpers, plus existing VM body, command-surface and network scenario tests.
- Investigation candidates: existing upstream TypeSpec-to-Bicep integration, source-aware bindings, strict official compiler verification and immutable asset packaging. Current Public IP-specific generators/readers remain single-resource until a separately reviewed extension is justified.
- Planned outputs: workflow inventory, version/coverage matrix, bounded topology and composition design, offline prototype evidence or explicit blockers, and a recommendation for the next implementation decision.
- Tooling, offline fixtures and focused tests are authorized. The separately approved live extension permits only its two bounded creations and owned cleanup. Product code/dependency changes, source-pin upgrades, a new runtime framework, persistent authentication changes and other Azure provisioning remain excluded.

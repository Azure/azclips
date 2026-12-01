## 1. Existing VM Workflow and Policy Inventory

- [x] 1.1 Trace VM/NIC orchestrators and helpers into a cited inventory of normalization, read-only lookups, resource mutation/reference and final output enrichment; record created resources and existing-resource branches.
- [x] 1.2 Identify representative existing body/command/scenario tests for network defaults/reuse, image/OS/auth/security behavior, tags, deletion options and enriched output; distinguish shared from surface-specific behavior.
- [x] 1.3 Document command-input fan-out to atomic resource inputs, including handwritten inputs without canonical identities; list the policy that cannot be inferred from TypeSpec schemas.

## 2. Resource Qualification and Bounded Prototype Review

- [x] 2.1 Build the per-resource source/API/upstream/toolchain/compiler coverage matrix for VM, NIC, VNet/subnet, NSG and Public IP candidates; report missing versions, registration, writable constraints or source correspondence without changing product pins.
- [x] 2.2 Propose one bounded VM/image/authentication scenario, explicit create/reference/omit modes, exact resource inventory and excluded options; compare inline versus child subnet declarations and single-source versus module composition.
- [x] 2.3 Record review approval for the selected topology, version/toolchain choices, source-binding adapters and isolated offline prototype boundary before writing generator/prototype code. Keep missing or incompatible coverage as an explicit blocker.

## 3. Isolated Offline Composition Experiment

- [x] 3.1 After 2.3, generate selected resource types, source-aware structural bindings and parameterized per-resource templates for all five selected resource types using upstream reuse, with a reviewed normalized-body adapter for handwritten commands; retain independent provenance for every resource.
- [x] 3.2 Compose generated declarations with explicit parameter routing, resource names and symbolic dependency edges; reject symbol/parameter collisions, cycles, dangling references and unmapped inputs rather than merging compiled JSON.
- [x] 3.3 Compile the bounded template through the pinned official compiler with zero diagnostics; record exact inventory, versions, graph and artifact/provenance evidence without any deployment.
- [x] 3.4 Compare independently evaluated non-secure resource bodies to existing normalized atomic request bodies for multi-resource creation and existing-reference cases; verify omission/collections, IDs/dependencies, ownership and secure parameter binding. The evaluator leaves secure OS profiles unresolved; independent secure-profile expansion remains explicitly unproven.
- [x] 3.5 Add only focused offline negative cases for uncovered behavior introduced by the experiment, including invalid graph/mapping and existing-reference ownership; run the smallest relevant tests and report unsupported evaluator/compiler cases explicitly.

## 4. Feasibility Verdict and Next Decision

- [x] 4.1 Publish the proven generation/composition boundary, manual policy still required, exact offline commands/results and unresolved blockers in the design; do not recreate the deleted walkthrough plan or treat compilation as live parity.
- [x] 4.2 Recommend whether and how to proceed to a separately reviewed runtime fixture, including shared-helper seams, permissions, partial-failure ownership and existing-resource/race limits. Do not implement product activation or provision VMs; live execution requires fresh explicit scope/quota/cost/cleanup authorization.

## 5. Offline Command Output Parity (approved 2026-12-02)

- [x] 5.1 Add a test-only template execution fixture for the four captured plans, using existing deployment transport and detailed VM read/enrichment; keep all product defaults and direct customization unchanged.
- [x] 5.2 Compare the complete typed VM and serialized JSON from direct and template-backed CLI/PowerShell execution, including populated service-computed network/status fields, ownership and absence of administrator passwords.
- [x] 5.3 Verify deployment, final VM read and network enrichment failures produce no VM output or direct-create fallback; pin the independent snapshot parameter inputs as well as templates.
- [x] 5.4 Run focused asset/scenario checks and the solution build; record exact results and the offline/fixed-plan/live-service boundaries.

All 17 isolated offline POC tasks are complete. Output parity extends the original scope without authorizing product activation, a production VM planning seam, or live VM certification. The original single-resource Public IP pilot remains complete and unchanged.

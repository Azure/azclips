## 1. Existing VM Workflow and Policy Inventory

- [ ] 1.1 Trace VM/NIC orchestrators and helpers into a cited inventory of normalization, read-only lookups, resource mutation/reference and final output enrichment; record created resources and existing-resource branches.
- [ ] 1.2 Identify representative existing body/command/scenario tests for network defaults/reuse, image/OS/auth/security behavior, tags, deletion options and enriched output; distinguish shared from surface-specific behavior.
- [ ] 1.3 Document command-input fan-out to atomic resource inputs, including handwritten inputs without canonical identities; list the policy that cannot be inferred from TypeSpec schemas.

## 2. Resource Qualification and Bounded Prototype Review

- [ ] 2.1 Build the per-resource source/API/upstream/toolchain/compiler coverage matrix for VM, NIC, VNet/subnet, NSG and Public IP candidates; report missing versions, registration, writable constraints or source correspondence without changing product pins.
- [ ] 2.2 Propose one bounded VM/image/authentication scenario, explicit create/reference/omit modes, exact resource inventory and excluded options; compare inline versus child subnet declarations and single-source versus module composition.
- [ ] 2.3 Record review approval for the selected topology, version/toolchain choices, source-binding adapters and isolated offline prototype boundary before writing generator/prototype code. Keep missing or incompatible coverage as an explicit blocker.

## 3. Isolated Offline Composition Experiment

- [ ] 3.1 After 2.3, generate selected resource types and source-aware structural bindings using upstream reuse, with a reviewed adapter for handwritten command normalization where needed; retain independent provenance for every resource.
- [ ] 3.2 Compose generated declarations with explicit parameter routing, resource names and symbolic dependency edges; reject symbol/parameter collisions, cycles, dangling references and unmapped inputs rather than merging compiled JSON.
- [ ] 3.3 Compile the bounded template through the pinned official compiler with zero diagnostics; record exact inventory, versions, graph and artifact/provenance evidence without any deployment.
- [ ] 3.4 Compare independently evaluated resource bodies to existing normalized atomic request bodies for a multi-resource creation case and an existing-reference case; verify omission/collections, correct IDs/dependencies, no unexpected writable resources, and secure handling of synthetic authentication inputs.
- [ ] 3.5 Add only focused offline negative cases for uncovered behavior introduced by the experiment, including invalid graph/mapping and existing-reference ownership; run the smallest relevant tests and report unsupported evaluator/compiler cases explicitly.

## 4. Feasibility Verdict and Next Decision

- [ ] 4.1 Publish the proven generation/composition boundary, manual policy still required, exact offline commands/results and unresolved blockers; update the walkthrough with actual evidence rather than treating compilation as live parity.
- [ ] 4.2 Recommend whether and how to proceed to a separately reviewed runtime fixture, including shared-helper seams, permissions, partial-failure ownership and existing-resource/race limits. Do not implement product activation or provision VMs; live execution requires fresh explicit scope/quota/cost/cleanup authorization.

This is the third POC target, not a completed VM implementation. Preparing this proposal does not complete the investigation tasks above. The original single-resource Public IP pilot remains complete and unchanged.

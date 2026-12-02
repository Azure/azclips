## Why

The three completed POC targets need a runnable presentation, not just a code walkthrough. Each step should explain its purpose, execute the actual tooling, and expose its generated result, ending with one template-backed VM creation.

## What Changes

- Add a guided demo for Public IP TypeSpec resource-schema generation, source-aware bindings and parameterized templates, followed by VM resource composition and command execution.
- Reuse existing pinned source/toolchain/compiler, generated bindings, customization, deployment transport and final resource read.
- Add a narrowly qualified demo-only planning handler that collects the existing Windows VM workflow's normalized resource inputs without sending resource mutations. Permit only qualified image metadata reads; do not claim a general production planner.
- Run the existing `vm create` command through an explicitly selected scenario host with the composed template. The final live demo creates only one VM, not an API baseline plus a template VM.
- Require explicit live scope/cost authorization, fresh owned resource-group identity, in-memory credentials, bounded waits, failure reporting and verified cleanup. The user authorized the current Azure CLI subscription, westus2, Standard_D2ds_v6, Windows Server 2022 and owned-group cleanup on 2026-12-02.
- Provide concise instructions and actual output evidence; retain normal product routing and the original POC assets/guards.

## Capabilities

### New Capabilities

None in the product. This is explicitly selected demonstration/test tooling; `skip_specs: true` applies.

### Modified Capabilities

None.

## Impact

- Existing TypeSpec/Bicep POC tools and focused scenario fixtures/tests.
- New guided demo entry point and engineering documentation.
- One separately authorized live VM and its default network resources, followed by deletion of their uniquely owned group.
- No new public command parameters, product backend, dependency upgrade, role changes, or general BYOT framework.

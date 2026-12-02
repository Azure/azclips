## Why

The demo generates Public IP independently in its first two steps and again for VM composition. This obscures the intended progression from resource schema and bindings to a reusable building block and composed deployment.

## What Changes

- Use the already qualified VM-workflow Public IP API `2025-05-01` throughout the runnable demo.
- Generate one resource schema/binding set, turn it into the standalone Public IP template, then reuse it while generating the other four VM building blocks.
- Keep all offline artifacts in one `generated\resources` directory consumed by the live-demo bridge.
- Preserve the separately qualified standalone `2026-03-01` pilot, its tests and historical evidence.
- Verify reuse, missing/altered prerequisite rejection, unchanged composed output and reset/restart offline. No additional Azure provisioning.

## Capabilities

### New Capabilities

None in the product. This is demo/build tooling and documentation (`skip_specs: true`).

### Modified Capabilities

None.

## Impact

Shared VM generator helpers, the demo launcher/stages, focused Node tests and related documentation. Normal product routing, pinned dependencies, existing standalone pilot qualification and live authorization/cleanup remain unchanged.

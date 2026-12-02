## Why

The live demo currently prints its command and response only after the scenario host has completed cleanup. It should present the actual VM-create command and response before deletion, while retaining offline-by-default behavior as requested in the user's follow-up.

## What Changes

- Preserve offline default generation and the existing explicit Live/subscription gates. Individual Schema/Mapping/Compose steps and Reset remain local.
- Print the exact demo-host VM-create arguments with the in-memory password redacted, and the actual VM response before cleanup.
- Preserve quota/SKU checks, required explicit subscription matching, unique owned groups, independent cleanup deadlines, failure reporting, and environment restoration.

## Capabilities

### New Capabilities

None in the product; demo/test tooling only (`skip_specs: true`).

### Modified Capabilities

None.

## Impact

Demo launcher, focused launcher tests, VM demonstration scenario presentation, and directly related documentation. No changes to product routing, generated bindings/templates, dependencies, or the underlying deployment/cleanup implementation. Verification will not provision another billable VM.

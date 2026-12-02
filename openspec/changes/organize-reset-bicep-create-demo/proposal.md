## Why

The POC, runnable guide, launchers and outputs currently live in separate locations. A presenter needs one demo folder and a safe way to remove generated results before repeating the presentation.

## What Changes

- Consolidate the POC, guide and two launchers under `eng-docs\bicep-create`.
- Put default demo outputs in that folder's ignored `generated` subdirectory; preserve the shared pinned toolchain and source checkout.
- Add `-Step Reset` to remove only that reserved local generated directory, with explicit rejection of other output paths and filesystem links. Reset does not call Azure or delete source/documentation.
- Update commands, imports and documentation links for the new locations.
- Verify reset safety and a full offline generate/reset/regenerate cycle. Preserve previous live evidence; do not provision another VM.

## Capabilities

### New Capabilities

None in the product. This is demo tooling and documentation; `skip_specs: true` applies.

### Modified Capabilities

None.

## Impact

The demo launchers, engineering documentation/index, a focused launcher test, and ignored local demo artifacts. Normal product commands, reusable TypeSpec/Bicep generators, live authorization and Azure cleanup behavior remain unchanged.

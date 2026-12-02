## Why

Optional JSON summaries, generation reports and synthetic parameter exports obscure the schemas, bindings and templates demonstrated by the walkthrough. Preserve their validation value without exporting unnecessary demo files.

## What Changes

- Stop exporting offline schema/mapping summaries and source/composition reports from the demo; retain readable console results.
- Validate schemas against existing frozen qualification evidence rather than the removed source report.
- Compile synthetic parameters internally in a temporary directory instead of leaving parameter files in demo outputs.
- Preserve the shared generator's default qualification exports and all frozen test fixtures.
- Preserve the required live result file, explicit live authorization, cleanup verification and offline default.

## Capabilities

### New Capabilities

None in the product; demo/tooling output cleanup (`skip_specs: true`).

### Modified Capabilities

None.

## Impact

Demo generation stages, shared VM generation helpers, focused Node tests and related documentation. Existing templates/topologies, generated schema/binding contents, standalone pilot qualification, live host and dependencies remain unchanged.

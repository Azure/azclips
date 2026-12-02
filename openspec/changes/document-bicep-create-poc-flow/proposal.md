## Why

The design document does not yet explain the current VM demo end to end. Make it the POC overview, using simple text and diagrams to distinguish the intended design from what is implemented.

## What Changes

- Retitle the existing design document as the POC overview while preserving its URL.
- Describe TypeSpec generation, offline examples, live customization capture, composition, deployment parameters, Azure CLI execution, and cleanup.
- Explain the three live artifacts and the current template-reuse and input-validation boundaries.
- Make the overview self-contained: describe POC dependencies (especially `typespec-bicep`),
  prerequisites, preparation limits, and run/reset commands without links to other guides.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

None. Documentation only; `skip_specs: true`.

## Impact

The POC overview and its implementation-walkthrough link label. The follow-up expands only the
overview and its planning artifacts. No code, generated files, deployment, or changes to the
user-edited demo guide.

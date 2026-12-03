# Proposal

## Why

Azclips needs reproducible package-size evidence on each build and attributable unsigned package-size changes on PRs. Historical storage can be added later without blocking CI collection.

## What Changes

- Measure final CLI archives, extension packages, PowerShell module packages, and component bundles without extracting untrusted archive paths.
- Publish versioned JSON inventories and Markdown build summaries for unsigned builds; signing adds a separate signed report linked to the original build.
- Compare PR packages to the exact target revision used for validation. Reuse compatible reports or measure that revision's already-published unsigned packages; report baseline unavailability when neither exists.
- Do not rebuild packages for measurement, upload to Kusto, sign PR packages, introduce credentials, or impose size regression thresholds.

## Capabilities

### New Capabilities

- `package-size-reporting`: Build-produced package measurements and exact-target unsigned PR comparisons.

### Modified Capabilities

None.

## Impact

A standalone .NET tool and tests, shared Azure Pipelines distribution/signing templates, PR baseline orchestration, and the pipeline/script agent guides. Container image download and installed-layer sizes are not represented by Docker export tar sizes and are outside this package-reporting change.

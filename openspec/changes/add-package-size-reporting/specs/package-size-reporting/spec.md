# Package Size Reporting

## Purpose

Provide attributable package-size evidence for Azclips builds and unsigned PR changes without requiring package signing or historical telemetry infrastructure.

## ADDED Requirements

### Requirement: Final package inventories
CI SHALL publish versioned JSON and readable summaries of final shipping package download bytes, expanded regular-file bytes, file counts, and component breakdowns without modifying publication candidates.

#### Scenario: Unsigned distribution
- **WHEN** a distribution build assembles its final unsigned packages
- **THEN** it publishes an unsigned package-size inventory with source identity and package hashes

#### Scenario: Archive links
- **WHEN** an archive contains symbolic or hard links
- **THEN** link entries contribute no regular-file content bytes and the report states its expansion semantics

### Requirement: Additive signed measurements
Signed builds SHALL publish a separate signed inventory linked to the original unsigned source build, retaining the unsigned inventory.

#### Scenario: Signing an earlier beta build
- **WHEN** a signing-only run consumes an unsigned build
- **THEN** its signed report identifies that original build and the signing run without rebuilding the unsigned packages

### Requirement: Exact-target unsigned PR comparison
PR validation SHALL compare unsigned package sizes to the exact target commit used for validation, reusing compatible inventories or measuring already-published unsigned distribution packages. Reporting SHALL NOT rebuild product packages.

#### Scenario: Missing inventory with retained packages
- **WHEN** no compatible unsigned inventory exists for the exact target commit
- **AND** a successful build of that commit retains its final unsigned distribution
- **THEN** CI measures those existing archives with their original build provenance and reports deltas without rebuilding packages

#### Scenario: Missing baseline
- **WHEN** neither a compatible inventory nor retained unsigned distribution is available for the exact target commit
- **THEN** CI publishes a baseline-unavailable status with current unsigned sizes, without rebuilding packages, guessing another revision, inventing deltas, or failing solely for missing history

#### Scenario: Added or removed package
- **WHEN** a package identity occurs on only one side
- **THEN** the report labels it added or removed instead of presenting a measured zero

#### Scenario: Incompatible evidence
- **WHEN** inventories differ in measurement schema or include signed measurements
- **THEN** CI refuses an unsigned PR comparison rather than silently mixing measurements

### Requirement: No telemetry upload or PR signing
Size reporting SHALL NOT upload to Kusto, sign PR packages, publish release artifacts externally, or require release-only credentials.

#### Scenario: PR size reporting
- **WHEN** PR validation produces a size report
- **THEN** results remain pipeline artifacts and build summaries and no signing or Kusto operation occurs

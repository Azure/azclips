# Tasks

## 1. Measurement and comparison

- [x] 1.1 Implement the .NET archive collector/comparer and focused archive, identity, provenance, and comparison tests; verify with targeted dotnet test.
- [x] 1.2 Document measurement definitions and tool commands in the script/pipeline guides; verify examples against the CLI.

## 2. CI integration

- [x] 2.1 Publish independent unsigned/signed JSON and Markdown artifacts from shared assembly templates; verify template wiring and no mutation of distribution roots.
- [x] 2.2 Resolve/reuse exact-target baseline evidence and build missing native unsigned baselines; verify mocked API and baseline orchestration tests.
- [x] 2.3 Publish PR comparison evidence and build summaries without signing or Kusto; verify YAML dependency and credential boundaries.

## 3. Integration validation

- [x] 3.1 Run focused .NET/Python tests, syntax/template checks, OpenSpec strict validation, and an end-to-end fixture collection/comparison; record exact results.

Initial validation passed the solution build (0 errors, 136 existing warnings), collector/orchestration tests, formatting, YAML contracts, and OpenSpec checks. The first live PR run, build 382252, subsequently failed in the additional ARM64 baseline jobs while locating/installing Python. The artifact-only revision below removes those jobs rather than repairing unnecessary rebuild infrastructure.

## 4. Artifact-only baseline revision

- [x] 4.1 Remove baseline packaging jobs and worktree/build orchestration; reuse compatible inventories or measure existing exact-target unsigned distribution artifacts with original provenance.
- [x] 4.2 Report missing baseline evidence without rebuilding packages or inventing deltas; update specs/guides and verify focused tests and pipeline wiring.

Artifact-only validation passed: `dotnet test tests/PackageSize.Tests/PackageSize.Tests.csproj -c Release --nologo` (12 tests); `python -m unittest discover -s devops/scripts/ci -p test_package_sizes.py -v` (15 tests, including actual existing-archive measurement/comparison and stale-evidence handling); Linux `python3 -m unittest discover -s devops/scripts/ci -p test_pipeline_input_safety.py -v` through WSL (21 tests); `python -m py_compile devops/scripts/ci/package_sizes.py devops/scripts/ci/test_package_sizes.py`; syntax checks for 46 YAML templates and 52 local parameter contracts, including the two-job artifact-only comparison graph; OpenSpec strict validation; `git diff --check`.

## 5. CI test prerequisites

- [x] 5.1 Run .NET-backed package-size integration tests after the pinned SDK setup, add a pipeline-order regression test, and verify focused tests and template syntax.

The ordering regression failed against the original YAML and passed after splitting package-size checks into a post-SDK step. Validation passed: 16 Python orchestration/integration tests, 12 .NET collector tests, 21 Linux pipeline safety tests, Python syntax compilation, parsed YAML prerequisite ordering, strict OpenSpec validation, and `git diff --check`. No product rebuild jobs were added.

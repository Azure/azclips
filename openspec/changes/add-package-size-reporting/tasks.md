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

Validation passed: `dotnet build azclips.slnx -c Release --nologo -v minimal` (0 errors, 136 existing warnings); `dotnet test tests/PackageSize.Tests/PackageSize.Tests.csproj -c Release --nologo` (12 tests); `python -m unittest discover -s devops/scripts/ci -p test_package_sizes.py -v` (11 tests, including real Git worktree recovery); Linux `python3 -m unittest discover -s devops/scripts/ci -p test_pipeline_input_safety.py -v` through WSL (21 tests); `dotnet format --verify-no-changes --no-restore` for both new projects; Python syntax compilation; syntax checks for 46 YAML templates and 29 local parameter contracts; OpenSpec strict validation; `git diff --check`. No live Azure Pipelines run was queued.

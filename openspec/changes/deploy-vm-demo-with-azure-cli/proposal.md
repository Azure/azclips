## Why

The live demo hides template execution behind a scenario-test runner. Make the boundary visible: export a template from current VM customization, then deploy it with ordinary Azure CLI commands.

## What Changes

- Add a standalone, mutation-blocking customization exporter with no test-runner dependency.
- Replace Step 4's scenario-test invocation with template export, `az deployment group create`, VM readback, and verified owned-group cleanup.
- Keep the default offline, existing qualification tests, explicit live authorization, and secret-free saved artifacts.

## Capabilities

### New Capabilities

None. This is demo tooling, not a new product command or export switch.

### Modified Capabilities

None. `skip_specs: true`; product routing and contracts are unchanged.

## Impact

Demo launchers/documentation, a small .NET export host referencing existing CLI/Compute projects, the shared planning guard, and focused offline tests. No additional packages or authorized live deployment are required.

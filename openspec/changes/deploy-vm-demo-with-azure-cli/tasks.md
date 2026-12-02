## 1. Standalone planning

- [x] 1.1 Share the fail-closed planning handler and expose original normalized requests.
- [x] 1.2 Add a standalone current-customization export host with in-memory auth/profile/config and no test dependencies.

## 2. Live demo execution

- [x] 2.1 Export/compile actual inputs, deploy using standard Azure CLI and memory-only parameters, and read the VM.
- [x] 2.2 Preserve ownership checks, deadlines, redaction, failure reporting, and independently verified cleanup; update the launcher.

## 3. Validation and documentation

- [x] 3.1 Cover export and success/failure/cleanup lifecycle paths offline, including secret and parameter-URI behavior.
- [x] 3.2 Update the concise demo guide and implementation note; run focused validation without provisioning.

## Validation

- `dotnet build eng-docs\bicep-create\VmTemplateExporter\VmTemplateExporter.csproj --no-restore --verbosity quiet`: passed, no warnings/errors.
- `dotnet test tests\Scenario.Tests\Scenario.Tests.csproj --no-restore --filter FullyQualifiedName~Scenario.Tests.VmBicepDemoScenarioTests --verbosity quiet`: 6 passed, 1 live test skipped. One existing xUnit1031 warning outside the changed tests.
- `node --test eng-docs\bicep-create\demo.test.mjs eng-docs\bicep-create\demo-live.test.mjs toolkit\tools\typespec-bicep\test\vm-composition.test.mjs toolkit\tools\typespec-bicep\test\template.test.mjs`: passed in the initial combined run.
- `node --test eng-docs\bicep-create\demo.test.mjs eng-docs\bicep-create\demo-live.test.mjs`: 19 passed after adding interruption and UTF-8 argument coverage.
- `node --test eng-docs\bicep-create\demo-live.test.mjs`: 9 passed after the final diagnostic-output changes.
- Installed Azure CLI `_process_parameters` probe: consumed synthetic parameters from the actual single-use loopback endpoint, without an Azure request or parameter file.
- Real standalone executable stdin/stdout -> qualified composer/compiler: passed with five resources, a secure runtime OS profile, two image-metadata GETs, and zero forwarded mutations. No Azure resource or live parameter file was created.
- `openspec validate deploy-vm-demo-with-azure-cli --strict`: passed.

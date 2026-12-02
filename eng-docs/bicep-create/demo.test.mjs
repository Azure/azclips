import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

const launcher = join(dirname(fileURLToPath(import.meta.url)), "demo.ps1");
const powershell = process.platform === "win32" ? "powershell.exe" : "pwsh";

function fixture(t) {
  const root = mkdtempSync(join(tmpdir(), "azclips-demo-reset space-"));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const demo = join(root, "eng-docs", "bicep-create");
  const source = join(root, "toolkit", "tools", "typespec-bicep", "dist", "newer-network-probe", "source");
  mkdirSync(demo, { recursive: true });
  mkdirSync(source, { recursive: true });
  copyFileSync(launcher, join(demo, "demo.ps1"));
  writeFileSync(join(demo, "bicep-create-poc.md"), "preserve documentation");
  writeFileSync(join(source, "source.txt"), "preserve pinned source");
  return { root, demo, source, generated: join(demo, "generated") };
}

function run(layout, ...args) {
  const result = spawnSync(powershell,
    ["-NoLogo", "-NoProfile", "-NonInteractive", "-File", join(layout.demo, "demo.ps1"), "-Step", "Reset", ...args],
    { cwd: layout.root, encoding: "utf8", timeout: 30_000 });
  if (result.error) throw result.error;
  return result;
}

function runMockDemo(layout, parameters = {}, options = {}) {
  const quote = (value) => `'${value.replaceAll("'", "''")}'`;
  const named = Object.entries(parameters).map(([name, value]) =>
    `${name} = ${typeof value === "boolean" ? `$${value}` : quote(value)}`).join("; ");
  const script = `
$ErrorActionPreference = 'Stop'
$case = ConvertFrom-Json ${quote(JSON.stringify(options))}
$keys = @('AZCLIPS_VM_BICEP_DEMO_AUTHORIZED', 'AZCLIPS_VM_BICEP_DEMO_GROUP', 'AZCLIPS_VM_BICEP_DEMO_REPORT',
    'AZCLIPS_VM_BICEP_DEMO_BINDINGS', 'AZCLIPS_VM_BICEP_LIVE_SUBSCRIPTION')
foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key, "original-$key") }
function global:node {
    if ([System.IO.Path]::GetFileName($args[0]) -eq 'demo-live.mjs') {
        if ($args.Count -ne 1) { throw 'Unexpected live-driver invocation.' }
        Invoke-MockLive
        return
    }
    Write-Output "STAGE: $($args[1])"
    $global:LASTEXITCODE = 0
}
function global:az {
    Write-Host "AZURE: $($args[0]) $($args[1])"
    $global:LASTEXITCODE = 0
    if ($args[0] -eq 'account') {
        if ($case.accountFailure) { $global:LASTEXITCODE = 1; return }
        return '00000000-0000-0000-0000-000000000000'
    }
    if ($args[0] -eq 'vm' -and $args[1] -eq 'list-usage') {
        $limit = if ($case.quotaFailure) { 1 } else { 10 }
        return (@(
            @{ name=@{value='cores'}; currentValue=0; limit=$limit },
            @{ name=@{value='StandardDdsv6Family'}; currentValue=0; limit=$limit }
        ) | ConvertTo-Json -Depth 5 -Compress)
    }
    if ($args[0] -eq 'vm' -and $args[1] -eq 'list-skus') {
        return '[{"name":"Standard_D2ds_v6","restrictions":[]}]'
    }
    throw 'Unexpected Azure command in offline launcher test.'
}
function global:dotnet {
    throw 'The demo launcher must not execute scenario tests.'
}
function global:Invoke-MockLive {
    if ($env:AZCLIPS_VM_BICEP_DEMO_AUTHORIZED -ne '1' -or $env:AZCLIPS_VM_BICEP_DEMO_GROUP -notmatch '^scenario-vm-bicep-demo-[a-f0-9]{12}$' -or
        $env:AZCLIPS_VM_BICEP_LIVE_SUBSCRIPTION -ne '00000000-0000-0000-0000-000000000000' -or
        $env:AZCLIPS_VM_BICEP_DEMO_BINDINGS -ne (Join-Path ${quote(layout.generated)} 'resources')) { throw 'Incorrect scoped live environment.' }
    Write-Output 'MOCK: vm create --admin-password <in-memory>'
    Write-Output 'MOCK: actual VM response'
    Write-Output 'MOCK: deleting owned VM and network'
    $status = if ($case.failedStatus) { 'Failed' } else { 'Passed' }
    $cleanup = if ($case.cleanupFailure) { 'failed' } else { 'confirmed-absent' }
    $report = @{ status=$status; cleanup=$cleanup; plannedResourceCount=5; planningForwardedMutations=0;
        deploymentCommandInvocations=1 } | ConvertTo-Json
    [System.IO.File]::WriteAllText($env:AZCLIPS_VM_BICEP_DEMO_REPORT, $report)
    $global:LASTEXITCODE = if ($case.hostFailure) { 1 } else { 0 }
}
$parameters = @{ ${named} }
try { & ${quote(join(layout.demo, "demo.ps1"))} @parameters }
finally {
    foreach ($key in $keys) {
        if ([Environment]::GetEnvironmentVariable($key) -ne "original-$key") { throw "Environment was not restored: $key" }
    }
    Write-Host 'ENVIRONMENT: restored'
}
`;
  const result = spawnSync(powershell, ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script],
    { cwd: layout.root, encoding: "utf8", timeout: 30_000 });
  if (result.error) throw result.error;
  return result;
}

test("the default runs all three stages without invoking Azure or the VM host", (t) => {
  const result = runMockDemo(fixture(t));
  assert.equal(result.status, 0, result.stderr);
  const events = ["STAGE: Schema", "STAGE: Mapping", "STAGE: Compose", "Offline demo complete"];
  for (let index = 1; index < events.length; index++)
    assert.ok(result.stdout.indexOf(events[index - 1]) >= 0 &&
      result.stdout.indexOf(events[index]) > result.stdout.indexOf(events[index - 1]), result.stdout);
  assert.match(result.stdout, /ENVIRONMENT: restored/);
  assert.doesNotMatch(result.stdout, /AZURE:|MOCK:/);
});

test("individual generation stages never invoke Azure or the VM host", (t) => {
  for (const parameters of ["Schema", "Mapping", "Compose"].map((Step) => ({ Step }))) {
    const result = runMockDemo(fixture(t), parameters);
    assert.equal(result.status, 0, result.stderr);
    assert.match(result.stdout, /STAGE:/);
    assert.doesNotMatch(result.stdout, /AZURE:|MOCK:|billable Azure VM/);
  }
});

test("only explicit live runs launch the standalone driver and report verified cleanup", (t) => {
  for (const Step of ["Create", "All"]) {
    const parameters = { Step, Live: true, SubscriptionId: "00000000-0000-0000-0000-000000000000" };
    const result = runMockDemo(fixture(t), parameters);
    assert.equal(result.status, 0, result.stderr);
    if (Step === "Create") assert.doesNotMatch(result.stdout, /STAGE:/);
    assert.match(result.stdout, /MOCK: vm create/);
    const events = ["MOCK: vm create", "MOCK: actual VM response", "MOCK: deleting owned VM", "Cleanup: confirmed-absent"];
    for (let index = 1; index < events.length; index++)
      assert.ok(result.stdout.indexOf(events[index]) > result.stdout.indexOf(events[index - 1]), result.stdout);
    assert.match(result.stdout, /Cleanup: confirmed-absent/);
  }
});

test("subscription and quota errors fail before launching the VM host", (t) => {
  for (const [parameters, options, error] of [
    [{ SubscriptionId: "not-a-guid" }, {}, /SubscriptionId GUID/],
    [{ SubscriptionId: "11111111-1111-1111-1111-111111111111" }, {}, /must match the current Azure CLI/],
    [{}, { accountFailure: true }, /must match the current Azure CLI/],
    [{}, { quotaFailure: true }, /Insufficient cores quota/],
  ]) {
    const result = runMockDemo(fixture(t), { Step: "Create", Live: true,
      SubscriptionId: "00000000-0000-0000-0000-000000000000", ...parameters }, options);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, error);
    assert.doesNotMatch(result.stdout, /MOCK:/);
  }
});

test("Create without explicit Live and subscription flags fails before cloud access", (t) => {
  for (const parameters of [{ Step: "Create" }, { Step: "Create", Live: true }]) {
    const result = runMockDemo(fixture(t), parameters);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /Create requires -Live|SubscriptionId GUID/);
    assert.doesNotMatch(result.stdout, /STAGE:|AZURE:|MOCK:/);
  }
});

test("live-driver and report failures propagate while restoring the previous environment", (t) => {
  for (const options of [{ hostFailure: true }, { failedStatus: true }, { cleanupFailure: true }]) {
    const result = runMockDemo(fixture(t), { Step: "Create", Live: true,
      SubscriptionId: "00000000-0000-0000-0000-000000000000" }, options);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /Demo command failed|did not complete successfully with verified cleanup/);
    assert.match(result.stdout, /ENVIRONMENT: restored/);
    assert.doesNotMatch(result.stdout, /Cleanup: confirmed-absent/);
  }
});

test("reset removes nested generated results only and can be repeated", (t) => {
  const layout = fixture(t);
  mkdirSync(join(layout.generated, "vm"), { recursive: true });
  writeFileSync(join(layout.generated, "vm", "NewWindows.json"), "{}");
  writeFileSync(join(layout.generated, "live-report.json"), "{}");
  const first = run(layout);
  assert.equal(first.status, 0, first.stderr);
  assert.match(first.stdout, /local generated outputs removed/);
  assert.ok(!existsSync(layout.generated));
  assert.equal(readFileSync(join(layout.demo, "bicep-create-poc.md"), "utf8"), "preserve documentation");
  assert.equal(readFileSync(join(layout.source, "source.txt"), "utf8"), "preserve pinned source");
  assert.ok(existsSync(join(layout.demo, "demo.ps1")));
  const second = run(layout);
  assert.equal(second.status, 0, second.stderr);
  assert.match(second.stdout, /already reset/);
});

test("reset rejects other output destinations and live mode without deleting outputs", (t) => {
  const layout = fixture(t);
  mkdirSync(layout.generated);
  writeFileSync(join(layout.generated, "result.json"), "{}");
  for (const output of [layout.root, layout.demo, layout.source, join(layout.root, "custom-output")]) {
    const result = run(layout, "-OutputDirectory", output);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /custom output paths are not deleted/);
  }
  const result = run(layout, "-Live");
  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /Reset is local-only/);
  assert.ok(existsSync(join(layout.generated, "result.json")));
  assert.ok(existsSync(join(layout.source, "source.txt")));
});

for (const nested of [false, true]) {
  test(`reset rejects a ${nested ? "nested" : "root"} filesystem link and preserves its target`, (t) => {
    const layout = fixture(t);
    if (nested) mkdirSync(layout.generated);
    symlinkSync(layout.source, nested ? join(layout.generated, "outside") : layout.generated, "junction");
    const result = run(layout);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /Reset refuses filesystem links/);
    assert.equal(readFileSync(join(layout.source, "source.txt"), "utf8"), "preserve pinned source");
    assert.ok(existsSync(layout.generated));
  });
}

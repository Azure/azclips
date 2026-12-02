[CmdletBinding()]
param(
    [ValidateSet('All', 'Schema', 'Mapping', 'Compose', 'Create', 'Reset')]
    [string] $Step = 'All',
    [string] $OutputDirectory,
    [string] $ToolchainRoot,
    [string] $SourceCheckout,
    [switch] $Live,
    [string] $SubscriptionId
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$generated = Join-Path $PSScriptRoot 'generated'
if (-not $OutputDirectory) { $OutputDirectory = $generated }
if (-not $ToolchainRoot) { $ToolchainRoot = Join-Path $repo 'toolkit\tools\typespec-bicep\dist\newer-network-probe' }
if (-not $SourceCheckout) { $SourceCheckout = Join-Path $ToolchainRoot 'source' }
$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)

if ($Step -eq 'Reset') {
    if ($Live) { throw 'Reset is local-only; do not specify -Live.' }
    if (-not [StringComparer]::OrdinalIgnoreCase.Equals($OutputDirectory.TrimEnd('\'), $generated)) {
        throw 'Reset only removes this demo folder''s generated directory; custom output paths are not deleted.'
    }
    $entry = Get-ChildItem -LiteralPath $PSScriptRoot -Force | Where-Object { $_.Name -ieq 'generated' }
    if (-not $entry) {
        Write-Host 'RESULT: already reset (no generated directory).'
        return
    }
    if (-not $entry.PSIsContainer) { throw 'Reset requires generated to be a directory.' }
    $pending = [System.Collections.Generic.Stack[string]]::new()
    $pending.Push($entry.FullName)
    while ($pending.Count -gt 0) {
        $item = Get-Item -LiteralPath $pending.Pop() -Force
        if ($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
            throw 'Reset refuses filesystem links in the generated directory.'
        }
        if ($item.PSIsContainer) {
            foreach ($child in Get-ChildItem -LiteralPath $item.FullName -Force) {
                $pending.Push($child.FullName)
            }
        }
    }
    $target = (Resolve-Path -LiteralPath $entry.FullName).ProviderPath
    Remove-Item -LiteralPath $target -Recurse -Force
    Write-Host 'RESULT: local generated outputs removed. Run demo.ps1 to restart.'
    return
}

function Invoke-DemoCommand {
    param([string] $Executable, [string[]] $Arguments)
    Write-Host "`nCOMMAND: $Executable $($Arguments -join ' ')" -ForegroundColor Cyan
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Demo command failed with exit code ${LASTEXITCODE}: $Executable" }
}

$descriptions = @{
    Schema = 'Target 1: Generate the Public IP resource-type schema from pinned TypeSpec source.'
    Mapping = 'Target 2: Generate parameterized Public IP templates from source-aware bindings and compile both variants.'
    Compose = 'Target 3: Generate five resource building blocks, compose the VM graph, and compile its ARM template.'
}
$steps = if ($Step -eq 'All') { @('Schema', 'Mapping', 'Compose') } elseif ($Step -ne 'Create') { @($Step) } else { @() }
foreach ($current in $steps) {
    Write-Host "`n$($descriptions[$current])" -ForegroundColor Green
    Invoke-DemoCommand node @((Join-Path $PSScriptRoot 'demo.mjs'), $current, $ToolchainRoot, $SourceCheckout, $OutputDirectory)
}

if ($Step -eq 'Create' -or ($Step -eq 'All' -and $Live)) {
    if (-not $Live) { throw 'Create requires -Live and fresh explicit provisioning/cost/cleanup authorization.' }
    $parsedSubscription = [guid]::Empty
    if (-not [guid]::TryParse($SubscriptionId, [ref]$parsedSubscription)) { throw 'Supply the explicitly authorized -SubscriptionId GUID.' }
    $account = & az account show --query id --output tsv
    if ($LASTEXITCODE -ne 0 -or $account.Trim() -ne $SubscriptionId) { throw 'The authorized subscription must match the current Azure CLI subscription.' }
    Write-Host "`nRead-only preflight: current quota and SKU availability; no account or role changes." -ForegroundColor Green
    $usageJson = Invoke-DemoCommand az @('vm', 'list-usage', '--subscription', $SubscriptionId, '--location', 'westus2', '--output', 'json')
    $quotas = @(($usageJson -join "`n" | ConvertFrom-Json) | Where-Object { $_.name.value -ieq 'cores' -or $_.name.value -ieq 'StandardDdsv6Family' })
    if ($quotas.Count -ne 2) { throw 'Both regional and Ddsv6 family quota must be available for validation.' }
    foreach ($quota in $quotas) {
        if ($quota.limit - $quota.currentValue -lt 2) { throw "Insufficient $($quota.name.value) quota for one two-core VM." }
    }
    $quotas | Select-Object @{n='Quota';e={$_.name.value}}, currentValue, limit | Format-Table | Out-Host
    $skuJson = Invoke-DemoCommand az @('vm', 'list-skus', '--subscription', $SubscriptionId, '--location', 'westus2',
        '--resource-type', 'virtualMachines', '--size', 'Standard_D2ds_v6', '--all',
        '--query', "[?name=='Standard_D2ds_v6'].{name:name,restrictions:restrictions}", '--output', 'json')
    $skus = @(($skuJson -join "`n" | ConvertFrom-Json))
    if ($skus.Count -ne 1 -or @($skus[0].restrictions | Where-Object { $_.type -ne 'Zone' }).Count -ne 0) {
        throw 'The demo SKU has an unqualified nonzonal restriction or is unavailable.'
    }
    $skus | ConvertTo-Json -Depth 10 | Write-Host
    $run = [guid]::NewGuid().ToString('N').Substring(0, 12)
    $group = "scenario-vm-bicep-demo-$run"
    [System.IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
    $report = Join-Path $OutputDirectory "live-$run.json"
    $values = @{
        AZCLIPS_VM_BICEP_DEMO_AUTHORIZED = '1'
        AZCLIPS_VM_BICEP_DEMO_GROUP = $group
        AZCLIPS_VM_BICEP_DEMO_REPORT = $report
        AZCLIPS_VM_BICEP_DEMO_BINDINGS = (Join-Path $OutputDirectory 'vm')
        AZCLIPS_VM_BICEP_LIVE_SUBSCRIPTION = $SubscriptionId
    }
    $original = @{}
    foreach ($key in $values.Keys) {
        $original[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $values[$key])
    }
    try {
        Write-Host "`nFinal step: plan without resource writes, execute template-backed vm create, show the VM, then verify owned-group cleanup." -ForegroundColor Green
        Invoke-DemoCommand dotnet @('test', (Join-Path $repo 'tests\Scenario.Tests\Scenario.Tests.csproj'),
            '--no-restore', '--filter', 'FullyQualifiedName=Scenario.Tests.VmBicepDemoScenarioTests.TemplateOnlyDemo_CreatesOneVm',
            '--logger', 'console;verbosity=minimal', '--verbosity', 'quiet')
        $result = Get-Content -Raw -LiteralPath $report | ConvertFrom-Json
        Write-Host "`nAzClips command executed inside the explicitly selected demo host:"
        Write-Host ($result.command -join ' ')
        Write-Host "`nRESULT: actual VM command output" -ForegroundColor Green
        $result.vm | ConvertTo-Json -Depth 40
        Write-Host "`nPlanning: $($result.plannedResourceCount) resources; $($result.planningForwardedMutations) forwarded resource mutations."
        Write-Host "Deployment PUTs: $($result.deploymentPuts); direct resource PUTs: $($result.directResourcePuts)."
        Write-Host "Cleanup: $($result.cleanup). Report: $report"
    }
    finally {
        foreach ($key in $original.Keys) { [Environment]::SetEnvironmentVariable($key, $original[$key]) }
    }
} elseif ($Step -eq 'All') {
    Write-Host "`nOffline demo complete. The separate Create -Live step incurs Azure charges and requires fresh authorization."
}

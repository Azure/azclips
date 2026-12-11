<#
.SYNOPSIS
Discovers the latest stable PowerShell release for each configured release line and records direct download links.

.DESCRIPTION
Reads the PowerShell release lines from ps_validation_matrix.json, finds the newest stable patch for each line
on GitHub, and builds a JSON map of direct archive URLs and SHA256 checksums per platform. The map is written to
-OutputPath and, with -UpdateVariableGroup, stored in the Azure DevOps variable group (pipeline library) that PS
validation jobs read, so validation installs a pinned, known release instead of resolving one on every job.
Validation jobs fall back to live discovery when the variable is unset or has no entry for a line.

The variable value has this shape:
  { "7.6": { "version": "7.6.11", "assets": { "linux-musl-x64": { "url": "...", "sha256": "..." } } } }

Updating the group uses SYSTEM_ACCESSTOKEN, SYSTEM_COLLECTIONURI and SYSTEM_TEAMPROJECT; the build service identity
needs the Administrator role on the variable group.
#>
[CmdletBinding()]
param(
    [string]$MatrixPath = (Join-Path $PSScriptRoot 'ps_validation_matrix.json'),
    [string]$OutputPath,
    [switch]$UpdateVariableGroup,
    [string]$VariableGroupName = 'azclips-powershell-release',
    [string]$VariableName = 'PowerShellReleases'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$platforms = @(
    @{ Key = 'linux-musl-x64'; Name = 'powershell-{0}-linux-musl-x64.tar.gz' }
    @{ Key = 'linux-x64'; Name = 'powershell-{0}-linux-x64.tar.gz' }
    @{ Key = 'linux-arm64'; Name = 'powershell-{0}-linux-arm64.tar.gz' }
    @{ Key = 'osx-x64'; Name = 'powershell-{0}-osx-x64.tar.gz' }
    @{ Key = 'osx-arm64'; Name = 'powershell-{0}-osx-arm64.tar.gz' }
    @{ Key = 'win-x64'; Name = 'PowerShell-{0}-win-x64.zip' }
    @{ Key = 'win-arm64'; Name = 'PowerShell-{0}-win-arm64.zip' }
)

function Invoke-Download {
    param([string]$Uri, [hashtable]$Headers = @{})

    for ($attempt = 1; $attempt -le 5; $attempt++) {
        try { return Invoke-WebRequest -Uri $Uri -Headers $Headers -UseBasicParsing -TimeoutSec 120 }
        catch {
            if ($attempt -eq 5) { throw }
            Write-Warning "Retrying ($attempt/5): $Uri"
            Start-Sleep -Seconds (2 * $attempt)
        }
    }
}

# Published manifests can be UTF-16LE or UTF-8, with a BOM and CRLF.
function ConvertFrom-HashManifest {
    param([byte[]]$Bytes)

    $text = if ($Bytes.Length -ge 2 -and $Bytes[0] -eq 0xFF -and $Bytes[1] -eq 0xFE) {
        [System.Text.Encoding]::Unicode.GetString($Bytes)
    }
    else { [System.Text.Encoding]::UTF8.GetString($Bytes) }

    $hashes = @{}
    foreach ($line in ($text.TrimStart([char]0xFEFF) -split "`r?`n")) {
        if ($line -match '^([0-9A-Fa-f]{64})\s+\*?(\S+)\s*$') { $hashes[$Matches[2]] = $Matches[1].ToLowerInvariant() }
    }
    return $hashes
}

$matrix = Get-Content -LiteralPath $MatrixPath -Raw | ConvertFrom-Json
$lines = @($matrix.powershell.versions | ForEach-Object { [string]$_.version })
if ($lines.Count -eq 0) { throw "No PowerShell versions are configured in $MatrixPath." }

$headers = @{ Accept = 'application/vnd.github+json' }
if ($env:GITHUB_TOKEN) { $headers.Authorization = "Bearer $env:GITHUB_TOKEN" }

$releases = (Invoke-Download -Uri 'https://api.github.com/repos/PowerShell/PowerShell/releases?per_page=100' -Headers $headers).Content |
    ConvertFrom-Json

$result = [ordered]@{}
foreach ($line in $lines) {
    $stable = @($releases | Where-Object {
            -not $_.draft -and -not $_.prerelease -and $_.tag_name -match "^v$([regex]::Escape($line))\.[0-9]+$"
        } | ForEach-Object { [version]$_.tag_name.Substring(1) } | Sort-Object -Descending)
    if ($stable.Count -eq 0) { throw "No stable PowerShell release was found for line $line." }

    $version = $stable[0].ToString()
    $releaseUrl = "https://github.com/PowerShell/PowerShell/releases/download/v$version"
    $hashes = ConvertFrom-HashManifest -Bytes (Invoke-Download -Uri "$releaseUrl/hashes.sha256").RawContentStream.ToArray()

    $assets = [ordered]@{}
    foreach ($platform in $platforms) {
        $name = $platform.Name -f $version
        if ($hashes.ContainsKey($name)) {
            $assets[$platform.Key] = [ordered]@{ url = "$releaseUrl/$name"; sha256 = $hashes[$name] }
        }
    }

    foreach ($required in 'linux-musl-x64', 'linux-x64', 'osx-arm64', 'win-x64') {
        if (-not $assets.Contains($required)) { throw "PowerShell $version has no $required archive in hashes.sha256." }
    }

    Write-Host "PowerShell $line -> $version ($($assets.Count) archives)"
    $result[$line] = [ordered]@{ version = $version; assets = $assets }
}

$json = $result | ConvertTo-Json -Depth 6 -Compress
if ($OutputPath) { Set-Content -LiteralPath $OutputPath -Value $json -Encoding utf8NoBOM }
else { Write-Output $json }

if ($UpdateVariableGroup) {
    foreach ($name in 'SYSTEM_ACCESSTOKEN', 'SYSTEM_COLLECTIONURI', 'SYSTEM_TEAMPROJECT') {
        if (-not (Get-Item -Path "Env:$name" -ErrorAction SilentlyContinue)) { throw "$name is required to update the variable group." }
    }

    $collection = $env:SYSTEM_COLLECTIONURI.TrimEnd('/')
    $project = [uri]::EscapeDataString($env:SYSTEM_TEAMPROJECT)
    $apiHeaders = @{ Authorization = "Bearer $env:SYSTEM_ACCESSTOKEN" }
    $groupsUri = "$collection/$project/_apis/distributedtask/variablegroups"

    $found = @((Invoke-RestMethod -Uri "${groupsUri}?groupName=$([uri]::EscapeDataString($VariableGroupName))&api-version=7.1" -Headers $apiHeaders).value)
    if ($found.Count -ne 1) { throw "Expected exactly one variable group named '$VariableGroupName', found $($found.Count)." }

    $group = $found[0]
    $current = if ($group.variables.PSObject.Properties[$VariableName]) { $group.variables.$VariableName.value } else { $null }
    if ($current -eq $json) {
        Write-Host "Variable group '$VariableGroupName' is already up to date."
        return
    }

    $body = [ordered]@{
        id = $group.id
        name = $group.name
        type = $group.type
        variables = [ordered]@{ $VariableName = [ordered]@{ value = $json; isSecret = $false } }
        variableGroupProjectReferences = $group.variableGroupProjectReferences
    } | ConvertTo-Json -Depth 8
    Invoke-RestMethod -Method Put -Uri "$groupsUri/$($group.id)?api-version=7.1" -Headers $apiHeaders -ContentType 'application/json' -Body $body | Out-Null
    Write-Host "Updated variable group '$VariableGroupName' ($VariableName)."
}

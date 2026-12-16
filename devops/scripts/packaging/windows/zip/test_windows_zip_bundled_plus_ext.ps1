param(
    [string]$OutRoot = (Join-Path $PSScriptRoot '../../../../out/windows'),
    [string]$CommonOutRoot = (Join-Path $PSScriptRoot '../../../../out/common'),
    [string]$Rid = 'win-x64',
    [string]$CliZipPath = '',
    [string]$SimRoot = ''
)

$ErrorActionPreference = 'Stop'

if (-not $IsWindows) {
    throw "Windows runtime validation requires a Windows host. Detected: $([System.Runtime.InteropServices.RuntimeInformation]::OSDescription)."
}

$hostArchitecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
$expectedHostArchitecture = switch ($Rid) {
    'win-x64' { 'x64' }
    'win-arm64' { 'arm64' }
    default { throw "Unsupported RID '$Rid'. Expected 'win-x64' or 'win-arm64'." }
}
if ($hostArchitecture -ne $expectedHostArchitecture) {
    throw "Runtime validation for $Rid requires a matching host architecture. Detected: $hostArchitecture."
}

$OutRoot = [System.IO.Path]::GetFullPath($OutRoot)
$CommonOutRoot = [System.IO.Path]::GetFullPath($CommonOutRoot)

$packagingRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $packagingRoot '../../..'))
$installerPath = Join-Path $repoRoot 'install/azcli-install.ps1'
$uninstallerPath = Join-Path $repoRoot 'install/azcli-uninstall.ps1'

function Assert-InstallFailure {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Description,

        [Parameter(Mandatory = $true)]
        [string]$ExpectedPattern,

        [Parameter(Mandatory = $true)]
        [hashtable]$Arguments
    )

    try {
        & $installerPath @Arguments *> $null
        throw "FAIL: $Description unexpectedly succeeded."
    }
    catch {
        if ($_.Exception.Message -like 'FAIL:*unexpectedly succeeded.*') {
            throw
        }
        $exceptionMessages = @()
        $currentException = $_.Exception
        while ($null -ne $currentException) {
            $exceptionMessages += $currentException.Message
            $currentException = $currentException.InnerException
        }
        $failureText = (@($_ | Out-String) + $exceptionMessages) -join [Environment]::NewLine
        if ($failureText -notmatch $ExpectedPattern) {
            throw "FAIL: $Description did not report the expected error. Actual error: $failureText"
        }
        Write-Host "  PASS: $Description was rejected"
    }
}

function Assert-UninstallFailure {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Description,

        [Parameter(Mandatory = $true)]
        [string]$ExpectedPattern
    )

    try {
        & $uninstallerPath *> $null
        throw "FAIL: $Description unexpectedly succeeded."
    }
    catch {
        if ($_.Exception.Message -like 'FAIL:*unexpectedly succeeded.*') {
            throw
        }
        $failureText = $_ | Out-String
        if ($failureText -notmatch $ExpectedPattern) {
            throw "FAIL: $Description did not report the expected error. Actual error: $failureText"
        }
        Write-Host "  PASS: $Description was rejected"
    }
}

function Assert-PublicInstallerDownload {
        $fixture = @{ Scenario = 'valid'; DownloadRoot = $null; Downloaded = $false }
        & {
            function Invoke-RestMethod {
                [CmdletBinding()]
                param([string]$Uri)
                if ($Uri -notlike 'https://api.github.com/repos/*/releases/latest') {
                    throw "Unexpected metadata URL: $Uri"
                }
                if ($fixture.Scenario -eq 'metadata-failure') { throw 'Fixture HTTP 403 rate limit' }
                $asset = @{ name = $archiveName; browser_download_url = 'https://example.invalid/pipeline-archive' }
                $assets = @($asset, @{ name = "unrelated-$archiveName"; browser_download_url = 'https://example.invalid/wrong-asset' })
                if ($fixture.Scenario -eq 'missing') { $assets = @() }
                if ($fixture.Scenario -eq 'duplicate') { $assets = @($asset, $asset) }
                $tag = if ($fixture.Scenario -eq 'malformed') { '' } else { 'v-fixture.timestamp' }
                @{ tag_name = $tag; assets = $assets }
            }
            function Invoke-WebRequest {
                [CmdletBinding()]
                param([string]$Uri, [string]$OutFile)
                if ($Uri -ne 'https://example.invalid/pipeline-archive') { throw "Wrong asset selected: $Uri" }
                $fixture.DownloadRoot = Split-Path $OutFile
                if ($fixture.Scenario -eq 'download-failure') { throw 'Fixture HTTP 503 download failure' }
                Copy-Item -LiteralPath $CliZipPath -Destination $OutFile
                $fixture.Downloaded = $true
            }

            $before = (Get-FileHash -LiteralPath (Join-Path $installRoot 'az.exe')).Hash
            foreach ($scenario in 'missing', 'duplicate', 'malformed', 'metadata-failure', 'download-failure') {
                $fixture.Scenario = $scenario
                $expected = switch ($scenario) {
                    'missing' { 'Expected exactly one' }
                    'duplicate' { 'Expected exactly one' }
                    'malformed' { 'valid tag_name' }
                    'metadata-failure' { 'Fixture HTTP 403' }
                    'download-failure' { 'Fixture HTTP 503' }
                }
                Assert-InstallFailure -Description "download $scenario" -ExpectedPattern $expected -Arguments @{ Package = $packageProfile }
                if ((Get-FileHash -LiteralPath (Join-Path $installRoot 'az.exe')).Hash -ne $before) {
                    throw "FAIL: $scenario changed the existing installation."
                }
                if ($fixture.DownloadRoot -and (Test-Path -LiteralPath $fixture.DownloadRoot)) {
                    throw "FAIL: $scenario left temporary download files."
                }
            }

            $originalPackage = $env:AZCLI_PACKAGE
            try {
                $env:AZCLI_PACKAGE = $packageProfile
                $fixture.Scenario = 'valid'
                $beforePath = $env:PATH
                $ErrorActionPreference = 'Continue'
                Get-Content -Raw $installerPath | Invoke-Expression
                if ($ErrorActionPreference -ne 'Continue' -or $env:PATH -ne $beforePath -or
                    (Get-Command Remove-DirectoryWithRetry -ErrorAction SilentlyContinue) -or
                    (Get-Variable Repo -Scope Local -ErrorAction SilentlyContinue)) {
                    throw 'FAIL: Piped installation leaked state into the caller.'
                }
                $ErrorActionPreference = 'Stop'
                if (-not $fixture.Downloaded -or (Test-Path -LiteralPath $fixture.DownloadRoot)) {
                    throw 'FAIL: Public installation did not download and clean up the pipeline archive.'
                }
            }
            finally {
                $env:AZCLI_PACKAGE = $originalPackage
            }
        }
        Write-Host 'PASS: Download selection, failure handling, and piped installation using the pipeline archive.'
}

function Get-ArtifactConfigValue {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Name,

        [Parameter(Mandatory = $true)]
        [string]$DefaultValue
    )

    $configPath = $env:ARTIFACT_NAMING_CONFIG
    if ([string]::IsNullOrWhiteSpace($configPath)) {
        $configPath = Join-Path $packagingRoot 'config/artifact_naming.config'
    }

    if (Test-Path -Path $configPath -PathType Leaf) {
        foreach ($line in Get-Content -Path $configPath) {
            $trimmed = $line.Trim()
            if ([string]::IsNullOrWhiteSpace($trimmed) -or $trimmed.StartsWith('#')) {
                continue
            }

            $parts = $trimmed.Split('=', 2)
            if ($parts.Count -eq 2 -and $parts[0].Trim() -eq $Name) {
                return $parts[1].Trim()
            }
        }
    }

    return $DefaultValue
}

$packageProfile = $env:PACKAGE_PROFILE
if ([string]::IsNullOrWhiteSpace($packageProfile)) {
    $packageProfile = 'lean'
}
$packageProfile = $packageProfile.ToLowerInvariant()

if ($packageProfile -eq 'full') {
    $artifactStem = $env:CLI_ARCHIVE_STEM
    if ([string]::IsNullOrWhiteSpace($artifactStem)) {
        $artifactStem = Get-ArtifactConfigValue -Name 'cli_archive_stem' -DefaultValue 'azcli'
    }
}
elseif ($packageProfile -eq 'lean') {
    $artifactStem = $env:CLI_LEAN_ARCHIVE_STEM
    if ([string]::IsNullOrWhiteSpace($artifactStem)) {
        $artifactStem = Get-ArtifactConfigValue -Name 'cli_lean_archive_stem' -DefaultValue 'azcli-lean'
    }
}
else {
    throw "Unsupported PACKAGE_PROFILE '$packageProfile'. Expected 'lean' or 'full'."
}

if ([string]::IsNullOrWhiteSpace($SimRoot)) {
    $SimRoot = Join-Path $PSScriptRoot '../../../../sim/win-zip-bundled-plus-ext'
}
$SimRoot = [System.IO.Path]::GetFullPath($SimRoot)

if ([string]::IsNullOrWhiteSpace($CliZipPath)) {
    $artifactVersion = $env:ARTIFACT_VERSION
    $artifactVersionSuffix = [System.Environment]::GetEnvironmentVariable('ARTIFACT_VERSION_SUFFIX')
    if ($null -eq $artifactVersionSuffix) {
        $artifactVersionSuffix = Get-ArtifactConfigValue -Name 'artifact_version_suffix' -DefaultValue 'preview'
    }
    $assetArchitecture = $Rid
    if ($Rid -eq 'win-x64') {
        $assetArchitecture = Get-ArtifactConfigValue -Name 'windows_x64_label' -DefaultValue 'win-x64'
    }
    elseif ($Rid -eq 'win-arm64') {
        $assetArchitecture = Get-ArtifactConfigValue -Name 'windows_arm64_label' -DefaultValue 'win-arm64'
    }

    if (-not [string]::IsNullOrWhiteSpace($artifactVersion)) {
        $artifactVersionSegment = $artifactVersion
        if (-not [string]::IsNullOrWhiteSpace($artifactVersionSuffix) -and -not $artifactVersionSegment.EndsWith("-$artifactVersionSuffix", [System.StringComparison]::OrdinalIgnoreCase)) {
            $artifactVersionSegment = "$artifactVersionSegment-$artifactVersionSuffix"
        }

        $CliZipPath = Join-Path $OutRoot "Release/zip/$artifactStem-$artifactVersionSegment-$assetArchitecture.zip"
    }
    else {
        $CliZipPath = Join-Path $OutRoot "Release/zip/$artifactStem-$assetArchitecture.zip"
    }
}
else {
    $CliZipPath = [System.IO.Path]::GetFullPath($CliZipPath)
}
$ExtPackDir = Join-Path $CommonOutRoot 'extensions-pack'

if (-not (Test-Path -Path $CliZipPath -PathType Leaf)) {
    throw "Windows CLI zip not found at $CliZipPath. Run ./devops/scripts/packaging/common/build_common.sh, then ./devops/scripts/packaging/windows/zip/build_win_zip.ps1."
}

if (-not (Test-Path -Path $ExtPackDir -PathType Container)) {
    throw "Extension package directory not found at $ExtPackDir. Run ./devops/scripts/packaging/common/build_common.sh first."
}

Write-Host '============================================'
Write-Host ' Windows: Bundled CLI + Optional Extensions '
Write-Host '        (PowerShell-based validation)       '
Write-Host '============================================'

if (Test-Path $SimRoot) {
    Remove-Item -Path $SimRoot -Recurse -Force
}

$installRoot = Join-Path $SimRoot 'install'
$homeRoot = Join-Path $SimRoot 'home'
$invalidArchivesRoot = Join-Path $SimRoot 'invalid-archives'
$classicBinRoot = Join-Path $SimRoot 'classic-bin'
$null = New-Item -Path $installRoot, $homeRoot, $invalidArchivesRoot, $classicBinRoot -ItemType Directory -Force

$env:USERPROFILE = $homeRoot
$env:AZCLIPS_HOME = Join-Path $homeRoot '.azclips'
$env:AZCLI_INSTALL_ROOT = $installRoot

$archiveName = Split-Path -Leaf $CliZipPath
$archiveVersionAndRid = $archiveName.Substring($artifactStem.Length + 1)
$fullStem = Get-ArtifactConfigValue -Name 'cli_archive_stem' -DefaultValue 'azcli'
$leanStem = Get-ArtifactConfigValue -Name 'cli_lean_archive_stem' -DefaultValue 'azcli-lean'
$currentAssetRid = if ($Rid -eq 'win-x64') {
    Get-ArtifactConfigValue -Name 'windows_x64_label' -DefaultValue 'win-x64'
}
else {
    Get-ArtifactConfigValue -Name 'windows_arm64_label' -DefaultValue 'win-arm64'
}
$wrongProfileName = if ($packageProfile -eq 'lean') {
    "$fullStem-$archiveVersionAndRid"
}
else {
    "$leanStem-$archiveVersionAndRid"
}
$oppositeAssetRid = if ($Rid -eq 'win-x64') {
    Get-ArtifactConfigValue -Name 'windows_arm64_label' -DefaultValue 'win-arm64'
}
else {
    Get-ArtifactConfigValue -Name 'windows_x64_label' -DefaultValue 'win-x64'
}
$wrongRidName = $archiveName -replace "-$([regex]::Escape($currentAssetRid))\.zip$", "-$oppositeAssetRid.zip"
    $wrongProfilePath = Join-Path $invalidArchivesRoot $wrongProfileName
    $wrongRidPath = Join-Path $invalidArchivesRoot $wrongRidName
    $corruptArchivePath = Join-Path $invalidArchivesRoot $archiveName
    Copy-Item -Path $CliZipPath -Destination $wrongProfilePath
    Copy-Item -Path $CliZipPath -Destination $wrongRidPath
    Set-Content -Path $corruptArchivePath -Value 'not a zip archive'

    Write-Host '[1/17] Reject invalid local archives'
    Assert-InstallFailure -Description 'empty archive path' -ExpectedPattern 'ArchivePath requires a path' -Arguments @{
        Package = $packageProfile
        ArchivePath = ''
    }
    Assert-InstallFailure -Description 'missing archive' -ExpectedPattern 'Archive was not found' -Arguments @{
        Package = $packageProfile
        ArchivePath = (Join-Path $invalidArchivesRoot "missing-$archiveName")
    }
    Assert-InstallFailure -Description 'wrong package profile' -ExpectedPattern "is not a $packageProfile CLI package" -Arguments @{
        Package = $packageProfile
        ArchivePath = $wrongProfilePath
    }
    Assert-InstallFailure -Description 'wrong runtime identifier' -ExpectedPattern 'does not match platform' -Arguments @{
        Package = $packageProfile
        ArchivePath = $wrongRidPath
    }
    $originalInstallRoot = $env:AZCLI_INSTALL_ROOT
    try {
        $homeSentinel = Join-Path $homeRoot 'sentinel'
        Set-Content -Path $homeSentinel -Value 'home sentinel'
        $env:AZCLI_INSTALL_ROOT = $homeRoot
        Assert-InstallFailure -Description 'unsafe install root' -ExpectedPattern 'Refusing to use unsafe install root' -Arguments @{
            Package = $packageProfile
            ArchivePath = $CliZipPath
        }
        if ((Get-Content -Path $homeSentinel -Raw).Trim() -ne 'home sentinel') {
            throw 'FAIL: rejected unsafe install root was modified.'
        }
        Write-Host '  PASS: rejected unsafe install root was preserved'

        $unknownInstallRoot = Join-Path $SimRoot 'unknown-install'
        $unknownInstallSentinel = Join-Path $unknownInstallRoot 'sentinel'
        $null = New-Item -Path $unknownInstallRoot -ItemType Directory -Force
        Set-Content -Path $unknownInstallSentinel -Value 'unknown install sentinel'
        $env:AZCLI_INSTALL_ROOT = $unknownInstallRoot
        Assert-InstallFailure -Description 'unknown nonempty install root' -ExpectedPattern 'does not look like an azcli install' -Arguments @{
            Package = $packageProfile
            ArchivePath = $CliZipPath
        }
        if ((Get-Content -Path $unknownInstallSentinel -Raw).Trim() -ne 'unknown install sentinel') {
            throw 'FAIL: rejected unknown install root was modified.'
        }
        Write-Host '  PASS: rejected unknown install root was preserved'
    }
    finally {
        $env:AZCLI_INSTALL_ROOT = $originalInstallRoot
    }
    $installSentinel = Join-Path $installRoot 'az.exe'
    Set-Content -Path $installSentinel -Value 'existing install sentinel'
    Assert-InstallFailure -Description 'corrupt archive' -ExpectedPattern 'archive|zip|central directory' -Arguments @{
        Package = $packageProfile
        ArchivePath = $corruptArchivePath
    }
    if ((Get-Content -Path $installSentinel -Raw).Trim() -ne 'existing install sentinel') {
        throw 'FAIL: corrupt archive modified the existing installation.'
    }
    Write-Host '  PASS: corrupt archive preserved the existing installation'
    Remove-Item -Path $invalidArchivesRoot -Recurse -Force

    Write-Host '[Preflight] Verify the default install path handles spaces and non-ASCII characters'
    $defaultUserRoot = Join-Path $SimRoot 'Test User José'
    $defaultLocalAppData = Join-Path $defaultUserRoot 'AppData/Local'
    $defaultInstallRoot = Join-Path $defaultLocalAppData 'Programs/azcli'
    $defaultHomeSentinel = Join-Path $defaultUserRoot 'sentinel'
    $originalUserProfile = $env:USERPROFILE
    $originalLocalAppData = $env:LOCALAPPDATA
    $originalAzclipsHome = $env:AZCLIPS_HOME
    $originalInstallRoot = $env:AZCLI_INSTALL_ROOT
    try {
        $null = New-Item -Path $defaultUserRoot -ItemType Directory -Force
        Set-Content -Path $defaultHomeSentinel -Value 'default home sentinel'
        $env:USERPROFILE = $defaultUserRoot
        $env:LOCALAPPDATA = $defaultLocalAppData
        $env:AZCLIPS_HOME = $null
        $env:AZCLI_INSTALL_ROOT = $null

        & $installerPath -Package $packageProfile -ArchivePath $CliZipPath
        $defaultAzExe = Join-Path $defaultInstallRoot 'az.exe'
        & $defaultAzExe --version *> $null
        if ($LASTEXITCODE -ne 0) { throw 'FAIL: default-path az.exe --version failed.' }
        & $defaultAzExe --help *> $null
        if ($LASTEXITCODE -ne 0) { throw 'FAIL: default-path az.exe --help failed.' }

        $stalePath = Join-Path $defaultInstallRoot 'stale'
        Set-Content -Path $stalePath -Value 'stale install sentinel'
        & $installerPath -Package $packageProfile -ArchivePath $CliZipPath
        if (Test-Path -LiteralPath $stalePath) {
            throw 'FAIL: reinstall left a stale file under the default install path.'
        }

        & $uninstallerPath
        if ((Test-Path -LiteralPath $defaultInstallRoot) -or (Get-Content -Path $defaultHomeSentinel -Raw).Trim() -ne 'default home sentinel') {
            throw 'FAIL: default-path uninstall removed data outside the install root.'
        }
        Write-Host '  PASS: default-path install, runtime, reinstall, and uninstall succeeded'
    }
    finally {
        $env:USERPROFILE = $originalUserProfile
        $env:LOCALAPPDATA = $originalLocalAppData
        $env:AZCLIPS_HOME = $originalAzclipsHome
        $env:AZCLI_INSTALL_ROOT = $originalInstallRoot
    }

    Write-Host '[Preflight] Verify uninstaller safety'
    $uninstallHome = Join-Path $SimRoot 'uninstall-safety-home'
    $absentInstallRoot = Join-Path $uninstallHome 'already-absent'
    $unknownUninstallRoot = Join-Path $uninstallHome 'unknown-install'
    $forcedUninstallRoot = Join-Path $uninstallHome 'forced-install'
    $outsideSentinel = Join-Path $uninstallHome 'outside-sentinel'
    $originalUserProfile = $env:USERPROFILE
    $originalInstallRoot = $env:AZCLI_INSTALL_ROOT
    try {
        $null = New-Item -Path $uninstallHome -ItemType Directory -Force
        Set-Content -Path (Join-Path $uninstallHome 'sentinel') -Value 'home sentinel'
        $env:USERPROFILE = $uninstallHome

        $env:AZCLI_INSTALL_ROOT = $absentInstallRoot
        & $uninstallerPath *> $null
        if (Test-Path -LiteralPath $absentInstallRoot) {
            throw 'FAIL: idempotent uninstall created the absent install root.'
        }

        $env:AZCLI_INSTALL_ROOT = $uninstallHome
        Assert-UninstallFailure -Description 'unsafe uninstall root' -ExpectedPattern 'Refusing to operate on unsafe install root'

        $null = New-Item -Path $unknownUninstallRoot -ItemType Directory -Force
        $unknownUninstallSentinel = Join-Path $unknownUninstallRoot 'sentinel'
        Set-Content -Path $unknownUninstallSentinel -Value 'unknown install sentinel'
        $env:AZCLI_INSTALL_ROOT = $unknownUninstallRoot
        Assert-UninstallFailure -Description 'unknown nonempty uninstall root' -ExpectedPattern 'does not look like an azcli install'
        if ((Get-Content -Path $unknownUninstallSentinel -Raw).Trim() -ne 'unknown install sentinel') {
            throw 'FAIL: rejected unknown uninstall root was modified.'
        }

        $null = New-Item -Path $forcedUninstallRoot -ItemType Directory -Force
        Set-Content -Path (Join-Path $forcedUninstallRoot 'sentinel') -Value 'forced install sentinel'
        Set-Content -Path $outsideSentinel -Value 'outside sentinel'
        $env:AZCLI_INSTALL_ROOT = $forcedUninstallRoot
        & $uninstallerPath -Force *> $null
        if ((Test-Path -LiteralPath $forcedUninstallRoot) -or (Get-Content -Path $outsideSentinel -Raw).Trim() -ne 'outside sentinel') {
            throw 'FAIL: forced uninstall was not limited to the selected root.'
        }
        Write-Host '  PASS: idempotent, guarded, and forced uninstall behavior succeeded'
    }
    finally {
        $env:USERPROFILE = $originalUserProfile
        $env:AZCLI_INSTALL_ROOT = $originalInstallRoot
    }

    $classicAz = Join-Path $classicBinRoot 'az.cmd'
    Set-Content -Path $classicAz -Value '@echo classic az sentinel'

    & (Join-Path $packagingRoot 'common/test_extensions_download.ps1') -ExtensionsDirectory $ExtPackDir
    Assert-PublicInstallerDownload
    if ($LASTEXITCODE -ne 0) {
        throw "FAIL: installer exited with code $LASTEXITCODE."
    }

$azExe = Join-Path $installRoot 'az.exe'
if (-not (Test-Path -Path $azExe -PathType Leaf)) {
    throw 'FAIL: az.exe not found in installed payload.'
}
Write-Host 'PASS: az.exe found'

$copilotExe = Join-Path $installRoot "Extensions/Microsoft.Azure.Azclips.Extensions.Agent/deps/runtimes/$Rid/native/copilot.exe"
if (-not (Test-Path -Path $copilotExe -PathType Leaf)) {
    throw "FAIL: Bundled Copilot CLI not found at the agent resolver path: $copilotExe"
}
Write-Host 'PASS: Bundled Copilot CLI found at the agent resolver path'

# `az agent tool ...` loads through the CLI extension loader, which resolves
# dependencies from the extension directory, then the CLI root. It does not
# probe deps/ (that layout is for the azclips-agent subprocess only).
$agentExtDir = Join-Path $installRoot 'Extensions/Microsoft.Azure.Azclips.Extensions.Agent'
$agentDepsJson = Join-Path $agentExtDir 'Microsoft.Azure.Azclips.Extensions.Agent.deps.json'
$agentDeps = Get-Content -Raw -Path $agentDepsJson | ConvertFrom-Json
$missingAgentDlls = @()
foreach ($target in $agentDeps.targets.PSObject.Properties) {
    foreach ($lib in $target.Value.PSObject.Properties) {
        if ($lib.Value.PSObject.Properties.Match('runtime').Count -eq 0) { continue }
        foreach ($asset in $lib.Value.runtime.PSObject.Properties) {
            $dllName = [System.IO.Path]::GetFileName($asset.Name)
            if (-not (Test-Path -Path (Join-Path $agentExtDir $dllName) -PathType Leaf) -and
                -not (Test-Path -Path (Join-Path $installRoot $dllName) -PathType Leaf)) {
                $missingAgentDlls += "$dllName ($($lib.Name))"
            }
        }
    }
}
if ($missingAgentDlls.Count -gt 0) {
    throw "FAIL: Agent extension dependencies not resolvable from the extension directory or the CLI root: $($missingAgentDlls -join ', ')"
}
Write-Host 'PASS: every Agent extension runtime dependency is resolvable by the CLI extension loader'

# The azclips-agent subprocess resolves its package assemblies from the
# localPath entries in azclips-agent.deps.json, relative to the install root.
$agentExe = Join-Path $installRoot 'azclips-agent.exe'
$agentHostDeps = Get-Content -Raw -Path (Join-Path $installRoot 'azclips-agent.deps.json') | ConvertFrom-Json
$agentLocalPathCount = 0
$missingAgentLocalPaths = @()
foreach ($target in $agentHostDeps.targets.PSObject.Properties) {
    foreach ($lib in $target.Value.PSObject.Properties) {
        foreach ($section in $lib.Value.PSObject.Properties) {
            if ($section.Value -isnot [pscustomobject]) { continue }
            foreach ($asset in $section.Value.PSObject.Properties) {
                if ($asset.Value -isnot [pscustomobject] -or $asset.Value.PSObject.Properties.Match('localPath').Count -eq 0) { continue }
                $agentLocalPathCount++
                if (-not (Test-Path -Path (Join-Path $installRoot $asset.Value.localPath) -PathType Leaf)) {
                    $missingAgentLocalPaths += "$($asset.Value.localPath) ($($lib.Name))"
                }
            }
        }
    }
}
if ($agentLocalPathCount -eq 0) {
    throw 'FAIL: azclips-agent.deps.json has no localPath entries for the agent package assemblies.'
}
if ($missingAgentLocalPaths.Count -gt 0) {
    throw "FAIL: azclips-agent.deps.json localPath files are missing: $($missingAgentLocalPaths -join ', ')"
}
Write-Host "PASS: all $agentLocalPathCount localPath entries in azclips-agent.deps.json exist"

# The .NET host must not resolve agent assemblies from the working directory.
# Run azclips-agent.exe with host tracing from an empty directory and from a
# directory that holds a copy of the Agent deps/ folder (without the native
# runtimes/ folder), and require every trusted platform assembly to be an
# existing file under the install root.
$agentProbeRoot = Join-Path $SimRoot 'agent-cwd'
$agentEmptyCwd = Join-Path $agentProbeRoot 'empty'
$agentDecoyCwd = Join-Path $agentProbeRoot 'decoy'
$agentDecoyDeps = Join-Path $agentDecoyCwd 'Extensions/Microsoft.Azure.Azclips.Extensions.Agent/deps'
$null = New-Item -Path $agentEmptyCwd, $agentDecoyDeps -ItemType Directory -Force
Get-ChildItem -Path (Join-Path $agentExtDir 'deps') | Where-Object { $_.Name -ne 'runtimes' } |
    Copy-Item -Destination $agentDecoyDeps -Recurse
$installRootPrefix = [System.IO.Path]::GetFullPath($installRoot).TrimEnd('\') + '\'
foreach ($agentCwd in @($agentEmptyCwd, $agentDecoyCwd)) {
    $agentTrace = Join-Path $agentProbeRoot "$(Split-Path -Leaf $agentCwd).corehost.trace"
    $agentStartInfo = [System.Diagnostics.ProcessStartInfo]::new($agentExe)
    $agentStartInfo.WorkingDirectory = $agentCwd
    $agentStartInfo.UseShellExecute = $false
    $agentStartInfo.Environment['COREHOST_TRACE'] = '1'
    $agentStartInfo.Environment['COREHOST_TRACEFILE'] = $agentTrace
    $agentProcess = [System.Diagnostics.Process]::Start($agentStartInfo)
    try {
        if (-not $agentProcess.WaitForExit(60000)) {
            $agentProcess.Kill($true)
            $agentProcess.WaitForExit()
            throw "FAIL: azclips-agent.exe did not exit within 60 seconds (cwd: $agentCwd)."
        }
        if ($agentProcess.ExitCode -ne 0) {
            throw "FAIL: azclips-agent.exe exited with code $($agentProcess.ExitCode) (cwd: $agentCwd)."
        }
    }
    finally {
        $agentProcess.Dispose()
    }
    $tpaLine = Select-String -Path $agentTrace -Pattern 'Property TRUSTED_PLATFORM_ASSEMBLIES = ' -SimpleMatch | Select-Object -First 1
    if ($null -eq $tpaLine) {
        throw "FAIL: host trace has no TRUSTED_PLATFORM_ASSEMBLIES (cwd: $agentCwd): $agentTrace"
    }
    $tpaValue = $tpaLine.Line.Substring($tpaLine.Line.IndexOf(' = ') + 3)
    $badTpa = @($tpaValue.Split(';') | Where-Object { $_ } | Where-Object {
        -not $_.StartsWith($installRootPrefix, [System.StringComparison]::OrdinalIgnoreCase) -or
        -not (Test-Path -LiteralPath $_ -PathType Leaf)
    })
    if ($badTpa.Count -gt 0) {
        throw "FAIL: azclips-agent.exe resolved assemblies outside the install root or missing (cwd: $agentCwd): $($badTpa -join ', ')"
    }
}
Write-Host 'PASS: azclips-agent.exe resolves every assembly from the install root, independent of the working directory'

foreach ($legalFile in @('NOTICE', 'LICENSE')) {
    $legalPath = Join-Path $installRoot $legalFile
    if (-not (Test-Path -Path $legalPath -PathType Leaf)) {
        throw "FAIL: $legalFile file missing from extracted zip."
    }
    Write-Host "PASS: $legalFile file present"
}

foreach ($completionFile in @('az.completions.ps1', 'az.completions.bash', 'az.completions.zsh')) {
    $completionPath = Join-Path (Join-Path $installRoot 'completions') $completionFile
    if (-not (Test-Path -Path $completionPath -PathType Leaf)) {
        throw "FAIL: completions/$completionFile missing from extracted zip."
    }
    Write-Host "PASS: completions/$completionFile present"
}

$builtins = @(
    'Microsoft.Azure.Azclips.Extensions.Extension',
    'Microsoft.Azure.Azclips.Extensions.Accounts',
    'Microsoft.Azure.Azclips.Extensions.Config'
)

foreach ($ext in $builtins) {
    $extPath = Join-Path $installRoot "Extensions/$ext"
    if (-not (Test-Path -Path $extPath -PathType Container)) {
        throw "FAIL: Extensions/$ext missing in extracted zip."
    }
    Write-Host "PASS: Extensions/$ext present"
}

$bundledExtensionDirs = Get-ChildItem -Path (Join-Path $installRoot 'Extensions') -Directory
$sidecarCount = 0
Write-Host ''
Write-Host '[2/17] Verify bundled extension sidecars are present'
foreach ($extDir in $bundledExtensionDirs) {
    $sidecarPath = Join-Path $extDir.FullName "$($extDir.Name).commands.json"
    if (-not (Test-Path -Path $sidecarPath -PathType Leaf)) {
        throw "FAIL: sidecar missing for bundled extension $($extDir.Name) ($sidecarPath)."
    }
    $sidecarJson = Get-Content -Path $sidecarPath -Raw | ConvertFrom-Json
    if ($sidecarJson.schemaVersion -ne 1) {
        throw "FAIL: sidecar for $($extDir.Name) must use schema version 1: $sidecarPath."
    }
    if ($sidecarJson.packageId -ne $extDir.Name) {
        throw "FAIL: sidecar for $($extDir.Name) is malformed: $sidecarPath."
    }
    # Validate schema shape here; contract contents are compared with ExtensionIndex in Cli.Tests.
    # @($null).Count is 1, so require real arrays of strings before counting.
    foreach ($arrayName in 'verbs', 'leaves') {
        $arrayValue = $sidecarJson.$arrayName
        if ($null -eq $arrayValue -or $arrayValue -isnot [object[]]) {
            throw "FAIL: sidecar for $($extDir.Name) must have a '$arrayName' array: $sidecarPath."
        }
        if (@($arrayValue | Where-Object { $_ -isnot [string] }).Count -gt 0) {
            throw "FAIL: sidecar for $($extDir.Name) has non-string '$arrayName' entries: $sidecarPath."
        }
    }
    $sidecarCount++
}
if ($sidecarCount -eq 0) {
    throw "FAIL: no bundled extensions found under $installRoot/Extensions."
}
Write-Host "PASS: $sidecarCount bundled extension sidecar(s) present and well-formed"
Write-Host 'PASS: bundled extension sidecars match the required schema and field types'

$resNupkg = Get-ChildItem -Path $ExtPackDir -Filter 'azcli.extensions.resources*.nupkg' | Select-Object -First 1

if (-not $resNupkg) { throw 'FAIL: Resources nupkg not found.' }

Write-Host "PASS: Resources package found: $($resNupkg.FullName)"

    Write-Host ''
    Write-Host '[Runtime] Running az.exe checks on Windows'

    Write-Host ''
    Write-Host '[3/17] CLI version (bundled install)'
    $versionOutput = & $azExe --version 2>&1
    $versionExitCode = $LASTEXITCODE
    $versionText = $versionOutput | Out-String
    $versionText.Trim() | Out-Host
    if ($versionExitCode -ne 0) {
        throw "FAIL: az.exe --version exited with code $versionExitCode."
    }
    if ([string]::IsNullOrWhiteSpace($versionText)) {
        throw 'FAIL: az.exe --version returned no output.'
    }

    Write-Host ''
    Write-Host '[4/17] CLI help (bundled install)'
    $helpOutput = & $azExe --help 2>&1
    $helpExitCode = $LASTEXITCODE
    $helpOutput | Select-Object -First 20 | Out-Host
    if ($helpExitCode -ne 0) {
        throw "FAIL: az.exe --help exited with code $helpExitCode."
    }

    Write-Host ''
    Write-Host '[5/17] Verify bundled Copilot CLI daemon starts'
    $agentTempRoot = if ([string]::IsNullOrWhiteSpace($env:AGENT_TEMPDIRECTORY)) {
        [System.IO.Path]::GetTempPath()
    }
    else {
        $env:AGENT_TEMPDIRECTORY
    }
    $copilotLogRoot = Join-Path $agentTempRoot "azclips-copilot-$([guid]::NewGuid())"
    $null = New-Item -Path $copilotLogRoot -ItemType Directory -Force
    $copilotInput = Join-Path $copilotLogRoot 'copilot.stdin'
    $copilotOutput = Join-Path $copilotLogRoot 'copilot.stdout'
    $copilotError = Join-Path $copilotLogRoot 'copilot.stderr'
    Set-Content -Path $copilotInput -Value '' -NoNewline
    $copilotProcess = $null
    $copilotExitCode = $null
    $copilotTimedOut = $false
    try {
        $copilotProcess = Start-Process -FilePath $copilotExe `
            -ArgumentList '--server', '--stdio' `
            -NoNewWindow `
            -PassThru `
            -RedirectStandardInput $copilotInput `
            -RedirectStandardOutput $copilotOutput `
            -RedirectStandardError $copilotError
        if (-not $copilotProcess.WaitForExit(15000)) {
            $copilotProcess.Kill($true)
            $copilotTimedOut = $true
        }
        # The parameterless wait flushes asynchronous redirected streams after the timed wait.
        $copilotProcess.WaitForExit()
        $copilotExitCode = $copilotProcess.ExitCode
    }
    finally {
        if ($null -ne $copilotProcess) {
            if (-not $copilotProcess.HasExited) {
                $copilotProcess.Kill($true)
                $copilotProcess.WaitForExit()
            }
            $copilotProcess.Dispose()
        }
        try {
            Copy-Item -Path $copilotInput, $copilotOutput, $copilotError -Destination $SimRoot
        }
        finally {
            Remove-Item -Path $copilotLogRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
    if ($copilotTimedOut) {
        throw 'FAIL: Bundled Copilot CLI daemon did not stop within 15 seconds.'
    }
    $publishedCopilotOutput = Join-Path $SimRoot 'copilot.stdout'
    $publishedCopilotError = Join-Path $SimRoot 'copilot.stderr'
    if ($copilotExitCode -ne 0) {
        Get-Content -Path $publishedCopilotOutput, $publishedCopilotError | Select-Object -First 20 | Out-Host
        throw "FAIL: Bundled Copilot CLI daemon exited with code $copilotExitCode."
    }
    Write-Host 'PASS: Bundled Copilot CLI daemon started and stopped cleanly'

    Write-Host ''
    Write-Host '[6/17] Verify built-in extension manager is available'
    $extensionOutput = & $azExe extension add --help
    $extensionExitCode = $LASTEXITCODE
    $extensionText = $extensionOutput | Out-String
    $extensionText.Trim() | Out-Host
    if ($extensionExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($extensionText)) {
        throw "FAIL: extension add --help must succeed and return nonempty help (exit code: $extensionExitCode)."
    }
    Write-Host 'PASS: Extension manager command help is available'
    $global:LASTEXITCODE = 0

    Write-Host ''
    Write-Host '[7/17] Verify bundled Config commands work'
    & $azExe config set --key core.logging.level --value debug --force | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "FAIL: config set exited with code $LASTEXITCODE."
    }
    $cfgGetOut = & $azExe config get --key core.logging.level --query 'value'
    $cfgGetExitCode = $LASTEXITCODE
    $cfgGetText = $cfgGetOut | Out-String
    $cfgGetText.Trim() | Out-Host
    if ($cfgGetExitCode -ne 0) {
        throw "FAIL: config get exited with code $cfgGetExitCode."
    }
    if ($cfgGetText.Trim() -ne 'debug') {
        throw 'FAIL: Config command output did not confirm debug value.'
    }

    Write-Host ''
    Write-Host '[8/17] Verify reinstall cleanly replaces the install root'
    $reinstallSentinel = Join-Path $installRoot 'reinstall-sentinel'
    Set-Content -Path $reinstallSentinel -Value 'stale file'
    & $installerPath -Package $packageProfile -ArchivePath $CliZipPath
    if ($LASTEXITCODE -ne 0) {
        throw "FAIL: reinstall exited with code $LASTEXITCODE."
    }
    if (Test-Path $reinstallSentinel) {
        throw 'FAIL: Reinstall did not cleanly replace the install root.'
    }
    Write-Host 'PASS: Reinstall removed stale files and restored the CLI'

    Write-Host ''
    Write-Host "[9/17] Install Resources extension via 'extension add'"
    $addResOut = & $azExe extension add --path $resNupkg.FullName 2>&1
    $addResExitCode = $LASTEXITCODE
    $addResText = $addResOut | Out-String
    $addResText.Trim() | Out-Host
    if ($addResExitCode -ne 0) {
        throw "FAIL: extension add exited with code $addResExitCode."
    }
    if ($addResText -notmatch 'installedExtensionPath') {
        throw 'FAIL: Resources extension installation did not report installedExtensionPath.'
    }
    Write-Host 'PASS: Resources extension installed'

    Write-Host ''
    Write-Host "[10/17] Verify Resources sidecar installed via 'extension add'"
    $resInstallDir = Join-Path $env:AZCLIPS_HOME 'extensions/Microsoft.Azure.Azclips.Extensions.Resources'
    $resSidecar = Get-ChildItem -Path $resInstallDir -Filter 'Microsoft.Azure.Azclips.Extensions.Resources.commands.json' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $resSidecar) {
        throw "FAIL: Resources sidecar not found after extension add (expected under $resInstallDir/<version>/)."
    }
    $resSidecarJson = Get-Content -Path $resSidecar.FullName -Raw | ConvertFrom-Json
    if ([string]::IsNullOrWhiteSpace($resSidecarJson.schemaVersion.ToString())) {
        throw "FAIL: installed Resources sidecar is malformed: $($resSidecar.FullName)."
    }
    Write-Host "PASS: Resources sidecar present after nupkg install: $($resSidecar.FullName)"

    Write-Host ''
    Write-Host '[11/17] Verify Resources appears in extension list JSON'
    $listOutput = & $azExe extension list --output json 2>$null
    $listExitCode = $LASTEXITCODE
    if ($listExitCode -ne 0) {
        throw "FAIL: extension list exited with code $listExitCode."
    }
    $listJson = $listOutput -join [Environment]::NewLine
    $listedResources = @($listJson | ConvertFrom-Json) | Where-Object packageId -eq 'Microsoft.Azure.Azclips.Extensions.Resources'
    if ($listedResources.Count -ne 1 -or [string]::IsNullOrWhiteSpace($listedResources[0].selectedVersion)) {
        throw 'FAIL: extension list JSON did not contain one Resources package with a selected version.'
    }
    Write-Host 'PASS: extension list reports Resources and its selected version'

    Write-Host ''
    Write-Host '[12/17] Verify Resources appears in extension show JSON'
    $showOutput = & $azExe extension show --name Resources --output json 2>$null
    $showExitCode = $LASTEXITCODE
    if ($showExitCode -ne 0) {
        throw "FAIL: extension show exited with code $showExitCode."
    }
    $showJson = $showOutput -join [Environment]::NewLine
    $shownResources = $showJson | ConvertFrom-Json
    if ($shownResources.packageId -ne 'Microsoft.Azure.Azclips.Extensions.Resources' -or [string]::IsNullOrWhiteSpace($shownResources.location)) {
        throw 'FAIL: extension show JSON did not contain the Resources package and location.'
    }
    Write-Host 'PASS: extension show reports Resources and its location'

    Write-Host ''
    Write-Host '[13/17] Verify Resources command help resolves'
    $groupOut = & $azExe group list --help
    $groupExitCode = $LASTEXITCODE
    $groupText = $groupOut | Out-String
    $groupText.Trim() | Out-Host
    if ($groupExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($groupText)) {
        throw "FAIL: group list --help must succeed and return nonempty help (exit code: $groupExitCode)."
    }
    Write-Host 'PASS: Resources command help resolved without executing an Azure operation'

    Write-Host ''
    Write-Host '[14/17] Remove Resources extension'
    $removeOutput = & $azExe extension remove --name Resources --all 2>&1
    $removeExitCode = $LASTEXITCODE
    $removeOutput | Out-Host
    if ($removeExitCode -ne 0) {
        throw "FAIL: extension remove exited with code $removeExitCode."
    }
    Write-Host 'PASS: Resources extension remove completed'

    Write-Host ''
    Write-Host '[15/17] Verify Resources files and registry entry are gone'
    $extensionsRoot = Join-Path $env:AZCLIPS_HOME 'extensions'
    $remainingResources = Get-ChildItem -Path $extensionsRoot -Recurse -Force -ErrorAction SilentlyContinue |
        Where-Object Name -Match 'resources' |
        Select-Object -First 1
    if ($remainingResources) {
        throw "FAIL: Resources files remain at $($remainingResources.FullName)."
    }
    $registryPath = Join-Path $extensionsRoot 'registry.json'
    if ((Test-Path $registryPath) -and (Get-Content -Path $registryPath -Raw) -match 'Microsoft\.Azure\.Azclips\.Extensions\.Resources') {
        throw 'FAIL: Resources remains in the extension registry.'
    }
    Write-Host 'PASS: Resources files and registry entry are gone'

    Write-Host ''
    Write-Host '[16/17] Verify Resources command help after removal'
    $removedCommandOutput = & $azExe group list --help
    $removedCommandExitCode = $LASTEXITCODE
    $removedCommandText = $removedCommandOutput | Out-String
    $removedCommandText.Trim() | Out-Host
    if ($packageProfile -eq 'lean' -and $removedCommandExitCode -eq 4) {
        Write-Host 'PASS: Removed Resources command help is unavailable (exit code 4)'
    }
    elseif ($packageProfile -eq 'full' -and
        $removedCommandExitCode -eq 0 -and
        -not [string]::IsNullOrWhiteSpace($removedCommandText)) {
        Write-Host 'PASS: Resources command help fell back to the bundled full-package extension'
    }
    else {
        throw "FAIL: group list --help did not match the expected $packageProfile profile behavior after removal (exit code: $removedCommandExitCode)."
    }
    $global:LASTEXITCODE = 0

    Write-Host ''
    Write-Host '[17/17] Uninstall isolated azcli and preserve classic az'
    Get-Content -Raw $uninstallerPath | Invoke-Expression
    if (Test-Path $installRoot) {
        throw 'FAIL: azcli install root remains after uninstall.'
    }
    $classicOutput = & $classicAz
    if ($LASTEXITCODE -ne 0 -or ($classicOutput | Out-String).Trim() -ne 'classic az sentinel') {
        throw 'FAIL: Uninstall modified the classic az sentinel.'
    }
    Write-Host 'PASS: Isolated azcli was removed and classic az was preserved'

    $global:LASTEXITCODE = 0

    Write-Host 'PASS: Windows installer, runtime, reinstall, extension lifecycle, failure paths, and uninstall validated'

Write-Host ''
Write-Host '============================================'
Write-Host ' Windows Bundled+Optional PS Test Complete '
Write-Host '============================================'

$global:LASTEXITCODE = 0

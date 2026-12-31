[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)]
  [string]$WorkingRoot,

  [Parameter()]
  [bool]$RequireNupkg = $false,

  [Parameter()]
  [bool]$RequireWindowsAuthenticode = $false,

  [Parameter()]
  [bool]$RequireStrongName = $false,

  [Parameter()]
  [string]$ExpectedStrongNameToken = '31bf3856ad364e35',

  [Parameter()]
  [bool]$RequirePowerShellAuthenticode = $false,

  [Parameter()]
  [bool]$RequirePackagePayloadAuthenticode = $false,

  [Parameter()]
  [bool]$RequireInstallModuleAuthenticode = $false
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/signing_common.ps1"

if (-not (Test-Path $WorkingRoot)) {
  throw "Working root was not found: $WorkingRoot"
}

$failures = [System.Collections.Generic.List[string]]::new()
$nupkgCount = 0
$windowsCount = 0
$windowsDllCount = 0
$packageDllCount = 0
$strongNameVerifiedCount = 0
$powerShellCount = 0
$installModuleCount = 0
$packagePayloadCount = 0
$expectedToken = $ExpectedStrongNameToken.Trim().ToLowerInvariant()

if ($RequireStrongName) {
  $sdkRoot = [Environment]::GetFolderPath('ProgramFilesX86')
  if (-not $sdkRoot) {
    throw 'Strong-name verification requires the Windows .NET Framework 4.8 SDK.'
  }
  $snTool = Join-Path $sdkRoot 'Microsoft SDKs\Windows\v10.0A\bin\NETFX 4.8 Tools\sn.exe'
  if (-not (Test-Path -LiteralPath $snTool -PathType Leaf)) {
    throw "Strong-name verification tool not found: $snTool"
  }
}

function Add-SigningFailure {
  param([Parameter(Mandatory = $true)][string]$Message)
  $script:failures.Add($Message)
}

function Test-AuthenticodeValid {
  param([Parameter(Mandatory = $true)][System.IO.FileInfo]$File)

  $signature = Get-PayloadSignature -File $File -WorkingRoot $WorkingRoot
  if ($signature.Status -ne 'Valid') {
    Add-SigningFailure "AUTHENTICODE-INVALID: $($File.FullName) (Status=$($signature.Status))"
  }
}

function Test-StrongNameValid {
  param([Parameter(Mandatory = $true)][System.IO.FileInfo]$File)

  try {
    $assemblyName = [System.Reflection.AssemblyName]::GetAssemblyName($File.FullName)
    $token = $assemblyName.GetPublicKeyToken()
    if (-not $token -or $token.Length -eq 0) {
      Add-SigningFailure "STRONGNAME-MISSING: $($File.FullName)"
      return
    }

    $tokenText = -join ($token | ForEach-Object { $_.ToString('x2') })
    if ($tokenText -ne $expectedToken) {
      Add-SigningFailure "STRONGNAME-UNEXPECTED-TOKEN: $($File.FullName) (Token=$tokenText, Expected=$expectedToken)"
      return
    }

    # Force cryptographic verification even if the machine has a verification skip list.
    & $snTool -q -vf $File.FullName | Out-Host
    if ($LASTEXITCODE -ne 0) {
      Add-SigningFailure "STRONGNAME-INVALID: $($File.FullName)"
      return
    }

    $script:strongNameVerifiedCount++
  }
  catch {
    Add-SigningFailure "STRONGNAME-UNREADABLE: $($File.FullName) ($($_.Exception.Message))"
  }
}

$nupkgRoot = Join-Path $WorkingRoot 'nupkg'
if (Test-Path $nupkgRoot) {
  Push-Location $WorkingRoot
  try {
    $nupkgs = Get-ChildItem -Path $nupkgRoot -File -Filter '*.nupkg'
    $nupkgCount = $nupkgs.Count
    foreach ($pkg in $nupkgs) {
      dotnet nuget verify --all $pkg.FullName | Out-Host
      if ($LASTEXITCODE -ne 0) {
        Add-SigningFailure "NUGET-SIGNATURE-INVALID: $($pkg.FullName)"
      }
    }
  }
  finally {
    Pop-Location
  }
}

$windowsRoot = Join-Path $WorkingRoot 'windows-extracted'
if (Test-Path $windowsRoot) {
  $toVerify = Get-ChildItem -LiteralPath $windowsRoot -Recurse -File -Force | Where-Object { Test-IsFirstPartyPayload -File $_ }
  $windowsCount = $toVerify.Count
  $windowsDlls = $toVerify | Where-Object Extension -eq '.dll'
  $windowsDllCount = $windowsDlls.Count

  if ($RequireWindowsAuthenticode) {
    foreach ($file in @($toVerify)) {
      Test-AuthenticodeValid -File $file
    }
  }

  if ($RequireStrongName) {
    foreach ($dll in @($windowsDlls)) {
      Test-StrongNameValid -File $dll
    }
  }
}

$nupkgExtractRoot = Join-Path $WorkingRoot 'nupkg-extracted'
if (Test-Path $nupkgExtractRoot) {
  $packagePayloads = Get-ChildItem -LiteralPath $nupkgExtractRoot -Recurse -File -Force | Where-Object { Test-IsFirstPartyPayload -File $_ }
  $packagePayloadCount = $packagePayloads.Count

  if ($RequirePackagePayloadAuthenticode) {
    foreach ($file in @($packagePayloads)) {
      Test-AuthenticodeValid -File $file
    }
  }

  if ($RequireStrongName) {
    $packageDlls = $packagePayloads | Where-Object Extension -eq '.dll'
    $packageDllCount = $packageDlls.Count
    foreach ($dll in @($packageDlls)) {
      Test-StrongNameValid -File $dll
    }
  }
}

$standalonePowerShellRoot = Join-Path $WorkingRoot 'standalone-powershell'
if ($RequirePowerShellAuthenticode) {
  $powerShellRoots = @($nupkgExtractRoot, $standalonePowerShellRoot) | Where-Object { Test-Path $_ }
  if ($powerShellRoots) {
    $psFiles = Get-ChildItem -Path $powerShellRoots -Recurse -File | Where-Object {
      $_.Extension -in '.ps1', '.psm1', '.psd1', '.ps1xml'
    }
    $powerShellCount = $psFiles.Count
    foreach ($file in @($psFiles)) {
      Test-AuthenticodeValid -File $file
    }
  }
}

if ($RequireInstallModuleAuthenticode) {
  $installModulePath = Join-Path $standalonePowerShellRoot 'InstallModule.ps1'
  if (-not (Test-Path $installModulePath)) {
    Add-SigningFailure "Verification matrix failed: expected signed InstallModule.ps1 under $standalonePowerShellRoot"
  }
  else {
    $installModuleCount = 1
    Test-AuthenticodeValid -File (Get-Item $installModulePath)
  }
}

if ($RequireNupkg -and $nupkgCount -eq 0) {
  Add-SigningFailure "Verification matrix failed: expected at least one .nupkg under $nupkgRoot"
}

if ($RequireWindowsAuthenticode -and $windowsCount -eq 0) {
  Add-SigningFailure "Verification matrix failed: expected at least one Windows binary under $windowsRoot"
}

if ($RequireStrongName -and ($windowsDllCount + $packageDllCount) -eq 0) {
  Add-SigningFailure 'Verification matrix failed: strong-name policy requires at least one managed first-party DLL to verify.'
}

if ($RequirePowerShellAuthenticode -and $powerShellCount -eq 0) {
  Add-SigningFailure "Verification matrix failed: expected at least one PowerShell payload under $nupkgExtractRoot or $standalonePowerShellRoot"
}

if ($failures.Count -gt 0) {
  Write-Host "##vso[task.logissue type=error]Signed output verification failed with $($failures.Count) issue(s)."
  $failures | Select-Object -First 75 | ForEach-Object { Write-Host "  $_" }
  throw 'Signed output verification failed.'
}

Write-Host 'Verification matrix summary:'
Write-Host "  NuGet packages verified: $nupkgCount"
if ($RequireWindowsAuthenticode) {
  Write-Host "  Windows binaries Authenticode verified: $windowsCount"
} else {
  Write-Host "  Windows binaries discovered (Authenticode check skipped): $windowsCount"
}
Write-Host "  Windows DLLs discovered: $windowsDllCount"
Write-Host "  Package DLLs discovered: $packageDllCount"
if ($RequirePackagePayloadAuthenticode) {
  Write-Host "  Package first-party payloads Authenticode verified: $packagePayloadCount"
} else {
  Write-Host "  Package first-party payloads discovered (Authenticode check skipped): $packagePayloadCount"
}
if ($RequireStrongName) {
  Write-Host "  Windows and package DLLs strong-name verified: $strongNameVerifiedCount"
} else {
  Write-Host '  Windows and package DLLs strong-name verified: skipped (policy disabled)'
}
Write-Host "  PowerShell payloads Authenticode verified: $powerShellCount"
Write-Host "  Standalone InstallModule.ps1 Authenticode verified: $installModuleCount"
Write-Host 'Signed output verification completed successfully.'

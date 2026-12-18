<#
.SYNOPSIS
  Installs the Azure PowerShell preview modules on Windows, Linux, and macOS.
.DESCRIPTION
  Verifies the latest release bundle against its GitHub SHA256 digest and delegates installation to its
  InstallModule.ps1 helper. Requires PowerShell 7.6+.
.EXAMPLE
  ./azps-install.ps1

  Installs the Az rollup for CurrentUser using a unique temporary repository.

.EXAMPLE
  ./azps-install.ps1 -ModuleName Az.Compute -Scope AllUsers

  Installs a specific module for all users. AllUsers may require elevation;
  CurrentUser is the default scope.

.EXAMPLE
  ./azps-install.ps1 -ModuleName Az.Compute -RequiredVersion '<module-version>' -Scope CurrentUser -RepositoryName 'AzclipsInstallTest'

  Pins the module version and chooses the temporary repository name. Module
  versions are independent of release tags. RepositoryName must not already exist.
#>
& {
[CmdletBinding()]
param(
  [string]$ModuleName = 'Az',
  [string]$RequiredVersion,
  [ValidateSet('CurrentUser', 'AllUsers')]
  [string]$Scope = 'CurrentUser',
  [ValidateNotNullOrWhiteSpace()]
  [ValidatePattern('\A[A-Za-z0-9._ -]+\z')]
  [string]$RepositoryName = "AzclipsInstall-$([guid]::NewGuid().ToString('N'))"
)

$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSVersion -lt [version]'7.6') {
  throw 'Azure PowerShell preview modules require PowerShell 7.6 or later. See https://aka.ms/powershell.'
}
if (Get-PSRepository -Name $RepositoryName -ErrorAction SilentlyContinue) {
  throw "Repository '$RepositoryName' already exists. Choose a different -RepositoryName."
}

$stage = [IO.Directory]::CreateTempSubdirectory('azps-install-').FullName
try {
  $release = Invoke-RestMethod 'https://api.github.com/repos/Azure/azclips/releases/latest' -ErrorAction Stop
  if ($release.tag_name -isnot [string] -or $release.tag_name -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9._-]*\z') {
    throw 'Release metadata has no valid tag_name.'
  }
  $assets = @($release.assets | Where-Object {
    $_.name -is [string] -and $_.name -cmatch '\Aazps-cmdlets-[0-9][A-Za-z0-9._-]*\.tar\.gz\z'
  })
  if ($assets.Count -ne 1) {
    throw "Expected exactly one PowerShell bundle in release $($release.tag_name); found $($assets.Count)."
  }
  $asset = $assets[0]
  $url = "https://github.com/Azure/azclips/releases/download/$($release.tag_name)/$($asset.name)"
  if ($asset.browser_download_url -isnot [string] -or -not $url.Equals($asset.browser_download_url)) {
    throw 'PowerShell bundle has an invalid GitHub download URL.'
  }
  if ($asset.digest -isnot [string] -or $asset.digest -cnotmatch '\Asha256:[0-9a-fA-F]{64}\z') {
    throw 'PowerShell bundle has no valid SHA256 digest.'
  }
  Write-Host "Release    : $($release.tag_name)"
  Write-Host "Asset      : $($asset.name)"
  $archive = Join-Path $stage $asset.name
  Invoke-WebRequest $url -OutFile $archive -ErrorAction Stop
  $stream = [IO.File]::OpenRead($archive)
  try {
    $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash
    if ("sha256:$hash" -ne $asset.digest) { throw 'PowerShell bundle SHA256 mismatch.' }
    $stream.Position = 0
    $gzip = [IO.Compression.GZipStream]::new($stream, [IO.Compression.CompressionMode]::Decompress)
    $reader = [System.Formats.Tar.TarReader]::new($gzip)
    try {
      # The release bundle is flat. Never extract links, directories or duplicate names.
      $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
      while ($entry = $reader.GetNextEntry()) {
        if ($entry.EntryType.ToString() -notin 'RegularFile', 'V7RegularFile' -or
            $entry.Name -cnotmatch '\A(?:InstallModule\.ps1|NOTICE|LICENSE|Az(?:\.[A-Za-z][A-Za-z0-9]*)*\.[0-9]+(?:\.[0-9]+){1,3}\.nupkg)\z' -or
            -not $names.Add($entry.Name)) {
          throw 'Unexpected or duplicate entry in PowerShell bundle.'
        }
        $entry.ExtractToFile((Join-Path $stage $entry.Name), $false)
      }
    }
    finally { $reader.Dispose() }
  }
  finally { $stream.Dispose() }
  if (-not $names.Contains('InstallModule.ps1') -or @($names -cmatch '^Az\.\d').Count -ne 1) {
    throw 'PowerShell bundle must contain InstallModule.ps1 and one Az rollup package.'
  }
  $installer = Join-Path $stage 'InstallModule.ps1'
  $options = @{
    ModuleName = $ModuleName
    Scope = $Scope
    RepositoryName = $RepositoryName
  }
  if ($RequiredVersion) { $options.RequiredVersion = $RequiredVersion }
  & $installer @options
}
finally {
  # Older releases leave their staging directory registered after installation.
  try {
    $repository = Get-PSRepository -Name $RepositoryName -ErrorAction SilentlyContinue
    if ($repository -and ([string]$repository.SourceLocation).TrimEnd('/', '\') -eq $stage.TrimEnd('/', '\')) {
      Unregister-PSRepository -Name $RepositoryName -ErrorAction Stop
    }
  }
  finally {
    if (Test-Path -LiteralPath $stage) {
      Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction Stop
    }
  }
}
} @args

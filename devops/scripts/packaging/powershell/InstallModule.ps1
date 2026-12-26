[CmdletBinding()]
param(
    [ValidateNotNullOrWhiteSpace()]
    [ValidatePattern('\A[A-Za-z0-9._ -]+\z')]
    [string]$RepositoryName = "AzclipsInstall-$([guid]::NewGuid().ToString('N'))",

    [ValidatePattern('\AAz(?:\.[A-Za-z][A-Za-z0-9]*)*\z')]
    [string]$ModuleName = 'Az',

    [ValidatePattern('\A\d+(?:\.\d+){1,3}\z')]
    [string]$RequiredVersion,

    [ValidateSet('CurrentUser', 'AllUsers')]
    [string]$Scope = 'CurrentUser'
)

$ErrorActionPreference = 'Stop'

$minimumPowerShellVersion = [version]'7.6'
$currentPowerShellVersion = [version]::new($PSVersionTable.PSVersion.Major, $PSVersionTable.PSVersion.Minor)
if ($currentPowerShellVersion -lt $minimumPowerShellVersion)
{
    throw "Azclips PowerShell modules require PowerShell $minimumPowerShellVersion or later. Current PowerShell version is $($PSVersionTable.PSVersion). Install or update PowerShell from https://aka.ms/powershell."
}

# azps-install.ps1 verifies the archive before extraction. For offline use,
# verify the release digest before extracting into a fresh directory.
if (Get-PSRepository -Name $RepositoryName -ErrorAction SilentlyContinue)
{
    throw "Repository '$RepositoryName' already exists. Choose a different -RepositoryName."
}

$repositoryRoot = $PSScriptRoot
$packageNamePattern = '^' + [regex]::Escape($ModuleName) + '\.(?<Version>\d+(?:\.\d+){1,3})$'
$versions = @(Get-ChildItem -LiteralPath $repositoryRoot -File -Filter '*.nupkg' |
    ForEach-Object { if ($_.BaseName -match $packageNamePattern) { $Matches.Version } })
if ($versions.Count -eq 0)
{
    throw "Requested module is not in this bundle: $ModuleName."
}
if (-not $RequiredVersion)
{
    $RequiredVersion = $versions | Sort-Object { [version]$_ } -Descending | Select-Object -First 1
}
if ($RequiredVersion -notin $versions)
{
    throw "Requested version is not in this bundle: $ModuleName $RequiredVersion."
}

Register-PSRepository -Name $RepositoryName -SourceLocation $repositoryRoot `
    -InstallationPolicy Trusted -PackageManagementProvider NuGet
try
{
    Install-Module -Name $ModuleName -RequiredVersion $RequiredVersion `
        -Repository $RepositoryName -Scope $Scope -Force -AllowClobber
}
finally
{
    Unregister-PSRepository -Name $RepositoryName -ErrorAction Stop
}

Write-Host "Installed $ModuleName $RequiredVersion from $repositoryRoot."
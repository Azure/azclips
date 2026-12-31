$ErrorActionPreference = 'Stop'
$manifest = Import-PowerShellDataFile -LiteralPath ([IO.Path]::ChangeExtension($PSCommandPath, '.psd1'))
foreach ($dependency in $manifest.ModuleList)
{
    $dependencyModule = Get-Module -Name $dependency.ModuleName
    if ($null -eq $dependencyModule)
    {
        Import-Module -Name $dependency.ModuleName -RequiredVersion $dependency.ModuleVersion -Scope Global -ErrorAction Stop
    }
    elseif ($dependencyModule.Version -ne [version]$dependency.ModuleVersion)
    {
        throw "This module requires $($dependency.ModuleName) version $($dependency.ModuleVersion). A different version of $($dependency.ModuleName) is imported in the current PowerShell session. Please open a new session before importing this module."
    }
}

$sourceModule = $manifest.PrivateData.SourceModule
if ($sourceModule -ne 'Accounts')
{
    Add-Type -Path (Join-Path $PSScriptRoot "Extensions/Microsoft.Azure.Azclips.Extensions.$sourceModule.dll")
}
Import-Module (Join-Path $PSScriptRoot "bin/Microsoft.Azure.Azclips.Cmdlets.$sourceModule.dll")
Export-ModuleMember -Cmdlet $manifest.CmdletsToExport

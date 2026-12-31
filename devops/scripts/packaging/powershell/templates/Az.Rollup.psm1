$ErrorActionPreference = 'Stop'
$manifest = Import-PowerShellDataFile -LiteralPath ([IO.Path]::ChangeExtension($PSCommandPath, '.psd1'))
foreach ($dependency in $manifest.ModuleList)
{
    Import-Module -Name $dependency.ModuleName -RequiredVersion $dependency.ModuleVersion -Global -ErrorAction Stop
}

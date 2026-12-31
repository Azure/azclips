[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ArtifactsRoot,

    [string]$SourcePsRoot,

    [string]$OutputRoot,

    [string]$RepositoryName = 'LocalAzclips',

    [string]$PwshPath = 'pwsh',

    [switch]$SkipInstallValidation
)

$ErrorActionPreference = 'Stop'

. ([System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../../build/Get-AzPackageName.ps1')))

if (-not (Get-Command -Name $PwshPath -ErrorAction SilentlyContinue))
{
    throw "PowerShell executable was not found: $PwshPath"
}

function Copy-RequiredFile
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$Destination
    )

    if (-not (Test-Path -Path $Path -PathType Leaf))
    {
        throw "Required file was not found: $Path"
    }

    $null = New-Item -ItemType Directory -Path (Split-Path -Parent $Destination) -Force
    Copy-Item -Path $Path -Destination $Destination -Force
}

function Copy-ExtensionFromPackage
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$PackagePath,

        [Parameter(Mandatory = $true)]
        [string]$AssemblyName,

        [Parameter(Mandatory = $true)]
        [string]$DestinationDirectory
    )

    $extractRoot = Join-Path ([System.IO.Path]::GetTempPath()) ([System.Guid]::NewGuid().ToString())
    try
    {
        Expand-Archive -LiteralPath $PackagePath -DestinationPath $extractRoot -Force
        $extensionDll = Join-Path $extractRoot "lib/net10.0/$AssemblyName.dll"
        Copy-RequiredFile -Path $extensionDll -Destination (Join-Path $DestinationDirectory "$AssemblyName.dll")
    }
    finally
    {
        Remove-Item -Path $extractRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function New-AzModulePackage
{
    param(
        [Parameter(Mandatory = $true)]
        [pscustomobject]$Definition,

        [Parameter(Mandatory = $true)]
        [string]$ArtifactsRoot,

        [Parameter(Mandatory = $true)]
        [string]$SourcePsRoot,

        [Parameter(Mandatory = $true)]
        [string]$ModulesRoot,

        [Parameter(Mandatory = $true)]
        [hashtable]$ExtensionPackages,

        [Parameter(Mandatory = $true)]
        [string[]]$CoreAssemblies
    )

    $moduleRoot = Join-Path $ModulesRoot $Definition.PackageName
    Remove-Item -Path $moduleRoot -Recurse -Force -ErrorAction SilentlyContinue

    $null = New-Item -ItemType Directory -Path $moduleRoot -Force
    $rootModulePath = Join-Path $moduleRoot "$($Definition.PackageName).psm1"
    $template = if ($Definition.IsRollup) { 'Az.Rollup.psm1' } else { 'Az.Module.psm1' }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "templates/$template") -Destination $rootModulePath
    if ($Definition.IsRollup)
    {
        return $moduleRoot
    }

    $binRoot = Join-Path $moduleRoot 'bin'
    $extensionsRoot = Join-Path $moduleRoot 'Extensions'
    $helpRoot = Join-Path $moduleRoot 'en-US'
    $null = New-Item -ItemType Directory -Path $binRoot, $extensionsRoot, $helpRoot -Force

    if ($Definition.SourceModule -eq 'Accounts')
    {
        foreach ($assembly in $CoreAssemblies)
        {
            Copy-RequiredFile -Path (Join-Path $ArtifactsRoot "Core/$assembly") -Destination (Join-Path $moduleRoot "Core/$assembly")
        }
    }

    $extensionName = $Definition.SourceModule
    if (-not $ExtensionPackages.ContainsKey($extensionName))
    {
        throw "Extension package was not found for 'azcli.extensions.$extensionName' under $ArtifactsRoot."
    }
    Copy-ExtensionFromPackage -PackagePath $ExtensionPackages[$extensionName] `
        -AssemblyName "Microsoft.Azure.Azclips.Extensions.$extensionName" `
        -DestinationDirectory $extensionsRoot

    Copy-RequiredFile -Path (Join-Path $ArtifactsRoot "Microsoft.Azure.Azclips.Cmdlets.$($Definition.SourceModule).dll") -Destination (Join-Path $binRoot "Microsoft.Azure.Azclips.Cmdlets.$($Definition.SourceModule).dll")

    $helpFileName = "Microsoft.Azure.Azclips.Cmdlets.$($Definition.SourceModule).dll-Help.xml"
    $sourceHelp = Join-Path $SourcePsRoot "$($Definition.SourceModule)/en-US/$helpFileName"
    Copy-RequiredFile -Path $sourceHelp -Destination (Join-Path $helpRoot $helpFileName)

    return $moduleRoot
}

function Write-AzPackageManifest
{
    param(
        [Parameter(Mandatory = $true)]
        [pscustomobject]$Definition,

        [Parameter(Mandatory = $true)]
        [string]$ModuleRoot,

        [Parameter(Mandatory = $true)]
        [string[]]$CoreAssemblies,

        [switch]$IncludeModuleList
    )

    $manifestPath = Join-Path $ModuleRoot "$($Definition.PackageName).psd1"
    $manifestParameters = @{
        Path = $manifestPath
        RootModule = "$($Definition.PackageName).psm1"
        ModuleVersion = $Definition.Version
        Guid = $Definition.Guid
        Author = 'Microsoft Corporation'
        CompanyName = 'Microsoft Corporation'
        Copyright = 'Microsoft Corporation. All rights reserved.'
        Description = "Azclips - $($Definition.SourceModule)"
        PowerShellVersion = '7.6'
        CompatiblePSEditions = @('Core')
        ModuleList = @()
        RequiredModules = @()
        FunctionsToExport = @()
        CmdletsToExport = $Definition.CmdletsToExport
        Tags = @('Azure', 'ResourceManager', 'ARM', 'Provider', $Definition.SourceModule, 'Azclips')
        ProjectUri = 'https://github.com/Azure/azclips'
        LicenseUri = 'https://aka.ms/azps-license'
        ReleaseNotes = '* First preview'
    }
    if ($Definition.IsRollup)
    {
        $manifestParameters.Description = 'Azclips PowerShell cmdlets rollup module'
        $manifestParameters.Tags = @('Azure', 'ResourceManager', 'ARM', 'Provider', 'Azclips')
        $manifestParameters.CmdletsToExport = @()
    }
    else
    {
        $manifestParameters.PrivateData = @{ SourceModule = $Definition.SourceModule }
        $manifestParameters.NestedModules = @()
        $manifestParameters.RequiredAssemblies = @()
        if ($Definition.SourceModule -eq 'Accounts')
        {
            $manifestParameters.RequiredAssemblies = @($CoreAssemblies | ForEach-Object { "Core/$_" })
            $manifestParameters.RequiredAssemblies += "Extensions/Microsoft.Azure.Azclips.Extensions.$($Definition.SourceModule).dll"
        }
    }
    # Publish-Module validates ModuleList against installed modules before packaging.
    if ($IncludeModuleList)
    {
        $manifestParameters.ModuleList = $Definition.ModuleList
    }
    New-ModuleManifest @manifestParameters
    if (-not $Definition.IsRollup)
    {
        $manifestContent = Get-Content -LiteralPath $manifestPath -Raw
        $manifestContent = $manifestContent -replace '(?m)^# RequiredModules = @\(\)(?=\r?$)', 'RequiredModules = @()'
        Set-Content -LiteralPath $manifestPath -Value $manifestContent -Encoding utf8
    }
}

function Update-NupkgMetadata
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$PackagePath,

        [Parameter(Mandatory = $true)]
        [string]$ManifestPath,

        [Parameter(Mandatory = $true)]
        [object[]]$ModuleList
    )

    $extractRoot = Join-Path ([System.IO.Path]::GetTempPath()) ([System.Guid]::NewGuid().ToString())
    try
    {
        $contents = Join-Path $extractRoot 'contents'
        Expand-Archive -LiteralPath $PackagePath -DestinationPath $contents -Force
        $destination = Join-Path $contents (Split-Path -Leaf $ManifestPath)
        if (-not (Test-Path -LiteralPath $destination -PathType Leaf))
        {
            throw "No module manifest was found in package: $PackagePath"
        }
        Copy-Item -LiteralPath $ManifestPath -Destination $destination -Force

        $nuspecPath = [IO.Path]::ChangeExtension($destination, '.nuspec')
        if (-not (Test-Path -LiteralPath $nuspecPath -PathType Leaf))
        {
            throw "No nuspec was found in package: $PackagePath"
        }

        [xml]$nuspec = Get-Content -Path $nuspecPath -Raw
        $namespaceUri = $nuspec.package.NamespaceURI
        $metadata = $nuspec.package.metadata
        $dependencies = $metadata.SelectSingleNode("*[local-name()='dependencies']")
        if ($null -eq $dependencies)
        {
            $dependencies = $nuspec.CreateElement('dependencies', $namespaceUri)
            $null = $metadata.AppendChild($dependencies)
        }

        $entries = @{}
        foreach ($entry in $dependencies.SelectNodes("*[local-name()='dependency']"))
        {
            $entries[$entry.id] = $entry
        }
        foreach ($module in $ModuleList)
        {
            if (-not $entries.ContainsKey($module.ModuleName))
            {
                $entry = $nuspec.CreateElement('dependency', $namespaceUri)
                $entry.SetAttribute('id', $module.ModuleName)
                $entries[$module.ModuleName] = $dependencies.AppendChild($entry)
            }
            # A bare NuGet version means "at least", but the loaders require this exact version.
            $entries[$module.ModuleName].SetAttribute('version', "[$($module.ModuleVersion)]")
        }
        $nuspec.Save($nuspecPath)

        $repacked = Join-Path $extractRoot 'updated.nupkg'
        [IO.Compression.ZipFile]::CreateFromDirectory($contents, $repacked)
        Move-Item -LiteralPath $repacked -Destination $PackagePath -Force
    }
    finally
    {
        Remove-Item -Path $extractRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Get-PackageModuleVersion
{
    param([string]$Value)

    $version = $Value -as [version]
    if ($null -eq $version)
    {
        throw 'Invalid or missing ModuleVersion in PowerShell package definition.'
    }
    return $version.ToString()
}

function Resolve-ModuleDependency
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$ModuleName,

        [Parameter(Mandatory = $true)]
        [string]$ManifestDirectory,

        [Parameter(Mandatory = $true)]
        [System.Collections.Generic.Dictionary[string,string]]$SourceModules
    )

    # A bare name means a sibling module directory; a path points at the manifest itself.
    if ($ModuleName -notmatch '[\\/]')
    {
        $ModuleName = Join-Path (Split-Path $ManifestDirectory -Parent) $ModuleName "$ModuleName.psd1"
    }

    $dependencyPath = $ModuleName
    if (-not [System.IO.Path]::IsPathRooted($dependencyPath))
    {
        $dependencyPath = Join-Path $ManifestDirectory $dependencyPath
    }

    $dependencyPath = [System.IO.Path]::GetFullPath($dependencyPath)
    if (-not $SourceModules.ContainsKey($dependencyPath))
    {
        throw 'Required module must refer to a manifest in the package source tree.'
    }

    return $SourceModules[$dependencyPath]
}

function Assert-InstalledModuleImport
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$PwshPath,

        [Parameter(Mandatory = $true)]
        [string]$InstallRoot,

        [Parameter(Mandatory = $true)]
        [pscustomobject]$Definition
    )

    & $PwshPath -NoProfile -Command {
        param($InstallRoot, $ModuleName, $ExpectedJson)
        $ErrorActionPreference = 'Stop'

        $separator = [System.IO.Path]::PathSeparator
        $env:PSModulePath = "$InstallRoot$separator$env:PSModulePath"
        $expectedCmdlets = @($ExpectedJson | ConvertFrom-Json)
        $loadedModule = Import-Module -Name $ModuleName -Force -PassThru -Verbose -ErrorAction Stop
        $exportedCmdlets = @($loadedModule.ExportedCommands.Keys)

        $unexpectedCmdlets = @($exportedCmdlets | Where-Object { $expectedCmdlets -notcontains $_ })
        if ($unexpectedCmdlets.Count -gt 0)
        {
            throw "$ModuleName exported unexpected cmdlets: $($unexpectedCmdlets -join ', ')"
        }

        foreach ($cmdlet in $expectedCmdlets)
        {
            if ($exportedCmdlets -notcontains $cmdlet)
            {
                throw "$ModuleName did not export expected cmdlet '$cmdlet'. Exported: $($exportedCmdlets -join ', ')"
            }
        }

        Write-Host "Imported $ModuleName from local repository install root: $($loadedModule.Path)"
        Write-Host "Validated $ModuleName cmdlets: $($expectedCmdlets -join ', ')"
    } -Args $InstallRoot, $Definition.PackageName, (ConvertTo-Json -InputObject @($Definition.CmdletsToExport) -Compress)

    if ($LASTEXITCODE -ne 0)
    {
        throw "$($Definition.PackageName) local repository import validation failed (exit $LASTEXITCODE)."
    }
}

$resolvedArtifactsRoot = (Resolve-Path -Path $ArtifactsRoot).Path
if (-not $SourcePsRoot)
{
    $repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
    $SourcePsRoot = Join-Path $repoRoot 'src/PS'
}
$resolvedSourcePsRoot = (Resolve-Path -Path $SourcePsRoot).Path

if (-not $OutputRoot)
{
    $OutputRoot = Join-Path $resolvedArtifactsRoot 'PSGallery'
}

$resolvedOutputRoot = [System.IO.Path]::GetFullPath($OutputRoot)
$modulesRoot = Join-Path $resolvedOutputRoot 'modules'
$repositoryRoot = Join-Path $resolvedOutputRoot 'local-repo'
$installRoot = Join-Path $resolvedOutputRoot 'installed-modules'

$manifests = @(Get-ChildItem -LiteralPath $resolvedSourcePsRoot -Filter '*.psd1' -File -Recurse |
    Sort-Object -Property @{ Expression = { if ($_.BaseName -eq 'Accounts') { 0 } elseif ($_.BaseName -eq 'Az') { 2 } else { 1 } } }, FullName)
if ($manifests.Count -eq 0)
{
    throw 'No PowerShell source module manifests were found.'
}

# Resolve dependencies only to validated manifests in this build.
$pathComparer = if ($IsWindows) { [StringComparer]::OrdinalIgnoreCase } else { [StringComparer]::Ordinal }
$sourceModules = [System.Collections.Generic.Dictionary[string,string]]::new($pathComparer)
$sourceData = @{}
foreach ($manifest in $manifests)
{
    if ($manifest.BaseName -cnotmatch '\A[A-Za-z][A-Za-z0-9]*(?:[._-][A-Za-z0-9]+)*\z')
    {
        throw 'Invalid PowerShell source module name.'
    }
    if ($sourceData.ContainsKey($manifest.BaseName))
    {
        throw "Duplicate PowerShell source module name: $($manifest.BaseName)"
    }
    $sourceModules.Add($manifest.FullName, $manifest.BaseName)
    $data = Import-PowerShellDataFile -LiteralPath $manifest.FullName
    $data.ModuleVersion = Get-PackageModuleVersion -Value $data.ModuleVersion
    $sourceData[$manifest.BaseName] = $data
}

$packageDefinitions = $manifests |
    ForEach-Object {
        $sourceModule = $_.BaseName
        $manifestData = $sourceData[$sourceModule]
        $manifestDirectory = Split-Path -Parent $_.FullName

        foreach ($cmdlet in $manifestData.CmdletsToExport)
        {
            if ($cmdlet -isnot [string] -or $cmdlet -cnotmatch '\A[A-Za-z][A-Za-z0-9]*-[A-Za-z][A-Za-z0-9]*\z')
            {
                throw "Invalid CmdletsToExport entry for '$sourceModule'."
            }
        }

        $dependencyNames = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $moduleList = @(
            foreach ($requiredModule in $manifestData.RequiredModules)
            {
                if ($requiredModule.ModuleName -isnot [string] -or [string]::IsNullOrWhiteSpace($requiredModule.ModuleName))
                {
                    throw "Invalid RequiredModules entry for '$sourceModule'."
                }
                $dependencySourceModule = Resolve-ModuleDependency -ModuleName $requiredModule.ModuleName -ManifestDirectory $manifestDirectory -SourceModules $sourceModules
                if (-not $dependencyNames.Add($dependencySourceModule))
                {
                    throw "Duplicate dependency '$dependencySourceModule' for '$sourceModule'."
                }
                $requiredVersion = Get-PackageModuleVersion -Value $requiredModule.ModuleVersion
                $sourceVersion = $sourceData[$dependencySourceModule].ModuleVersion
                if ($requiredVersion -ne $sourceVersion)
                {
                    throw "Module '$sourceModule' requires '$dependencySourceModule' version $requiredVersion but this build packages $sourceVersion."
                }
                @{
                    ModuleName = Get-AzPackageName -SourceModule $dependencySourceModule
                    ModuleVersion = $requiredVersion
                }
            }
        )

        if ($sourceModule -notin 'Accounts', 'Az' -and $moduleList.Count -eq 0)
        {
            throw "Module '$sourceModule' does not declare a required source module dependency."
        }

        [pscustomobject]@{
            SourceModule = $sourceModule
            PackageName = Get-AzPackageName -SourceModule $sourceModule
            Version = $manifestData.ModuleVersion
            CmdletsToExport = [string[]]@($manifestData.CmdletsToExport)
            Guid = [string]$manifestData.Guid
            ModuleList = $moduleList
            IsRollup = $sourceModule -eq 'Az'
        }
    }

Remove-Item -Path $modulesRoot, $repositoryRoot, $installRoot -Recurse -Force -ErrorAction SilentlyContinue
$null = New-Item -ItemType Directory -Path $modulesRoot, $repositoryRoot, $installRoot -Force

$coreAssemblies = Get-ChildItem -Path (Join-Path $resolvedArtifactsRoot 'Core') -Filter '*.dll' -File |
    Sort-Object -Property Name |
    Select-Object -ExpandProperty Name

# Index once, retaining the last path in the original full-name sort order.
$extensionPackages = @{}
Get-ChildItem -LiteralPath $resolvedArtifactsRoot -Filter 'azcli.extensions.*.nupkg' -File -Recurse |
    Sort-Object -Property FullName |
    ForEach-Object {
        if ($_.BaseName -match '^azcli\.extensions\.(?<Name>.+?)\.\d+(?:\.\d+){1,3}(?:[-+].*)?$')
        {
            $extensionPackages[$Matches.Name] = $_.FullName
        }
    }

foreach ($definition in $packageDefinitions)
{
    $moduleRoot = New-AzModulePackage -Definition $definition -ArtifactsRoot $resolvedArtifactsRoot `
        -SourcePsRoot $resolvedSourcePsRoot -ModulesRoot $modulesRoot -CoreAssemblies $coreAssemblies `
        -ExtensionPackages $extensionPackages
    Write-AzPackageManifest -Definition $definition -ModuleRoot $moduleRoot -CoreAssemblies $coreAssemblies
    Write-Host "Created $($definition.PackageName) module folder: $moduleRoot"
}

$existingRepository = Get-PSRepository -Name $RepositoryName -ErrorAction SilentlyContinue
if ($existingRepository)
{
    Unregister-PSRepository -Name $RepositoryName
}

try
{
    Register-PSRepository -Name $RepositoryName -SourceLocation $repositoryRoot -PublishLocation $repositoryRoot -InstallationPolicy Trusted -PackageManagementProvider NuGet

    foreach ($definition in $packageDefinitions)
    {
        Publish-Module -Path (Join-Path $modulesRoot $definition.PackageName) -Repository $RepositoryName -Force
    }

    foreach ($definition in $packageDefinitions)
    {
        $packagePath = Join-Path $repositoryRoot "$($definition.PackageName).$($definition.Version).nupkg"
        if (-not (Test-Path -LiteralPath $packagePath -PathType Leaf))
        {
            throw "$($definition.PackageName) package was not published to local repository: $repositoryRoot"
        }

        if ($definition.ModuleList.Count -gt 0)
        {
            $moduleRoot = Join-Path $modulesRoot $definition.PackageName
            Write-AzPackageManifest -Definition $definition -ModuleRoot $moduleRoot -CoreAssemblies $coreAssemblies -IncludeModuleList
            Update-NupkgMetadata -PackagePath $packagePath -ModuleList $definition.ModuleList `
                -ManifestPath (Join-Path $moduleRoot "$($definition.PackageName).psd1")
        }

        Write-Host "Published $($definition.PackageName) package: $packagePath"
    }

    if (-not $SkipInstallValidation)
    {
        foreach ($definition in $packageDefinitions)
        {
            Save-Module -Name $definition.PackageName -Repository $RepositoryName -Path $installRoot -Force
            Assert-InstalledModuleImport -PwshPath $PwshPath -InstallRoot $installRoot -Definition $definition
        }
    }
}
finally
{
    Unregister-PSRepository -Name $RepositoryName -ErrorAction SilentlyContinue
}

Write-Host "Published Az module packages to local repository: $repositoryRoot"
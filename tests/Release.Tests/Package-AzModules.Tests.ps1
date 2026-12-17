Describe 'Az module packaging' {
    BeforeAll {
        $packager = Join-Path $PSScriptRoot '../../devops/scripts/packaging/powershell/package_az_modules.ps1'
        $validator = Join-Path (Split-Path $packager) 'validate_ps_modules.ps1'

        # Exercise the real staging and repacking code without registering a gallery or loading binaries.
        function Get-PSRepository {}
        function Register-PSRepository {}
        function Unregister-PSRepository {}
        function Publish-Module {
            param($Path)
            $name = Split-Path $Path -Leaf
            $stagedManifest = Import-PowerShellDataFile -LiteralPath "$Path/$name.psd1"
            $stagedManifest.ModuleList | Should -BeNullOrEmpty
            $staging = Join-Path $TestDrive "publish-$name"
            Copy-Item -LiteralPath $Path -Destination $staging -Recurse
            Set-Content -LiteralPath "$staging/$name.nuspec" -Value '<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>Fixture</id><dependencies /></metadata></package>'
            [IO.Compression.ZipFile]::CreateFromDirectory($staging, "$outputRoot/local-repo/$name.1.2.3.nupkg")
        }

        function Invoke-FixtureLoader {
            param($Directory, $Name, [hashtable]$Loaded = @{})

            # Run the packaged loader in a child scope where binary loads are recorded, not executed.
            function Get-Module {
                param($Name)
                if ($Loaded.ContainsKey($Name)) { [pscustomobject]@{ Version = [version]$Loaded[$Name] } }
            }
            function Import-Module {
                param($Name, $RequiredVersion, [switch]$Global, $Scope)
                if ($RequiredVersion) {
                    if (-not $Global -and $Scope -ne 'Global') { throw 'Expected a global module import.' }
                    "Import $Name $RequiredVersion"
                } else {
                    "Binary $(Split-Path $Name -Leaf)"
                }
            }
            function Add-Type { param($Path) "Extension $(Split-Path $Path -Leaf)" }
            function Export-ModuleMember { param($Cmdlet) "Export $($Cmdlet -join ',')" }
            Copy-Item -LiteralPath "$Directory/$Name.psm1" -Destination "$Directory/$Name.ps1" -Force
            & "$Directory/$Name.ps1"
        }
    }

    BeforeEach {
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $source = Join-Path $root 'source'
        $artifacts = Join-Path $root 'artifacts'
        $outputRoot = Join-Path $root 'output'
        $options = @{ SourcePsRoot = $source; ArtifactsRoot = $artifacts; OutputRoot = $outputRoot; SkipInstallValidation = $true }
        New-Item -ItemType Directory -Path "$artifacts/Core", "$source/Accounts", "$source/Compute", "$source/Az" -Force | Out-Null
        $metadata = "ModuleVersion = '1.2.3'; GUID = '$([guid]::NewGuid())'"
        Set-Content "$source/Accounts/Accounts.psd1" "@{ $metadata; CmdletsToExport = @('Get-AzAccount') }"
        Set-Content "$source/Compute/Compute.psd1" "@{ $metadata; CmdletsToExport = @('Get-AzVM', 'Start-AzVM'); RequiredModules = @(@{ ModuleName = 'Accounts'; ModuleVersion = '1.2.3' }) }"
        Set-Content "$source/Az/Az.psd1" "@{ $metadata; RequiredModules = @(@{ ModuleName = 'Accounts'; ModuleVersion = '1.2.3' }, @{ ModuleName = '../Compute/Compute.psd1'; ModuleVersion = '1.2.3' }) }"
    }

    It 'packages new modules and loads every dependency in manifest order with exact versions' {
        New-Item -ItemType Directory -Path "$source/Insights" | Out-Null
        $accountsName = if ($IsWindows) { 'accounts' } else { 'Accounts' }
        $computePath = if ($IsWindows) { '../compute/COMPUTE.psd1' } else { '../Compute/Compute.psd1' }
        Set-Content "$source/Insights/Insights.psd1" "@{ $metadata; CmdletsToExport = @('Get-AzInsight'); RequiredModules = @(@{ ModuleName = '$accountsName'; ModuleVersion = '1.2.3' }, @{ ModuleName = '$computePath'; ModuleVersion = '1.2.3' }) }"
        Set-Content "$source/Az/Az.psd1" "@{ $metadata; RequiredModules = @(@{ ModuleName = 'Accounts'; ModuleVersion = '1.2.3' }, @{ ModuleName = '../Compute/Compute.psd1'; ModuleVersion = '1.2.3' }, @{ ModuleName = 'Insights'; ModuleVersion = '1.2.3' }) }"
        Set-Content "$artifacts/Core/Fixture.dll" 'fixture'
        foreach ($name in 'Accounts', 'Compute', 'Insights') {
            $ext = Join-Path $TestDrive "extension-$name"
            New-Item -ItemType Directory -Path "$ext/lib/net10.0", "$source/$name/en-US" -Force | Out-Null
            Set-Content "$ext/lib/net10.0/Microsoft.Azure.Azclips.Extensions.$name.dll" 'fixture'
            [IO.Compression.ZipFile]::CreateFromDirectory($ext, "$artifacts/azcli.extensions.$($name.ToLowerInvariant()).1.2.3.nupkg")
            Set-Content "$artifacts/Microsoft.Azure.Azclips.Cmdlets.$name.dll" 'fixture'
            Set-Content "$source/$name/en-US/Microsoft.Azure.Azclips.Cmdlets.$name.dll-Help.xml" '<helpItems />'
        }
        & $packager @options

        foreach ($name in 'Az.Accounts', 'Az.Compute', 'Az.Insights', 'Az') {
            $unpacked = Join-Path $TestDrive "unpacked-$name"
            [IO.Compression.ZipFile]::ExtractToDirectory("$outputRoot/local-repo/$name.1.2.3.nupkg", $unpacked)
            $manifest = Import-PowerShellDataFile -LiteralPath "$unpacked/$name.psd1"
            $template = if ($name -eq 'Az') { 'Az.Rollup.psm1' } else { 'Az.Module.psm1' }
            Get-Content "$unpacked/$name.psm1" -Raw | Should -BeExactly (Get-Content "$(Split-Path $packager)/templates/$template" -Raw)
            Get-Content "$unpacked/$name.psd1" -Raw | Should -BeExactly (Get-Content "$outputRoot/modules/$name/$name.psd1" -Raw)
            [xml]$nuspec = Get-Content -LiteralPath "$unpacked/$name.nuspec" -Raw
            foreach ($dep in $manifest.ModuleList) {
                $entry = @($nuspec.package.metadata.dependencies.dependency | Where-Object id -eq $dep.ModuleName)
                $entry.Count | Should -Be 1
                $entry[0].version | Should -BeExactly "[$($dep.ModuleVersion)]"
            }
        }

        $accounts = "$TestDrive/unpacked-Az.Accounts"
        $compute = "$TestDrive/unpacked-Az.Compute"
        $insights = "$TestDrive/unpacked-Az.Insights"
        Invoke-FixtureLoader $accounts 'Az.Accounts' | Should -Be @('Binary Microsoft.Azure.Azclips.Cmdlets.Accounts.dll', 'Export Get-AzAccount')
        Invoke-FixtureLoader "$TestDrive/unpacked-Az" 'Az' | Should -Be @('Import Az.Accounts 1.2.3', 'Import Az.Compute 1.2.3', 'Import Az.Insights 1.2.3')
        $leaf = @('Extension Microsoft.Azure.Azclips.Extensions.Compute.dll', 'Binary Microsoft.Azure.Azclips.Cmdlets.Compute.dll', 'Export Get-AzVM,Start-AzVM')
        Invoke-FixtureLoader $compute 'Az.Compute' | Should -Be (@('Import Az.Accounts 1.2.3') + $leaf)
        Invoke-FixtureLoader $compute 'Az.Compute' -Loaded @{ 'Az.Accounts' = '1.2.3' } | Should -Be $leaf
        $insightsLeaf = @('Extension Microsoft.Azure.Azclips.Extensions.Insights.dll', 'Binary Microsoft.Azure.Azclips.Cmdlets.Insights.dll', 'Export Get-AzInsight')
        Invoke-FixtureLoader $insights 'Az.Insights' | Should -Be (@('Import Az.Accounts 1.2.3', 'Import Az.Compute 1.2.3') + $insightsLeaf)
        Invoke-FixtureLoader $insights 'Az.Insights' -Loaded @{ 'Az.Accounts' = '1.2.3' } | Should -Be (@('Import Az.Compute 1.2.3') + $insightsLeaf)
        { Invoke-FixtureLoader $insights 'Az.Insights' -Loaded @{ 'Az.Compute' = '1.2.2' } } | Should -Throw '*requires Az.Compute version 1.2.3*'
    }

    It 'validates every discovered non-rollup module by default and honors an explicit selection' {
        New-Item -ItemType Directory -Path "$source/Insights" | Out-Null
        Set-Content "$source/Insights/Insights.psd1" "@{ $metadata; CmdletsToExport = @('Get-AzInsight') }"
        foreach ($name in 'Accounts', 'Compute', 'Insights') {
            New-Item -ItemType Directory -Path "$artifacts/PS/$name", "$source/$name/help" -Force | Out-Null
            Set-Content "$artifacts/PS/$name/$name.psd1" "@{ $metadata; RootModule = '$name.psm1'; CmdletsToExport = @('Get-AzFixture'); FunctionsToExport = @('Get-AzFixture') }"
            Set-Content "$artifacts/PS/$name/$name.psm1" 'function Get-AzFixture {}'
            Set-Content "$source/$name/help/Get-AzFixture.md" 'fixture'
        }
        & $validator -ArtifactsRoot $artifacts -SourcePsRoot $source
        Remove-Item -LiteralPath "$artifacts/PS/Insights/Insights.psd1"
        { & $validator -ArtifactsRoot $artifacts -SourcePsRoot $source } | Should -Throw '*Missing staged module manifest*Insights*'
        & $validator -ArtifactsRoot $artifacts -SourcePsRoot $source -Module Compute
        { & $validator -ArtifactsRoot $artifacts -SourcePsRoot $source -Module Unknown } | Should -Throw '*Unknown PowerShell module*'
    }

    It 'rejects <Case> before touching staged packages' -ForEach @(
        @{ Case = 'invalid source name'; Message = '*Invalid PowerShell source module name*' }
        @{ Case = 'duplicate module'; Message = '*Duplicate PowerShell source module name*' }
        @{ Case = 'duplicate dependency'; Message = '*Duplicate dependency*' }
        @{ Case = 'invalid dependency version'; Message = '*Invalid or missing ModuleVersion*' }
        @{ Case = 'mismatched dependency version'; Message = '*requires*Accounts*version 1.2.2 but this build packages 1.2.3*' }
        @{ Case = 'invalid cmdlet name'; Message = '*Invalid CmdletsToExport*' }
        @{ Case = 'external manifest'; Message = '*manifest in the package source tree*' }
    ) {
        New-Item -ItemType Directory -Path "$outputRoot/modules" -Force | Out-Null
        Set-Content "$outputRoot/modules/existing.txt" 'preserved'
        switch ($Case) {
            'invalid source name' { Set-Content "$source/Not A Module.psd1" "@{ $metadata }" }
            'duplicate module' { Set-Content "$source/compute.psd1" "@{ $metadata }" }
            'duplicate dependency' {
                Set-Content "$source/Az/Az.psd1" "@{ $metadata; RequiredModules = @(@{ ModuleName = 'Accounts'; ModuleVersion = '1.2.3' }, @{ ModuleName = '../Accounts/Accounts.psd1'; ModuleVersion = '1.2.3' }) }"
            }
            'invalid cmdlet name' {
                Set-Content "$source/Accounts/Accounts.psd1" "@{ $metadata; CmdletsToExport = @(`"Get-Owner$([char]0x2019)sVM`") }"
            }
            'invalid dependency version' {
                Set-Content "$source/Az/Az.psd1" "@{ $metadata; RequiredModules = @(@{ ModuleName = 'Accounts'; ModuleVersion = '1.2.preview' }) }"
            }
            'mismatched dependency version' {
                Set-Content "$source/Compute/Compute.psd1" "@{ $metadata; RequiredModules = @(@{ ModuleName = 'Accounts'; ModuleVersion = '1.2.2' }) }"
            }
            'external manifest' {
                Set-Content "$root/Other.psd1" "@{ $metadata }"
                Set-Content "$source/Az/Az.psd1" "@{ $metadata; RequiredModules = @(@{ ModuleName = '../../Other.psd1'; ModuleVersion = '1.2.3' }) }"
            }
        }
        { & $packager @options } | Should -Throw -ExpectedMessage $Message
        Get-Content "$outputRoot/modules/existing.txt" | Should -Be 'preserved'
    }
}

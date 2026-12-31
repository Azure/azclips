BeforeAll {
    $signing = Join-Path $PSScriptRoot '../../devops/scripts/packaging/signing'
    $digest = Join-Path $signing 'get_signing_input_digest.ps1'
    $originalDigest = $env:SIGNING_INPUT_DIGEST

    function New-TestPackage([string]$Name, [string]$Dll) {
        $archive = [IO.Compression.ZipFile]::Open((Join-Path $options.UnsignedRoot $Name), 'Create')
        try {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $fixture, "bin/$Dll") | Out-Null
        }
        finally {
            $archive.Dispose()
        }
    }
}

AfterAll {
    $env:SIGNING_INPUT_DIGEST = $originalDigest
}

Describe 'Signing preparation' {
    BeforeEach {
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $options = @{
            UnsignedRoot = Join-Path $root 'unsigned'
            WorkingRoot = Join-Path $root 'work'
            ReleaseRoot = Join-Path $root 'release'
            SourceArtifactSource = 'current'
        }
        New-Item -ItemType Directory -Path $options.UnsignedRoot | Out-Null
        $fixture = Join-Path $root 'fixture.dll'
        [IO.File]::WriteAllText($fixture, 'fixture dependency')
        $prepare = Join-Path $signing 'prepare_signing_inputs.ps1'
        $env:SIGNING_INPUT_DIGEST = $null
    }

    It 'accepts the original package set independently of producer enumeration order' {
        New-TestPackage 'Az.One.1.0.0.nupkg' 'Core.One.dll'
        New-TestPackage 'Az.Two.1.0.0.nupkg' 'Core.Two.dll'
        $env:SIGNING_INPUT_DIGEST = & $digest -Files (Get-ChildItem $options.UnsignedRoot | Sort-Object Name -Descending)
        & $prepare @options
        @(Get-ChildItem (Join-Path $options.WorkingRoot 'nupkg-extracted') -Recurse -File).Count | Should -Be 2
    }

    It 'rejects different producer files with the same flattened name' {
        New-TestPackage 'Az.One.nupkg' 'Core.One.dll'
        $other = New-Item -ItemType Directory -Path (Join-Path $options.UnsignedRoot 'other')
        Copy-Item $fixture -Destination (Join-Path $other.FullName 'Az.One.nupkg')
        { & $digest -Files (Get-ChildItem $options.UnsignedRoot -Recurse -File) } | Should -Throw '*duplicate*'
    }

    It 'rejects <change> before extracting any archive' -ForEach @(
        @{ change = 'missing digest' }
        @{ change = 'changed content' }
        @{ change = 'renamed input' }
        @{ change = 'added input' }
        @{ change = 'missing input' }
    ) {
        New-TestPackage 'azcli-win-x64.zip' 'az.dll'
        New-TestPackage 'azcli-win-arm64.zip' 'az.dll'
        $env:SIGNING_INPUT_DIGEST = & $digest -Files (Get-ChildItem $options.UnsignedRoot)
        $file = Join-Path $options.UnsignedRoot 'azcli-win-x64.zip'
        switch ($change) {
            'missing digest' { $env:SIGNING_INPUT_DIGEST = $null }
            'changed content' { [IO.File]::AppendAllText($file, 'change') }
            'renamed input' { Rename-Item $file 'azcli-lean-win-x64.zip' }
            'added input' { New-TestPackage 'extra-x64.zip' 'az.dll' }
            'missing input' { Remove-Item -LiteralPath $file }
        }
        { & $prepare @options } | Should -Throw '*Finalize*'
        @(Get-ChildItem (Join-Path $options.WorkingRoot 'windows-extracted')).Count | Should -Be 0
    }

    Context 'Third-party co-signing on a selected beta run' {
        BeforeEach {
            $options.SourceArtifactSource = 'specific'
            $options.EnableNonAzclipsDllSigning = 'true'
            $prepare = Join-Path $root 'prepare_signing_inputs.ps1'
            Copy-Item (Join-Path $signing 'prepare_signing_inputs.ps1'), (Join-Path $signing 'signing_common.ps1') -Destination $root
            @{ 'Example.dll' = (Get-FileHash -LiteralPath $fixture).Hash } |
                ConvertTo-Json | Set-Content (Join-Path $root 'third-party-signing.json')
            function Get-AuthenticodeSignature([string]$LiteralPath) {
                if (-not (Test-Path -LiteralPath $LiteralPath -PathType Leaf)) { throw 'Missing fixture' }
                [pscustomobject]@{ Status = $status }
            }
            $status = 'NotSigned'
        }

        It 'only stages approved unsigned dependencies, not first-party agent assemblies' {
            New-TestPackage 'azcli-win-x64.zip' 'Azclips.Agent.Tools.dll'
            New-TestPackage 'Az.One.nupkg' 'Example.dll'
            & $prepare @options
            $staged = @(Get-ChildItem (Join-Path $options.WorkingRoot 'thirdparty') -File)
            $staged.Count | Should -Be 1
            $staged[0].Name | Should -BeLike '*_Example.dll'
        }

        It 'leaves valid vendor signatures alone' {
            $status = 'Valid'
            New-TestPackage 'Az.One.nupkg' 'Vendor.dll'
            & $prepare @options
            @(Get-ChildItem (Join-Path $options.WorkingRoot 'thirdparty')).Count | Should -Be 0
        }

        It 'checks deeply nested dependencies through a short copy and removes it' {
            . (Join-Path $signing 'signing_common.ps1')
            $deep = Join-Path $options.WorkingRoot ('x' * 115) ('y' * 115)
            New-Item -ItemType Directory -Path $deep -Force | Out-Null
            $file = Copy-Item $fixture -Destination $deep -PassThru
            function Get-AuthenticodeSignature([string]$LiteralPath) {
                $LiteralPath.Length | Should -BeLessThan 260
                [IO.File]::ReadAllText($LiteralPath) | Should -Be 'fixture dependency'
                [pscustomobject]@{ Status = 'Valid' }
            }
            (Get-PayloadSignature -File $file -WorkingRoot $options.WorkingRoot).Status | Should -Be 'Valid'
            @(Get-ChildItem $options.WorkingRoot -File).Count | Should -Be 0
        }

        It 'rejects <problem> even if the other policy checks pass' -ForEach @(
            @{ problem = 'unknown name'; file = 'Other.dll'; errorText = '*not approved*' }
            @{ problem = 'different bytes'; file = 'Example.dll'; errorText = '*not approved*' }
            @{ problem = 'invalid signature'; file = 'Example.dll'; errorText = '*invalid or unverifiable*' }
        ) {
            if ($problem -eq 'different bytes') { [IO.File]::AppendAllText($fixture, 'change') }
            if ($problem -eq 'invalid signature') { $status = 'HashMismatch' }
            New-TestPackage 'Az.One.nupkg' $file
            { & $prepare @options } | Should -Throw $errorText
            @(Get-ChildItem (Join-Path $options.WorkingRoot 'thirdparty')).Count | Should -Be 0
        }
    }
}

BeforeAll {
    $verify = Join-Path $PSScriptRoot '../../devops/scripts/packaging/signing/verify_signed_outputs.ps1'
}

Describe 'Signed output strong-name policy' {
    BeforeEach {
        $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $windows = New-Item -ItemType Directory -Path (Join-Path $root 'windows-extracted')
        $packages = New-Item -ItemType Directory -Path (Join-Path $root 'nupkg-extracted')
    }

    It 'does not require the Windows SDK when strong-name checks are disabled' {
        { & $verify -WorkingRoot $root } | Should -Not -Throw
    }

    It 'fails closed without the verification tool' {
        Mock Test-Path { $false } -ParameterFilter { $LiteralPath -like '*sn.exe' }
        { & $verify -WorkingRoot $root -RequireStrongName $true } |
            Should -Throw '*Strong-name verification*'
    }

    Context 'Windows SDK verification' -Skip:(-not $IsWindows) {
        BeforeEach {
            $source = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\System.Xml.dll'
            $options = @{
                WorkingRoot = $root
                RequireStrongName = $true
                ExpectedStrongNameToken = 'b77a5c561934e089'
            }
            Copy-Item -LiteralPath $source -Destination (Join-Path $windows.FullName 'az.dll')
            $module = Join-Path $packages.FullName 'Core.Test.dll'
            Copy-Item -LiteralPath $source -Destination $module
        }

        It 'verifies signed DLLs from both signing trees' {
            $messages = & $verify @options 6>&1
            ($messages | Out-String) | Should -Match 'strong-name verified: 2'
        }

        It 'rejects a corrupted package DLL even alongside a valid Windows DLL' {
            $bytes = [IO.File]::ReadAllBytes($module)
            $bytes[1024] = $bytes[1024] -bxor 1
            [IO.File]::WriteAllBytes($module, $bytes)
            [Reflection.AssemblyName]::GetAssemblyName($module).FullName |
                Should -Be ([Reflection.AssemblyName]::GetAssemblyName($source).FullName)

            { & $verify @options } | Should -Throw '*Signed output verification failed*'
        }

        It 'still rejects a valid signature from an unexpected key' {
            $options.ExpectedStrongNameToken = '31bf3856ad364e35'
            { & $verify @options } | Should -Throw '*Signed output verification failed*'
        }
    }
}

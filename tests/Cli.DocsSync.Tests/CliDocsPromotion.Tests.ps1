BeforeAll {
    $script:PromotionScript = (Resolve-Path "$PSScriptRoot/../../build/Invoke-CliDocsPromotion.ps1").Path
    $script:SharedPromotionScript = (Resolve-Path "$PSScriptRoot/../../build/Invoke-DocsPromotion.ps1").Path
    function gh { throw 'Unexpected GitHub invocation' }
}

Describe 'Preview docs promotion' {
    BeforeEach {
        $script:Root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $work = Join-Path $script:Root 'work'
        $script:Remote = Join-Path $script:Root 'target.git'
        $script:Fork = Join-Path $script:Root 'fork.git'
        New-Item -ItemType Directory -Force -Path (Join-Path $work 'docs-ref-autogen/preview-version/latest'), (Join-Path $work 'docs-ref-conceptual/preview-version'), (Join-Path $work 'azps-preview/Az.Config'), (Join-Path $work 'docs-conceptual/azps-preview'), (Join-Path $work 'mapping'), (Join-Path $work '.github') | Out-Null
        git -C $work init --quiet --initial-branch=live
        git -C $work config user.name Test
        git -C $work config user.email test@example.com
        Set-Content (Join-Path $work 'docs-ref-autogen/preview-version/latest/a.yml') 'old'
        Set-Content (Join-Path $work 'docs-ref-autogen/preview-version/latest/removed.yml') 'old'
        Set-Content (Join-Path $work 'docs-ref-conceptual/preview-version/a.md') 'old'
        Set-Content (Join-Path $work 'azps-preview/Az.Config/removed.md') 'old'
        Set-Content (Join-Path $work 'azps-preview/Az.Config/retained.md') 'same'
        Set-Content (Join-Path $work 'docs-conceptual/azps-preview/a.md') 'old'
        Set-Content (Join-Path $work 'mapping/az-groupMapping-preview.json') 'old'
        Set-Content (Join-Path $work 'mapping/unrelated.json') 'old'
        Set-Content (Join-Path $work '.github/PULL_REQUEST_TEMPLATE.md') "# PR Summary`n`n## PR Checklist"
        Set-Content (Join-Path $work 'unrelated.txt') 'old'
        git -C $work add --all
        git -C $work commit --quiet -m base
        $script:Base = (git -C $work rev-parse HEAD).Trim()
        git -C $work switch --quiet -c main
        Set-Content (Join-Path $work 'docs-ref-autogen/preview-version/latest/a.yml') 'new'
        Remove-Item -LiteralPath (Join-Path $work 'docs-ref-autogen/preview-version/latest/removed.yml')
        Set-Content (Join-Path $work 'docs-ref-conceptual/preview-version/a.md') 'new'
        Remove-Item -LiteralPath (Join-Path $work 'azps-preview/Az.Config/removed.md')
        Set-Content (Join-Path $work 'docs-conceptual/azps-preview/a.md') 'new'
        Set-Content (Join-Path $work 'mapping/az-groupMapping-preview.json') 'new'
        Set-Content (Join-Path $work 'mapping/unrelated.json') 'new'
        Set-Content (Join-Path $work 'unrelated.txt') 'new'
        git -C $work add --all
        git -C $work commit --quiet -m source
        $script:Source = (git -C $work rev-parse HEAD).Trim()
        $global:PromotionTestSource = $script:Source
        $global:PromotionTestBase = $script:Base
        $global:PromotionTestRemote = $script:Remote
        git -C $work switch --quiet live
        git clone --quiet --bare $work $script:Remote
        git clone --quiet --bare $work $script:Fork
        $script:Saved = @{}
        foreach ($name in 'TEMP', 'TMP', 'GH_TOKEN', 'GIT_CONFIG_COUNT', 'GIT_CONFIG_KEY_0', 'GIT_CONFIG_VALUE_0', 'GIT_CONFIG_KEY_1', 'GIT_CONFIG_VALUE_1', 'GIT_CONFIG_KEY_2', 'GIT_CONFIG_VALUE_2', 'GIT_CONFIG_KEY_3', 'GIT_CONFIG_VALUE_3') {
            $script:Saved[$name] = [Environment]::GetEnvironmentVariable($name)
        }
        $env:TEMP = $script:Root
        $env:TMP = $script:Root
        $env:GH_TOKEN = 'fixture-token'
        $env:GIT_CONFIG_COUNT = '4'
        $env:GIT_CONFIG_KEY_0 = "url.$(([uri]$script:Remote).AbsoluteUri).insteadOf"
        $env:GIT_CONFIG_VALUE_0 = 'https://github.com/MicrosoftDocs/azure-docs-cli.git'
        $env:GIT_CONFIG_KEY_1 = "url.$(([uri]$script:Fork).AbsoluteUri).insteadOf"
        $env:GIT_CONFIG_VALUE_1 = 'https://github.com/azclibot/azure-docs-cli.git'
        $env:GIT_CONFIG_KEY_2 = "url.$(([uri]$script:Remote).AbsoluteUri).insteadOf"
        $env:GIT_CONFIG_VALUE_2 = 'https://github.com/MicrosoftDocs/azure-docs-powershell.git'
        $env:GIT_CONFIG_KEY_3 = "url.$(([uri]$script:Fork).AbsoluteUri).insteadOf"
        $env:GIT_CONFIG_VALUE_3 = 'https://github.com/azure-powershell-bot/azure-docs-powershell.git'
        Mock gh {
            $global:LASTEXITCODE = 0
            if ($args[0] -eq 'api' -and $args[1] -match '/commits/main') {
                $global:PromotionTestSource
            } elseif ($args[0] -eq 'api' -and $args[1] -match '/compare/') {
                @{ status = 'behind'; base = $global:PromotionTestBase } | ConvertTo-Json -Compress
            } elseif ($args[0] -eq 'api' -and $args[1] -match '/commits/live') {
                (git --git-dir $global:PromotionTestRemote rev-parse refs/heads/live).Trim()
            } elseif ($args[0] -eq 'pr' -and $args[1] -eq 'create') {
                $global:PromotionPrArgs = @($args)
                'https://github.com/MicrosoftDocs/azure-docs-cli/pull/43'
            } else { throw 'Unexpected GitHub invocation' }
        }
    }

    AfterEach {
        foreach ($name in $script:Saved.Keys) { [Environment]::SetEnvironmentVariable($name, $script:Saved[$name]) }
        Remove-Variable -Name PromotionPrArgs, PromotionTestSource, PromotionTestBase, PromotionTestRemote -Scope Global -ErrorAction SilentlyContinue
    }

    It 'promotes main preview folders with source PR context <Sync>' -ForEach @(@{ Sync = '42' }, @{ Sync = 'none' }) {
        $result = & $script:PromotionScript -PullRequestNumber $Sync
        $result | Should -Be '43'
        $global:PromotionPrArgs | Should -Not -Contain '--draft'
        $global:PromotionPrArgs | Should -Contain 'live'
        ($global:PromotionPrArgs -join ' ') | Should -Match ([regex]::Escape("from main at ``$script:Source``"))
        if ($Sync -eq 'none') {
            ($global:PromotionPrArgs -join ' ') | Should -Match 'sync reported no documentation changes'
        } else {
            ($global:PromotionPrArgs -join ' ') | Should -Match 'pull/42.*merge status was not checked'
        }
        Should -Invoke gh -Times 0 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'view' }
        $branch = (git --git-dir $script:Fork for-each-ref --format='%(refname:short)' refs/heads/azclips-cli-preview-promotion-*)
        $files = @(git --git-dir $script:Fork diff --name-only "live...$branch")
        $files | Should -Contain 'docs-ref-autogen/preview-version/latest/a.yml'
        $files | Should -Contain 'docs-ref-autogen/preview-version/latest/removed.yml'
        $files | Should -Contain 'docs-ref-conceptual/preview-version/a.md'
        $files | Should -Not -Contain 'unrelated.txt'
        $files.Count | Should -Be 3
    }

    It 'rejects an invalid source PR result' {
        { & $script:PromotionScript -PullRequestNumber 'invalid' } | Should -Throw '*valid source PR number or none*'
        Should -Invoke gh -Times 0 -Exactly
    }

    It 'does not create a PR when the source is already in live' {
        Mock gh {
            $global:LASTEXITCODE = 0
            if ($args[1] -match '/commits/main') {
                $global:PromotionTestSource
            } else {
                '{"status":"ahead","base":"0000000000000000000000000000000000000000"}'
            }
        }
        $output = & $script:PromotionScript -PullRequestNumber 42 6>&1
        ($output -join "`n") | Should -Match 'already in live'
        $output[-1] | Should -Be 'none'
        Should -Invoke gh -Times 0 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'create' }
    }

    It 'does not create a PR when preview content already matches live' {
        $global:PromotionTestSource = $script:Base
        $output = & $script:PromotionScript -PullRequestNumber none 6>&1
        ($output -join "`n") | Should -Match 'Preview content already matches live'
        $output[-1] | Should -Be 'none'
        Should -Invoke gh -Times 0 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'create' }
    }

    It 'rejects independent live preview changes' {
        $work = Join-Path $script:Root 'work'
        Set-Content (Join-Path $work 'docs-ref-autogen/preview-version/latest/a.yml') 'live edit'
        git -C $work add --all
        git -C $work commit --quiet -m 'live edit'
        git -C $work push --quiet $script:Remote live
        { & $script:PromotionScript -PullRequestNumber 42 } | Should -Throw '*independent changes*'
        Should -Invoke gh -Times 0 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'create' }
    }

    It 'promotes only PowerShell preview content and mapping from the bot fork' {
        Mock gh {
            $global:LASTEXITCODE = 0
            if ($args[0] -eq 'api' -and $args[1] -match '/commits/main') {
                $global:PromotionTestSource
            } elseif ($args[0] -eq 'api' -and $args[1] -match '/compare/') {
                @{ status = 'behind'; base = $global:PromotionTestBase } | ConvertTo-Json -Compress
            } elseif ($args[0] -eq 'api' -and $args[1] -match '/commits/live') {
                (git --git-dir $global:PromotionTestRemote rev-parse refs/heads/live).Trim()
            } elseif ($args[0] -eq 'pr' -and $args[1] -eq 'create') {
                $global:PromotionPrArgs = @($args)
                'https://github.com/MicrosoftDocs/azure-docs-powershell/pull/44'
            } else { throw 'Unexpected GitHub invocation' }
        }
        $result = & $script:SharedPromotionScript -Product PowerShell -PullRequestNumber none
        $result | Should -Be '44'
        $branch = (git --git-dir $script:Fork for-each-ref --format='%(refname:short)' refs/heads/azclips-ps-preview-promotion-*)
        $branch | Should -Not -BeNullOrEmpty
        $targetBranch = @(git --git-dir $script:Remote for-each-ref --format='%(refname:short)' refs/heads/azclips-ps-preview-promotion-*)
        $targetBranch.Count | Should -Be 0
        $files = @(git --git-dir $script:Fork diff --name-only "live...$branch")
        $files | Should -Contain 'azps-preview/Az.Config/removed.md'
        $files | Should -Contain 'docs-conceptual/azps-preview/a.md'
        $files | Should -Contain 'mapping/az-groupMapping-preview.json'
        $files | Should -Not -Contain 'mapping/unrelated.json'
        $files | Should -Not -Contain 'unrelated.txt'
        $files.Count | Should -Be 3
        $global:PromotionPrArgs | Should -Contain "azure-powershell-bot:$branch"
        $global:PromotionPrArgs | Should -Contain 'MicrosoftDocs/azure-docs-powershell'
        $global:PromotionPrArgs | Should -Contain 'live'
        $global:PromotionPrArgs | Should -Not -Contain '--draft'
        ($global:PromotionPrArgs -join ' ') | Should -Match 'sync reported no documentation changes'
    }

    It 'rejects an independent live PowerShell mapping change' {
        $work = Join-Path $script:Root 'work'
        Set-Content (Join-Path $work 'mapping/az-groupMapping-preview.json') 'live edit'
        git -C $work add --all
        git -C $work commit --quiet -m 'live mapping edit'
        git -C $work push --quiet $script:Remote live
        { & $script:SharedPromotionScript -Product PowerShell -PullRequestNumber 42 } | Should -Throw '*independent changes*'
        Should -Invoke gh -Times 0 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'create' }
    }

    It 'does not create a PowerShell promotion PR when preview content matches live' {
        $global:PromotionTestSource = $script:Base
        $output = & $script:SharedPromotionScript -Product PowerShell -PullRequestNumber none 6>&1
        ($output -join "`n") | Should -Match 'Preview content already matches live'
        $output[-1] | Should -Be 'none'
        Should -Invoke gh -Times 0 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'create' }
    }
}

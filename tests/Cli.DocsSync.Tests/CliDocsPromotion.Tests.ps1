BeforeAll {
    $script:BuildDir = (Resolve-Path "$PSScriptRoot/../../build").Path
    function gh { throw 'Unexpected GitHub invocation' }
}

Describe 'Preview docs promotion' {
    BeforeEach {
        $script:Root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $work = Join-Path $script:Root 'work'
        $script:Remote = Join-Path $script:Root 'target.git'
        $script:Fork = Join-Path $script:Root 'fork.git'
        $script:FixtureBuild = Join-Path $script:Root 'build'
        New-Item -ItemType Directory -Path $script:FixtureBuild -Force | Out-Null
        foreach ($fixtureFile in @('Invoke-CliDocsPromotion.ps1', 'Invoke-DocsPromotion.ps1', 'cli-docs-sync.config.json', 'ps-docs-sync.config.json')) {
            Copy-Item -LiteralPath (Join-Path $script:BuildDir $fixtureFile) -Destination $script:FixtureBuild
        }
        $script:PromotionScript = Join-Path $script:FixtureBuild 'Invoke-CliDocsPromotion.ps1'
        $script:SharedPromotionScript = Join-Path $script:FixtureBuild 'Invoke-DocsPromotion.ps1'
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
        $global:PromotionTestRepository = 'MicrosoftDocs/azure-docs-cli'
        $global:PromotionTestPrNumber = '43'
        $global:PromotionTestComparison = 'behind'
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
        $targetUri = [System.Uri]::new($script:Remote, [System.UriKind]::Absolute).AbsoluteUri
        $forkUri = [System.Uri]::new($script:Fork, [System.UriKind]::Absolute).AbsoluteUri
        $env:GIT_CONFIG_KEY_0 = "url.$targetUri.insteadOf"
        $env:GIT_CONFIG_VALUE_0 = 'https://github.com/MicrosoftDocs/azure-docs-cli.git'
        $env:GIT_CONFIG_KEY_1 = "url.$forkUri.insteadOf"
        $env:GIT_CONFIG_VALUE_1 = 'https://github.com/azclibot/azure-docs-cli.git'
        $env:GIT_CONFIG_KEY_2 = "url.$targetUri.insteadOf"
        $env:GIT_CONFIG_VALUE_2 = 'https://github.com/MicrosoftDocs/azure-docs-powershell.git'
        $env:GIT_CONFIG_KEY_3 = "url.$forkUri.insteadOf"
        $env:GIT_CONFIG_VALUE_3 = 'https://github.com/azure-powershell-bot/azure-docs-powershell.git'
        Mock gh {
            $global:LASTEXITCODE = 0
            if ($args[0] -eq 'api' -and $args[1] -match '/commits/main') {
                $global:PromotionTestSource
            } elseif ($args[0] -eq 'api' -and $args[1] -match '/compare/') {
                $global:PromotionTestComparison
            } elseif ($args[0] -eq 'pr' -and $args[1] -eq 'create') {
                $global:PromotionPrArgs = @($args)
                "https://github.com/$global:PromotionTestRepository/pull/$global:PromotionTestPrNumber"
            } else { throw 'Unexpected GitHub invocation' }
        }
    }

    AfterEach {
        foreach ($name in $script:Saved.Keys) { [Environment]::SetEnvironmentVariable($name, $script:Saved[$name]) }
        Remove-Variable -Name PromotionPrArgs, PromotionTestSource, PromotionTestRepository, PromotionTestPrNumber, PromotionTestComparison -Scope Global -ErrorAction SilentlyContinue
    }

    It 'ships only the intended <Product> preview paths' -ForEach @(
        @{ Product = 'Cli'; Config = 'cli-docs-sync.config.json'; Expected = @('docs-ref-autogen/preview-version', 'docs-ref-conceptual/preview-version') }
        @{ Product = 'PowerShell'; Config = 'ps-docs-sync.config.json'; Expected = @('azps-preview', 'docs-conceptual/azps-preview', 'mapping/az-groupMapping-preview.json') }
    ) {
        $actual = (Get-Content -Raw -LiteralPath (Join-Path $script:FixtureBuild $Config) | ConvertFrom-Json).promotionPaths
        $actual.Count | Should -Be $Expected.Count
        foreach ($expectedPath in $Expected) { $actual | Should -Contain $expectedPath }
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

    It 'uses the configured <Product> paths instead of a hardcoded list' -ForEach @(
        @{ Product = 'Cli'; Config = 'cli-docs-sync.config.json'; Path = 'docs-ref-conceptual/preview-version'; File = 'docs-ref-conceptual/preview-version/a.md'; Repo = 'MicrosoftDocs/azure-docs-cli'; Prefix = 'azclips-cli-preview-promotion-' }
        @{ Product = 'PowerShell'; Config = 'ps-docs-sync.config.json'; Path = 'mapping/az-groupMapping-preview.json'; File = 'mapping/az-groupMapping-preview.json'; Repo = 'MicrosoftDocs/azure-docs-powershell'; Prefix = 'azclips-ps-preview-promotion-' }
    ) {
        $configPath = Join-Path $script:FixtureBuild $Config
        $config = Get-Content -Raw -LiteralPath $configPath | ConvertFrom-Json -AsHashtable
        $config.promotionPaths = @($Path)
        $config | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $configPath
        $global:PromotionTestRepository = $Repo
        & $script:SharedPromotionScript -Product $Product -PullRequestNumber none | Should -Be '43'
        $branch = git --git-dir $script:Fork for-each-ref --format='%(refname:short)' "refs/heads/$Prefix*"
        $files = @(git --git-dir $script:Fork diff --name-only "live...$branch")
        $files.Count | Should -Be 1
        $files | Should -Contain $File
    }

    It 'rejects invalid <Product> configuration before contacting GitHub' -ForEach @(
        @{ Product = 'Cli'; Config = 'cli-docs-sync.config.json' }
        @{ Product = 'PowerShell'; Config = 'ps-docs-sync.config.json' }
    ) {
        $configPath = Join-Path $script:FixtureBuild $Config
        $global:PromotionTestComparison = 'identical'
        foreach ($json in @(
            '{', '{}', '{"promotionPaths":null}', '{"promotionPaths":"preview"}',
            '{"promotionPaths":[]}', '{"promotionPaths":[null]}', '{"promotionPaths":[123]}',
            '{"promotionPaths":[""]}', '{"promotionPaths":[" preview"]}',
            '{"promotionPaths":["/preview"]}', '{"promotionPaths":["C:/preview"]}',
            '{"promotionPaths":["a\\b"]}', '{"promotionPaths":["a/../b"]}',
            '{"promotionPaths":["a/./b"]}', '{"promotionPaths":["a//b"]}',
            '{"promotionPaths":["a/"]}', '{"promotionPaths":[":(glob)**"]}',
            '{"promotionPaths":["a/*"]}', '{"promotionPaths":["a","a"]}'
        )) {
            Set-Content -LiteralPath $configPath -Value $json
            { & $script:SharedPromotionScript -Product $Product -PullRequestNumber none } | Should -Throw
        }
        Remove-Item -LiteralPath $configPath
        { & $script:SharedPromotionScript -Product $Product -PullRequestNumber none } | Should -Throw
        Should -Invoke gh -Times 0 -Exactly
    }

    It 'fails without pushing when a configured path is missing from the docs snapshot' {
        $configPath = Join-Path $script:FixtureBuild 'cli-docs-sync.config.json'
        $config = Get-Content -Raw -LiteralPath $configPath | ConvertFrom-Json -AsHashtable
        $config.promotionPaths += 'docs-ref-autogen/preview-version/missing'
        $config | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $configPath
        { & $script:PromotionScript -PullRequestNumber none } | Should -Throw '*missing at docs commit*'
        Should -Invoke gh -Times 0 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'create' }
        @(git --git-dir $script:Fork for-each-ref --format='%(refname:short)' 'refs/heads/azclips-cli-preview-promotion-*').Count | Should -Be 0
    }

    It 'does not create a PR when main and live are identical' {
        $global:PromotionTestSource = $script:Base
        $global:PromotionTestComparison = 'identical'
        $output = & $script:PromotionScript -PullRequestNumber 42 6>&1
        ($output -join "`n") | Should -Match 'already in live'
        $output[-1] | Should -Be 'none'
        Should -Invoke gh -Times 0 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'create' }
    }

    It 'promotes the main <Product> snapshot when live is ahead with a preview edit' -ForEach @(
        @{ Product = 'Cli'; Path = 'docs-ref-autogen/preview-version/latest/a.yml'; Repo = 'MicrosoftDocs/azure-docs-cli'; Number = '43'; HeadPrefix = 'azclibot:' },
        @{ Product = 'PowerShell'; Path = 'mapping/az-groupMapping-preview.json'; Repo = 'MicrosoftDocs/azure-docs-powershell'; Number = '44'; HeadPrefix = 'azure-powershell-bot:' }
    ) {
        $work = Join-Path $script:Root 'work'
        git -C $work merge --quiet --ff-only main
        if ($LASTEXITCODE -ne 0) { throw 'Could not fast-forward live to main.' }
        Set-Content (Join-Path $work $Path) 'live edit'
        Set-Content (Join-Path $work 'unrelated.txt') 'live unrelated edit'
        git -C $work add --all
        git -C $work commit --quiet -m 'live-only edits'
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit live edits.' }
        git -C $work merge-base --is-ancestor $script:Source live
        if ($LASTEXITCODE -ne 0) { throw 'Live does not contain main.' }
        $liveCommit = (git -C $work rev-parse HEAD).Trim()
        git -C $work push --quiet $script:Remote live
        if ($LASTEXITCODE -ne 0) { throw 'Could not update live.' }
        $global:PromotionTestComparison = 'ahead'
        $global:PromotionTestRepository = $Repo
        $global:PromotionTestPrNumber = $Number

        & $script:SharedPromotionScript -Product $Product -PullRequestNumber none | Should -Be $Number
        $headIndex = [array]::IndexOf($global:PromotionPrArgs, '--head')
        $headIndex | Should -BeGreaterOrEqual 0
        $head = $global:PromotionPrArgs[$headIndex + 1]
        $head | Should -Match ('^' + [regex]::Escape($HeadPrefix))
        $branch = $head.Substring($HeadPrefix.Length)
        (git --git-dir $script:Fork show "${branch}:$Path").Trim() | Should -Be 'new'
        (git --git-dir $script:Fork show "${branch}:unrelated.txt").Trim() | Should -Be 'live unrelated edit'
        $changed = @(git --git-dir $script:Fork diff --name-only "${liveCommit}...$branch")
        $changed.Count | Should -Be 1
        $changed | Should -Contain $Path
    }

    It 'does not create a PR when live is ahead only outside preview paths' {
        $work = Join-Path $script:Root 'work'
        git -C $work merge --quiet --ff-only main
        if ($LASTEXITCODE -ne 0) { throw 'Could not fast-forward live to main.' }
        Set-Content (Join-Path $work 'unrelated.txt') 'live unrelated edit'
        git -C $work add --all
        git -C $work commit --quiet -m 'live-only unrelated edit'
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit live edit.' }
        git -C $work push --quiet $script:Remote live
        if ($LASTEXITCODE -ne 0) { throw 'Could not update live.' }
        $global:PromotionTestComparison = 'ahead'

        $output = & $script:PromotionScript -PullRequestNumber none 6>&1
        ($output -join "`n") | Should -Match 'Preview content already matches live'
        $output[-1] | Should -Be 'none'
        Should -Invoke gh -Times 0 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'create' }
    }

    It 'rejects an unrecognized comparison result' {
        Mock gh {
            $global:LASTEXITCODE = 0
            if ($args[1] -match '/commits/main') { $global:PromotionTestSource } else { 'unknown' }
        }
        { & $script:PromotionScript -PullRequestNumber 42 } | Should -Throw '*relationship between main and live*'
        Should -Invoke gh -Times 0 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'create' }
    }

    It 'does not create a PR when preview content already matches live' {
        $global:PromotionTestSource = $script:Base
        $output = & $script:PromotionScript -PullRequestNumber none 6>&1
        ($output -join "`n") | Should -Match 'Preview content already matches live'
        $output[-1] | Should -Be 'none'
        Should -Invoke gh -Times 0 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'create' }
    }

    It 'promotes successive snapshots after a preview-only promotion is merged' {
        $work = Join-Path $script:Root 'work'
        & $script:PromotionScript -PullRequestNumber 42 | Should -Be '43'
        $firstBranch = (git --git-dir $script:Fork for-each-ref --format='%(refname:short)' refs/heads/azclips-cli-preview-promotion-*)
        git -C $work fetch --quiet $script:Fork "refs/heads/${firstBranch}:refs/remotes/promotion/first"
        if ($LASTEXITCODE -ne 0) { throw 'Could not fetch first promotion.' }
        git -C $work merge --quiet --no-ff -m 'merge first promotion' refs/remotes/promotion/first
        if ($LASTEXITCODE -ne 0) { throw 'Could not merge first promotion.' }
        git -C $work push --quiet $script:Remote live
        if ($LASTEXITCODE -ne 0) { throw 'Could not update live.' }
        $mergedLive = (git -C $work rev-parse HEAD).Trim()

        git -C $work switch --quiet main
        Set-Content (Join-Path $work 'docs-ref-autogen/preview-version/latest/a.yml') 'next release'
        git -C $work add --all
        git -C $work commit --quiet -m 'next release'
        $global:PromotionTestSource = (git -C $work rev-parse HEAD).Trim()
        git -C $work push --quiet $script:Remote main
        if ($LASTEXITCODE -ne 0) { throw 'Could not update main.' }

        & $script:PromotionScript -PullRequestNumber 44 | Should -Be '43'
        $headIndex = [array]::IndexOf($global:PromotionPrArgs, '--head')
        $headIndex | Should -BeGreaterOrEqual 0
        $secondBranch = $global:PromotionPrArgs[$headIndex + 1] -replace '^azclibot:', ''
        $secondBranch | Should -Not -Be $firstBranch
        (git --git-dir $script:Fork show "${secondBranch}:docs-ref-autogen/preview-version/latest/a.yml").Trim() | Should -Be 'next release'
        $changed = @(git --git-dir $script:Fork diff --name-only "${mergedLive}...$secondBranch")
        $changed | Should -Contain 'docs-ref-autogen/preview-version/latest/a.yml'
        $changed.Count | Should -Be 1
    }

    It 'promotes only PowerShell preview content and mapping from the bot fork' {
        $global:PromotionTestRepository = 'MicrosoftDocs/azure-docs-powershell'
        $global:PromotionTestPrNumber = '44'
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

    It 'prepares a PowerShell promotion from main even when live mapping differs' {
        $global:PromotionTestRepository = 'MicrosoftDocs/azure-docs-powershell'
        $global:PromotionTestPrNumber = '44'
        $work = Join-Path $script:Root 'work'
        Set-Content (Join-Path $work 'mapping/az-groupMapping-preview.json') 'live edit'
        git -C $work add --all
        git -C $work commit --quiet -m 'live mapping edit'
        git -C $work push --quiet $script:Remote live
        & $script:SharedPromotionScript -Product PowerShell -PullRequestNumber 42 | Should -Be '44'
        $branch = (git --git-dir $script:Fork for-each-ref --format='%(refname:short)' refs/heads/azclips-ps-preview-promotion-*)
        (git --git-dir $script:Fork show "${branch}:mapping/az-groupMapping-preview.json").Trim() | Should -Be 'new'
        @(git --git-dir $script:Fork diff --name-only "live...$branch") | Should -Contain 'mapping/az-groupMapping-preview.json'
    }

    It 'does not create a PowerShell promotion PR when preview content matches live' {
        $global:PromotionTestSource = $script:Base
        $output = & $script:SharedPromotionScript -Product PowerShell -PullRequestNumber none 6>&1
        ($output -join "`n") | Should -Match 'Preview content already matches live'
        $output[-1] | Should -Be 'none'
        Should -Invoke gh -Times 0 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'create' }
    }
}

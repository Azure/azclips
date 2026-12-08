BeforeAll {
    function az { throw 'Unexpected Azure CLI invocation' }
    function gh { throw 'Unexpected GitHub invocation' }

    function Get-PipelineScript {
        param([string]$Path, [string]$End)
        $yaml = Get-Content -Raw -LiteralPath $Path
        $pattern = '(?m)^    - pwsh: \|\r?\n(?<body>(?: {8}[^\r\n]*\r?\n)+?)      ' + [regex]::Escape($End)
        $match = [regex]::Match($yaml, $pattern)
        if (-not $match.Success) { throw "Cannot find pipeline script ending in $End" }
        [scriptblock]::Create([regex]::Replace($match.Groups['body'].Value, '(?m)^ {8}', ''))
    }

    $script:ValidateTag = Get-PipelineScript "$PSScriptRoot/../../.azure-pipelines/templates/dist/stages/sync-docs.yml" 'name: ValidateTag'
    $script:StageYaml = Get-Content -Raw "$PSScriptRoot/../../.azure-pipelines/templates/dist/stages/sync-docs.yml"
    $verifyMatches = [regex]::Matches($script:StageYaml, '(?m)^      - pwsh: \|\r?\n(?<body>(?: {10}[^\r\n]*\r?\n)+?)        displayName: Verify Promotion Merge')
    if ($verifyMatches.Count -ne 2) { throw 'Cannot find both promotion verification scripts' }
    $script:VerifyPromotion = [scriptblock]::Create([regex]::Replace($verifyMatches[0].Groups['body'].Value, '(?m)^ {10}', ''))
    $script:VerifyPowerShellPromotion = [scriptblock]::Create([regex]::Replace($verifyMatches[1].Groups['body'].Value, '(?m)^ {10}', ''))
    $jobYaml = Get-Content -Raw "$PSScriptRoot/../../.azure-pipelines/templates/dist/jobs/sync-docs.yml"
    $jobMatch = [regex]::Match($jobYaml, '(?m)^      script: \|\r?\n(?<body>(?: {8}[^\r\n]*\r?\n)+?)    env:')
    if (-not $jobMatch.Success) { throw 'Cannot find docs sync job script' }
    $jobScript = [regex]::Replace($jobMatch.Groups['body'].Value, '(?m)^ {8}', '')
    $jobScript = $jobScript.Replace('"$(Build.SourcesDirectory)/build"', '$env:FAKE_BUILD_DIR')
    $script:RunSync = [scriptblock]::Create($jobScript)
    $restoreMatch = [regex]::Match($jobYaml, '(?m)^        inlineScript: \|\r?\n(?<body>(?: {10}[^\r\n]*\r?\n)+?)      env:')
    if (-not $restoreMatch.Success) { throw 'Cannot find CLI2Yaml restore script' }
    $script:RestoreCli2Yaml = [scriptblock]::Create([regex]::Replace($restoreMatch.Groups['body'].Value, '(?m)^ {10}', ''))
    $targetMatch = [regex]::Match($jobYaml, '(?m)^    - pwsh: \|\r?\n(?<body>(?: {8}[^\r\n]*\r?\n)+?)      displayName: Check Out PowerShell Docs For Comparison')
    if (-not $targetMatch.Success) { throw 'Cannot find PowerShell docs target checkout script' }
    $script:CheckoutTarget = [scriptblock]::Create([regex]::Replace($targetMatch.Groups['body'].Value, '(?m)^ {8}', ''))
    $script:EnvironmentNames = @('RELEASE_TAG', 'EXPECTED_COMMIT', 'DOCS_COMMIT', 'DOCS_REPOSITORY', 'DOCS_HEAD_REPOSITORY', 'GH_TOKEN', 'SYNC_MODE', 'SOURCE_KIND', 'FETCH_CLI2YAML', 'SYNC_SCRIPT', 'AGENT_TEMPDIRECTORY', 'BUILD_ARTIFACTSTAGINGDIRECTORY', 'FAKE_BUILD_DIR', 'BUILD_SOURCESDIRECTORY', 'PROMOTION_PULL_REQUEST', 'ARTIFACTS_CREDENTIALPROVIDER_EXTERNAL_FEED_ENDPOINTS', 'VSS_NUGET_EXTERNAL_FEED_ENDPOINTS', 'ARTIFACTS_CREDENTIALPROVIDER_SESSIONTOKENCACHE_ENABLED', 'NUGET_CREDENTIALPROVIDER_SESSIONTOKENCACHE_ENABLED', 'AZCLIPS_CLI_SYNC_LOAD_ONLY')
}

Describe 'Standalone docs pipeline orchestration' {
    BeforeEach {
        $script:PreviousEnvironment = @{}
        foreach ($name in $script:EnvironmentNames) {
            $script:PreviousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
        }
        $script:Repo = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path (Join-Path $script:Repo 'build') -Force | Out-Null
        git -C $script:Repo init --initial-branch=main --quiet
        git -C $script:Repo config user.email 'test@example.com'
        git -C $script:Repo config user.name 'Test'
        foreach ($file in @('Sync-AzClipsCliDocs.ps1', 'Sync-AzclipsPowerShellDocs.ps1', 'Invoke-DocsReleaseCheckout.ps1')) {
            Set-Content -LiteralPath (Join-Path $script:Repo "build/$file") -Value '# fixture'
        }
        Set-Content -LiteralPath (Join-Path $script:Repo 'build/ps-docs-sync.config.json') -Value '{"moniker":"azps-preview"}'
        git -C $script:Repo add --all
        git -C $script:Repo commit -m 'release' --quiet
        git -C $script:Repo tag 'v1.2.3.20260624T091500Z'
        $script:Commit = (git -C $script:Repo rev-parse HEAD).Trim()
        $env:RELEASE_TAG = 'v1.2.3.20260624T091500Z'
        $env:EXPECTED_COMMIT = 'none'
        $env:SOURCE_KIND = 'release'
        Mock gh { $global:LASTEXITCODE = 0 }
    }

    AfterEach {
        foreach ($name in $script:EnvironmentNames) {
            [Environment]::SetEnvironmentVariable($name, $script:PreviousEnvironment[$name])
        }
    }

    It 'validates the tag and exposes its resolved commit' {
        $env:EXPECTED_COMMIT = $script:Commit
        Push-Location $script:Repo
        try {
            $output = & $script:ValidateTag 6>&1
            ($output -join "`n") | Should -Match ([regex]::Escape("variable=DocsCommit;isOutput=true]$script:Commit"))
        } finally { Pop-Location }
    }

    It 'rejects malformed, missing, mismatched and unsupported tags' {
        Push-Location $script:Repo
        try {
            $env:RELEASE_TAG = 'not-a-release'
            { & $script:ValidateTag } | Should -Throw '*Select a stable release tag*'
            $env:RELEASE_TAG = 'v1.2.3.20260625T091500Z'
            { & $script:ValidateTag } | Should -Throw '*not found*'
            $env:RELEASE_TAG = 'v1.2.3.20260624T091500Z'
            $env:EXPECTED_COMMIT = '0000000000000000000000000000000000000000'
            { & $script:ValidateTag } | Should -Throw '*does not match*'
            $env:EXPECTED_COMMIT = 'none'
            git rm -q build/Sync-AzclipsPowerShellDocs.ps1
            git commit -m 'remove script' --quiet
            git tag 'v1.2.3.20260626T091500Z'
            $env:RELEASE_TAG = 'v1.2.3.20260626T091500Z'
            { & $script:ValidateTag } | Should -Throw '*does not contain*'
        } finally { Pop-Location }
    }

    It 'exports the created PR number or an explicit no-change result' {
        Set-Content -LiteralPath (Join-Path $script:Repo 'build/fake.ps1') -Value @'
param([string]$ReleaseTag, [switch]$Push, [string]$TargetBranch, [string]$TargetRepository, [string]$HeadRepository, [string]$CommitAuthor, [string]$CommitEmail, [switch]$FetchIfMissing)
Write-Host 'https://github.com/MicrosoftDocs/azure-docs-cli/pull/42'
'@
        $env:DOCS_COMMIT = $script:Commit
        $env:SYNC_MODE = 'create-pr'
        $env:FETCH_CLI2YAML = 'True'
        $env:SYNC_SCRIPT = 'fake.ps1'
        $env:FAKE_BUILD_DIR = Join-Path $script:Repo 'build'
        $env:DOCS_REPOSITORY = 'MicrosoftDocs/azure-docs-cli'
        $env:DOCS_HEAD_REPOSITORY = 'azclibot/azure-docs-cli'
        $env:GH_TOKEN = 'test-token'
        Push-Location $script:Repo
        try {
            $output = & $script:RunSync 6>&1
            ($output -join "`n") | Should -Match 'variable=DocsPullRequest;isOutput=true\]42'
            ($output -join "`n") | Should -Match 'Source PR: https://github.com/MicrosoftDocs/azure-docs-cli/pull/42'
            Should -Invoke gh -Times 1 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'ready' -and $args[2] -eq '42' -and $args[3] -eq '--repo' -and $args[4] -eq 'MicrosoftDocs/azure-docs-cli' }
            Set-Content -LiteralPath (Join-Path $script:Repo 'build/fake.ps1') -Value @'
param([string]$ReleaseTag, [switch]$Push, [string]$TargetBranch, [string]$TargetRepository, [string]$HeadRepository, [string]$CommitAuthor, [string]$CommitEmail, [switch]$FetchIfMissing)
Write-Host 'No documentation changes; no PR created.'
'@
            $output = & $script:RunSync 6>&1
            ($output -join "`n") | Should -Match 'variable=DocsPullRequest;isOutput=true\]none'
            ($output -join "`n") | Should -Match 'Tagged sync reported no changes; no source PR was created'
            Should -Invoke gh -Times 1 -Exactly
            Set-Content -LiteralPath (Join-Path $script:Repo 'build/fake.ps1') -Value 'param([string]$ReleaseTag, [switch]$Push, [string]$TargetBranch, [string]$TargetRepository, [string]$HeadRepository, [string]$CommitAuthor, [string]$CommitEmail, [switch]$FetchIfMissing)'
            { & $script:RunSync } | Should -Throw '*Could not determine whether the docs sync created a PR*'
        } finally { Pop-Location }
    }

    It 'verifies that the exact promotion PR merged into live' {
        $env:PROMOTION_PULL_REQUEST = '43'
        Mock gh {
            $global:LASTEXITCODE = 0
            '{"state":"MERGED","baseRefName":"live","url":"https://github.com/MicrosoftDocs/azure-docs-cli/pull/43"}'
        }
        $output = & $script:VerifyPromotion 6>&1
        ($output -join "`n") | Should -Match 'Verified promotion PR merged into live: https://github.com/MicrosoftDocs/azure-docs-cli/pull/43'
        Should -Invoke gh -Times 1 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'view' -and $args[2] -eq '43' }
        Mock gh { $global:LASTEXITCODE = 0; '{"state":"OPEN","baseRefName":"live"}' }
        { & $script:VerifyPromotion } | Should -Throw '*must be merged into live*'
        Mock gh { $global:LASTEXITCODE = 0; '{"state":"MERGED","baseRefName":"main"}' }
        { & $script:VerifyPromotion } | Should -Throw '*must be merged into live*'
        $env:PROMOTION_PULL_REQUEST = 'none'
        { & $script:VerifyPromotion } | Should -Throw '*valid promotion PR number*'
    }

    It 'verifies the exact PowerShell promotion PR in the PowerShell repository' {
        $env:PROMOTION_PULL_REQUEST = '44'
        Mock gh {
            $global:LASTEXITCODE = 0
            '{"state":"MERGED","baseRefName":"live","url":"https://github.com/MicrosoftDocs/azure-docs-powershell/pull/44"}'
        }
        $output = & $script:VerifyPowerShellPromotion 6>&1
        ($output -join "`n") | Should -Match 'azure-docs-powershell/pull/44'
        Should -Invoke gh -Times 1 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'view' -and $args[2] -eq '44' -and $args[3] -eq '--repo' -and $args[4] -eq 'MicrosoftDocs/azure-docs-powershell' }
        Mock gh { $global:LASTEXITCODE = 0; '{"state":"OPEN","baseRefName":"live"}' }
        { & $script:VerifyPowerShellPromotion } | Should -Throw '*must be merged into live*'
        Mock gh { $global:LASTEXITCODE = 0; '{"state":"MERGED","baseRefName":"main"}' }
        { & $script:VerifyPowerShellPromotion } | Should -Throw '*must be merged into live*'
    }

    It 'stages generated CLI docs without Push and rejects a different tag commit' {
        $fake = Join-Path $script:Repo 'build/fake.ps1'
        Set-Content -LiteralPath $fake -Value @'
param([string]$ReleaseTag, [string]$TargetRepoPath, [string]$OutputManifest, [switch]$FetchIfMissing, [switch]$Push)
$global:CapturedSyncArgs = $PSBoundParameters
$output = Join-Path $env:AGENT_TEMPDIRECTORY 'generated'
New-Item -ItemType Directory -Path (Join-Path $output 'latest') -Force | Out-Null
Set-Content -LiteralPath (Join-Path $output 'latest/TOC.yml') -Value 'toc'
@{ mode = 'dry-run'; outputLocation = $output } | ConvertTo-Json | Set-Content -LiteralPath $OutputManifest
'@
        $env:DOCS_COMMIT = $script:Commit
        $env:SYNC_MODE = 'dry-run'
        $env:FETCH_CLI2YAML = 'True'
        $env:SYNC_SCRIPT = 'fake.ps1'
        $env:FAKE_BUILD_DIR = Join-Path $script:Repo 'build'
        $env:AGENT_TEMPDIRECTORY = $TestDrive
        $env:BUILD_ARTIFACTSTAGINGDIRECTORY = Join-Path $TestDrive 'staging'
        Push-Location $script:Repo
        try {
            & $script:RunSync
            $global:CapturedSyncArgs.ReleaseTag | Should -Be $env:RELEASE_TAG
            $global:CapturedSyncArgs.FetchIfMissing | Should -BeTrue
            $global:CapturedSyncArgs.ContainsKey('Push') | Should -BeFalse
            $global:CapturedSyncArgs.TargetRepoPath | Should -Be (Join-Path $TestDrive 'azclips-docs-dry-run-target')
            Test-Path (Join-Path $env:BUILD_ARTIFACTSTAGINGDIRECTORY 'cli-docs-dry-run/docs/latest/TOC.yml') | Should -BeTrue
            Test-Path (Join-Path $env:BUILD_ARTIFACTSTAGINGDIRECTORY 'cli-docs-dry-run/manifest.json') | Should -BeTrue
            $env:DOCS_COMMIT = '0000000000000000000000000000000000000000'
            { & $script:RunSync } | Should -Throw '*no longer matches*'
        } finally {
            Pop-Location
            Remove-Variable -Name CapturedSyncArgs -Scope Global -ErrorAction SilentlyContinue
        }
    }

    It 'fails when CLI output is missing' {
        Set-Content -LiteralPath (Join-Path $script:Repo 'build/fake.ps1') -Value @'
param([string]$ReleaseTag, [string]$TargetRepoPath, [string]$OutputManifest, [switch]$FetchIfMissing)
@{ mode = 'dry-run'; outputLocation = $env:AGENT_TEMPDIRECTORY } | ConvertTo-Json | Set-Content -LiteralPath $OutputManifest
'@
        $env:DOCS_COMMIT = $script:Commit
        $env:SYNC_MODE = 'dry-run'
        $env:FETCH_CLI2YAML = 'True'
        $env:SYNC_SCRIPT = 'fake.ps1'
        $env:FAKE_BUILD_DIR = Join-Path $script:Repo 'build'
        $env:AGENT_TEMPDIRECTORY = $TestDrive
        Push-Location $script:Repo
        try { { & $script:RunSync } | Should -Throw '*did not produce the expected output*' }
        finally { Pop-Location }
    }

    It 'generates CLI docs from the checked-out daily commit without a tag or push' {
        Set-Content -LiteralPath (Join-Path $script:Repo 'build/fake.ps1') -Value @'
param([string]$Configuration, [string]$TargetRepoPath, [string]$OutputManifest, [switch]$FetchIfMissing, [switch]$Push, [string]$ReleaseTag)
$global:CapturedSyncArgs = $PSBoundParameters
$output = Join-Path $env:AGENT_TEMPDIRECTORY 'generated'
New-Item -ItemType Directory -Path (Join-Path $output 'latest') -Force | Out-Null
Set-Content -LiteralPath (Join-Path $output 'latest/TOC.yml') -Value 'toc'
@{ mode = 'dry-run'; outputLocation = $output } | ConvertTo-Json | Set-Content -LiteralPath $OutputManifest
'@
        $env:DOCS_COMMIT = $script:Commit
        $env:SOURCE_KIND = 'daily'
        $env:SYNC_MODE = 'dry-run'
        $env:FETCH_CLI2YAML = 'True'
        $env:SYNC_SCRIPT = 'fake.ps1'
        $env:FAKE_BUILD_DIR = Join-Path $script:Repo 'build'
        $env:AGENT_TEMPDIRECTORY = $TestDrive
        $env:BUILD_ARTIFACTSTAGINGDIRECTORY = Join-Path $TestDrive 'daily-cli'
        Push-Location $script:Repo
        try {
            & $script:RunSync
            $global:CapturedSyncArgs.Configuration | Should -Be 'Release'
            $global:CapturedSyncArgs.FetchIfMissing | Should -BeTrue
            $global:CapturedSyncArgs.ContainsKey('ReleaseTag') | Should -BeFalse
            $global:CapturedSyncArgs.ContainsKey('Push') | Should -BeFalse
            Test-Path (Join-Path $env:BUILD_ARTIFACTSTAGINGDIRECTORY 'cli-docs-dry-run/docs/latest/TOC.yml') | Should -BeTrue
            $env:DOCS_COMMIT = '0000000000000000000000000000000000000000'
            { & $script:RunSync } | Should -Throw '*does not match the pipeline source commit*'
            $env:DOCS_COMMIT = $script:Commit
            $env:SYNC_MODE = 'create-pr'
            { & $script:RunSync } | Should -Throw '*only supports dry-run*'
            Should -Invoke gh -Times 0 -Exactly
        } finally {
            Pop-Location
            Remove-Variable -Name CapturedSyncArgs -Scope Global -ErrorAction SilentlyContinue
        }
    }

    It 'publishes PowerShell daily output when local sync reports <Outcome>' -ForEach @(
        @{ Outcome = 'changes' }, @{ Outcome = 'no changes' }
    ) {
        Set-Content -LiteralPath (Join-Path $script:Repo 'build/fake.ps1') -Value @'
param([string]$TargetRepoPath, [switch]$Force, [switch]$Push, [string]$ReleaseTag, [string]$CommitAuthor, [string]$CommitEmail)
$global:CapturedSyncArgs = $PSBoundParameters
if ($global:DailyOutcome -eq 'changes') {
    Set-Content -LiteralPath (Join-Path $TargetRepoPath 'azps-preview/help.md') -Value 'transformed'
}
'@
        $global:DailyOutcome = $Outcome
        $env:DOCS_COMMIT = $script:Commit
        $env:SOURCE_KIND = 'daily'
        $env:SYNC_MODE = 'dry-run'
        $env:FETCH_CLI2YAML = 'False'
        $env:SYNC_SCRIPT = 'fake.ps1'
        $env:FAKE_BUILD_DIR = Join-Path $script:Repo 'build'
        $env:AGENT_TEMPDIRECTORY = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $env:BUILD_ARTIFACTSTAGINGDIRECTORY = Join-Path $env:AGENT_TEMPDIRECTORY 'staging'
        $target = Join-Path $env:AGENT_TEMPDIRECTORY 'azclips-docs-dry-run-target'
        New-Item -ItemType Directory -Path (Join-Path $target 'azps-preview'), (Join-Path $target 'mapping') -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $target 'azps-preview/help.md') -Value 'existing'
        Set-Content -LiteralPath (Join-Path $target 'mapping/map.json') -Value '{}'
        Push-Location $script:Repo
        try {
            & $script:RunSync
            $global:CapturedSyncArgs.Force | Should -BeTrue
            $global:CapturedSyncArgs.ContainsKey('Push') | Should -BeFalse
            $global:CapturedSyncArgs.ContainsKey('ReleaseTag') | Should -BeFalse
            $artifact = Join-Path $env:BUILD_ARTIFACTSTAGINGDIRECTORY 'powershell-docs-validation'
            $expected = if ($Outcome -eq 'changes') { 'transformed' } else { 'existing' }
            (Get-Content -Raw (Join-Path $artifact 'azps-preview/help.md')).Trim() | Should -Be $expected
            Test-Path (Join-Path $artifact 'mapping/map.json') | Should -BeTrue
            (Get-Content -Raw (Join-Path $artifact 'manifest.json') | ConvertFrom-Json).sourceCommit | Should -Be $script:Commit
            Should -Invoke gh -Times 0 -Exactly
        } finally {
            Pop-Location
            Remove-Variable -Name CapturedSyncArgs, DailyOutcome -Scope Global -ErrorAction SilentlyContinue
        }
    }

    It 'runs the real PowerShell sync and publishes changed and unchanged results' {
        $build = Join-Path $script:Repo 'build'
        foreach ($file in @('Sync-AzclipsPowerShellDocs.ps1', 'Test-DocsReleaseTag.ps1', 'Set-DocsTargetBranch.ps1', 'Invoke-DocsPullRequest.ps1', 'Invoke-DocsReleaseCheckout.ps1', 'Get-AzPackageName.ps1', 'ps-docs-sync.config.json')) {
            Copy-Item -LiteralPath (Join-Path "$PSScriptRoot/../../build" $file) -Destination $build -Force
        }
        $module = Join-Path $script:Repo 'src/PS/Example'
        New-Item -ItemType Directory -Path (Join-Path $module 'help') -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $module 'Example.psd1') -Value "@{ ModuleVersion = '1.0'; Description = 'fixture' }"
        Set-Content -LiteralPath (Join-Path $module 'help/Get-Example.md') -Value "---`nModule Name: Example`n---`n`n## SYNOPSIS`nDaily source."
        git -C $script:Repo add --all
        git -C $script:Repo commit -m 'daily source' --quiet
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit daily source fixture.' }
        $env:DOCS_COMMIT = (git -C $script:Repo rev-parse HEAD).Trim()
        $env:SOURCE_KIND = 'daily'
        $env:SYNC_MODE = 'dry-run'
        $env:FETCH_CLI2YAML = 'False'
        $env:SYNC_SCRIPT = 'Sync-AzclipsPowerShellDocs.ps1'
        $env:FAKE_BUILD_DIR = $build
        $env:AGENT_TEMPDIRECTORY = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $env:BUILD_ARTIFACTSTAGINGDIRECTORY = Join-Path $env:AGENT_TEMPDIRECTORY 'staging'
        $target = Join-Path $env:AGENT_TEMPDIRECTORY 'azclips-docs-dry-run-target'
        New-Item -ItemType Directory -Path (Join-Path $target 'azps-preview') -Force | Out-Null
        git -C $target init --initial-branch=main --quiet
        Set-Content -LiteralPath (Join-Path $target 'azps-preview/keep.txt') -Value 'base'
        git -C $target add --all
        git -C $target -c 'user.name=Test' -c 'user.email=test@example.com' commit -m base --quiet
        if ($LASTEXITCODE -ne 0) { throw 'Could not initialize daily target fixture.' }
        Push-Location $script:Repo
        try {
            & $script:RunSync
            $artifact = Join-Path $env:BUILD_ARTIFACTSTAGINGDIRECTORY 'powershell-docs-validation'
            $help = Join-Path $artifact 'azps-preview/Az.Example/Get-Example.md'
            Test-Path -LiteralPath $help | Should -BeTrue
            Get-Content -Raw -LiteralPath $help | Should -Match 'Daily source.'
            Get-Content -Raw -LiteralPath $help | Should -Match 'Module Name: Az.Example'

            $generatedCommit = (git -C $target rev-parse HEAD).Trim()
            $generatedBranch = (git -C $target branch --show-current).Trim()
            git -C $target checkout main --quiet
            if ($LASTEXITCODE -ne 0) { throw 'Could not return to the target main branch.' }
            git -C $target merge --ff-only $generatedBranch --quiet
            if ($LASTEXITCODE -ne 0) { throw 'Could not prepare the unchanged target fixture.' }
            git -C $target branch -d $generatedBranch --quiet
            if ($LASTEXITCODE -ne 0) { throw 'Could not remove the generated fixture branch.' }
            $env:BUILD_ARTIFACTSTAGINGDIRECTORY = Join-Path $env:AGENT_TEMPDIRECTORY 'unchanged-staging'
            & $script:RunSync
            (git -C $target rev-parse HEAD).Trim() | Should -Be $generatedCommit
            (git -C $target branch --show-current).Trim() | Should -Be 'main'
            $unchangedHelp = Join-Path $env:BUILD_ARTIFACTSTAGINGDIRECTORY 'powershell-docs-validation/azps-preview/Az.Example/Get-Example.md'
            Test-Path -LiteralPath $unchangedHelp | Should -BeTrue
            Get-Content -Raw -LiteralPath $unchangedHelp | Should -Match 'Daily source.'
            (git -C $target remote).Count | Should -Be 0
            Should -Invoke gh -Times 0 -Exactly
        } finally { Pop-Location }
    }

    It 'passes CLI PR arguments and rejects missing credentials or head repository' {
        Set-Content -LiteralPath (Join-Path $script:Repo 'build/fake.ps1') -Value @'
param([string]$ReleaseTag, [switch]$Push, [string]$TargetBranch, [string]$TargetRepository, [string]$HeadRepository, [string]$CommitAuthor, [string]$CommitEmail, [switch]$FetchIfMissing)
$global:CapturedSyncArgs = $PSBoundParameters
Write-Host 'https://github.com/MicrosoftDocs/azure-docs-cli/pull/42'
'@
        $env:DOCS_COMMIT = $script:Commit
        $env:SYNC_MODE = 'create-pr'
        $env:FETCH_CLI2YAML = 'True'
        $env:SYNC_SCRIPT = 'fake.ps1'
        $env:FAKE_BUILD_DIR = Join-Path $script:Repo 'build'
        $env:DOCS_REPOSITORY = 'MicrosoftDocs/azure-docs-cli'
        $env:DOCS_HEAD_REPOSITORY = 'azclibot/azure-docs-cli'
        $env:GH_TOKEN = 'test-token'
        Push-Location $script:Repo
        try {
            & $script:RunSync
            $global:CapturedSyncArgs.Push | Should -BeTrue
            $global:CapturedSyncArgs.FetchIfMissing | Should -BeTrue
            $global:CapturedSyncArgs.TargetBranch | Should -Be 'main'
            $global:CapturedSyncArgs.TargetRepository | Should -Be 'MicrosoftDocs/azure-docs-cli'
            $global:CapturedSyncArgs.HeadRepository | Should -Be 'azclibot/azure-docs-cli'
            $env:GH_TOKEN = ''
            { & $script:RunSync } | Should -Throw '*GitHub token is required*'
            $env:GH_TOKEN = 'test-token'
            $env:DOCS_HEAD_REPOSITORY = ''
            { & $script:RunSync } | Should -Throw '*head repository is required*'
        } finally {
            Pop-Location
            Remove-Variable -Name CapturedSyncArgs -Scope Global -ErrorAction SilentlyContinue
        }
    }

    It 'passes PowerShell PR arguments and exports only a PR for the target repository' {
        Set-Content -LiteralPath (Join-Path $script:Repo 'build/fake.ps1') -Value @'
param([string]$ReleaseTag, [switch]$Push, [string]$TargetBranch, [string]$TargetRepository, [string]$HeadRepository, [string]$CommitAuthor, [string]$CommitEmail)
$global:CapturedSyncArgs = $PSBoundParameters
Write-Host 'https://github.com/MicrosoftDocs/azure-docs-powershell/pull/123'
'@
        $env:DOCS_COMMIT = $script:Commit
        $env:SYNC_MODE = 'create-pr'
        $env:FETCH_CLI2YAML = 'False'
        $env:SYNC_SCRIPT = 'fake.ps1'
        $env:FAKE_BUILD_DIR = Join-Path $script:Repo 'build'
        $psStage = [regex]::Match($script:StageYaml, '(?ms)^- stage: SyncPowerShellDocs\r?\n.*?^      target_repository: (?<target>[^\r\n]+)\r?\n      head_repository: (?<head>[^\r\n]+)')
        $psStage.Success | Should -BeTrue
        $env:DOCS_REPOSITORY = $psStage.Groups['target'].Value
        $env:DOCS_HEAD_REPOSITORY = $psStage.Groups['head'].Value
        $env:GH_TOKEN = 'test-token'
        Push-Location $script:Repo
        try {
            $output = & $script:RunSync 6>&1
            ($output -join "`n") | Should -Match 'variable=DocsPullRequest;isOutput=true\]123'
            Should -Invoke gh -Times 1 -Exactly -ParameterFilter { $args[0] -eq 'pr' -and $args[1] -eq 'ready' -and $args[2] -eq '123' -and $args[3] -eq '--repo' -and $args[4] -eq 'MicrosoftDocs/azure-docs-powershell' }
            $global:CapturedSyncArgs.Push | Should -BeTrue
            $global:CapturedSyncArgs.TargetBranch | Should -Be 'main'
            $global:CapturedSyncArgs.TargetRepository | Should -Be 'MicrosoftDocs/azure-docs-powershell'
            $global:CapturedSyncArgs.HeadRepository | Should -Be 'azure-powershell-bot/azure-docs-powershell'
            $global:CapturedSyncArgs.ContainsKey('FetchIfMissing') | Should -BeFalse
            $env:DOCS_REPOSITORY = 'MicrosoftDocs/azure-docs-cli'
            { & $script:RunSync } | Should -Throw '*Could not determine whether the docs sync created a PR*'
        } finally {
            Pop-Location
            Remove-Variable -Name CapturedSyncArgs -Scope Global -ErrorAction SilentlyContinue
        }
    }

    It 'fails visibly if the created PR cannot be marked ready' {
        Set-Content -LiteralPath (Join-Path $script:Repo 'build/fake.ps1') -Value @'
param([string]$ReleaseTag, [switch]$Push, [string]$TargetBranch, [string]$TargetRepository, [string]$HeadRepository, [string]$CommitAuthor, [string]$CommitEmail, [switch]$FetchIfMissing)
Write-Host 'https://github.com/MicrosoftDocs/azure-docs-cli/pull/42'
'@
        $env:DOCS_COMMIT = $script:Commit
        $env:SYNC_MODE = 'create-pr'
        $env:FETCH_CLI2YAML = 'True'
        $env:SYNC_SCRIPT = 'fake.ps1'
        $env:FAKE_BUILD_DIR = Join-Path $script:Repo 'build'
        $env:DOCS_REPOSITORY = 'MicrosoftDocs/azure-docs-cli'
        $env:DOCS_HEAD_REPOSITORY = 'azclibot/azure-docs-cli'
        $env:GH_TOKEN = 'test-token'
        Mock gh { $global:LASTEXITCODE = 1; 'fixture failure' }
        Push-Location $script:Repo
        try {
            { & $script:RunSync } | Should -Throw '*pull/42 was created but could not be marked ready for review*fixture failure*'
        } finally { Pop-Location }
    }

    It 'checks out the tagged moniker and fails if the target is missing it' {
        $env:DOCS_COMMIT = $script:Commit
        $env:DOCS_REPOSITORY = 'MicrosoftDocs/azure-docs-powershell'
        $env:AGENT_TEMPDIRECTORY = $TestDrive
        Mock git {
            $global:LASTEXITCODE = 0
            if ($args[0] -eq 'show') { '{"moniker":"azps-preview"}' }
            elseif ($args -contains 'rev-parse') { 'target-commit' }
        }
        $target = Join-Path $TestDrive 'azclips-docs-dry-run-target'
        New-Item -ItemType Directory -Path (Join-Path $target 'azps-preview') -Force | Out-Null
        $output = & $script:CheckoutTarget 6>&1
        ($output -join "`n") | Should -Match 'main at target-commit'
        Should -Invoke git -Times 1 -Exactly -ParameterFilter { $args -contains 'sparse-checkout' -and $args -contains 'azps-preview' -and $args -contains 'mapping' }
        Remove-Item -LiteralPath (Join-Path $target 'azps-preview') -Force
        { & $script:CheckoutTarget } | Should -Throw '*does not contain moniker*'
    }

    It 'restores CLI2Yaml using process-scoped workload identity credentials' {
        $fake = Join-Path $script:Repo 'build/Sync-AzClipsCliDocs.ps1'
        $dll = Join-Path $TestDrive 'CLI2Yaml.dll'
        Set-Content -LiteralPath $dll -Value 'fixture'
        Set-Content -LiteralPath $fake -Value @'
function Get-Cli2YamlDllPath {
    param($PackageName, $Feed, [switch]$FetchIfMissing)
    $global:CapturedFeedCredentials = $env:VSS_NUGET_EXTERNAL_FEED_ENDPOINTS
    $global:CapturedFetch = @{ PackageName = $PackageName; Feed = $Feed; FetchIfMissing = $FetchIfMissing }
    return $env:FAKE_DLL
}
'@
        $previousDll = $env:FAKE_DLL
        $env:FAKE_DLL = $dll
        $env:BUILD_SOURCESDIRECTORY = $script:Repo
        $env:DOCS_COMMIT = $script:Commit
        Mock git {
            $global:LASTEXITCODE = 0
            '{"cli2yamlFeed":"https://apidrop.pkgs.visualstudio.com/_packaging/ReferenceAutomation/nuget/v3/index.json","cli2yamlPackage":"CLI2Yaml"}'
        }
        Mock az {
            $global:LASTEXITCODE = 0
            'test-token'
        }
        try {
            $output = & $script:RestoreCli2Yaml 6>&1
            ($output -join "`n") | Should -Not -Match 'test-token'
            $credential = ($global:CapturedFeedCredentials | ConvertFrom-Json).endpointCredentials[0]
            $credential.password | Should -Be 'test-token'
            $credential.endpoint | Should -Be $global:CapturedFetch.Feed
            $global:CapturedFetch.PackageName | Should -Be 'CLI2Yaml'
            $global:CapturedFetch.FetchIfMissing | Should -BeTrue
            $env:VSS_NUGET_EXTERNAL_FEED_ENDPOINTS | Should -BeNullOrEmpty
            $env:ARTIFACTS_CREDENTIALPROVIDER_EXTERNAL_FEED_ENDPOINTS | Should -BeNullOrEmpty
        } finally {
            $env:FAKE_DLL = $previousDll
            Remove-Variable -Name CapturedFeedCredentials, CapturedFetch -Scope Global -ErrorAction SilentlyContinue
        }
    }

    It 'rejects a tagged config pointing at a different feed before acquiring credentials' {
        $env:DOCS_COMMIT = $script:Commit
        Mock git {
            $global:LASTEXITCODE = 0
            '{"cli2yamlFeed":"https://example.invalid/feed","cli2yamlPackage":"CLI2Yaml"}'
        }
        Mock az { throw 'Unexpected token request' }
        { & $script:RestoreCli2Yaml } | Should -Throw '*does not use the approved CLI2Yaml feed*'
        Should -Invoke az -Times 0 -Exactly
    }
}

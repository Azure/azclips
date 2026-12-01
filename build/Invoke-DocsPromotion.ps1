[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PullRequestNumber,
    [Parameter(Mandatory)][ValidateSet('Cli', 'PowerShell')][string]$Product
)

$ErrorActionPreference = 'Stop'
if ($PullRequestNumber -ne 'none' -and $PullRequestNumber -notmatch '^[1-9][0-9]*$') { throw 'A valid source PR number or none is required.' }
if ([string]::IsNullOrWhiteSpace($env:GH_TOKEN)) { throw 'GitHub token is required.' }

if ($Product -eq 'Cli') {
    $repository = 'MicrosoftDocs/azure-docs-cli'
    $headRepository = 'azclibot/azure-docs-cli'
    $paths = @('docs-ref-autogen/preview-version', 'docs-ref-conceptual/preview-version')
    $label = 'CLI'
    $branchPrefix = 'azclips-cli-preview-promotion-'
} else {
    $repository = 'MicrosoftDocs/azure-docs-powershell'
    $headRepository = 'azure-powershell-bot/azure-docs-powershell'
    $paths = @('azps-preview', 'docs-conceptual/azps-preview', 'mapping/az-groupMapping-preview.json')
    $label = 'PowerShell'
    $branchPrefix = 'azclips-ps-preview-promotion-'
}

$sourceCommit = & gh api "repos/$repository/commits/main" --jq .sha
if ($LASTEXITCODE -ne 0 -or $sourceCommit -notmatch '^[a-f0-9]{40}$') { throw 'Could not resolve the main docs commit.' }
$comparison = & gh api "repos/$repository/compare/$sourceCommit...live" --jq '{status:.status,base:.merge_base_commit.sha}'
if ($LASTEXITCODE -ne 0) { throw 'Could not compare the source commit with live.' }
$comparison = $comparison | ConvertFrom-Json
if ($comparison.status -in @('ahead', 'identical')) {
    Write-Host 'The main commit is already in live; no promotion PR created.'
    return 'none'
}
if ($comparison.base -notmatch '^[a-f0-9]{40}$') { throw 'Could not resolve the common docs ancestor.' }

$workspace = Join-Path ([System.IO.Path]::GetTempPath()) ("azclips-docs-promotion-" + [guid]::NewGuid().ToString('N'))
$success = $false
try {
    & git clone --quiet --depth=1 --single-branch --branch live "https://github.com/$repository.git" $workspace
    if ($LASTEXITCODE -ne 0) { throw 'Could not clone the live docs branch.' }
    $liveCommit = (& git -C $workspace rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the live docs commit.' }
    foreach ($commit in @($sourceCommit, $comparison.base)) {
        & git -C $workspace fetch --quiet --depth=1 origin $commit
        if ($LASTEXITCODE -ne 0) { throw "Could not fetch docs commit $commit." }
    }
    foreach ($path in $paths) {
        $trees = @()
        foreach ($commit in @($comparison.base, $sourceCommit, $liveCommit)) {
            $tree = & git -C $workspace rev-parse --verify "${commit}:$path"
            if ($LASTEXITCODE -ne 0) { throw "Preview path '$path' is missing at docs commit $commit." }
            $trees += $tree.Trim()
        }
        if ($trees[2] -ne $trees[0] -and $trees[2] -ne $trees[1]) {
            throw "Live contains independent changes in '$path'; refusing to overwrite them."
        }
    }

    $branch = $branchPrefix + [DateTime]::UtcNow.ToString('yyyyMMddHHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
    & git -C $workspace switch --quiet -c $branch
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the promotion branch.' }
    & git -C $workspace restore --source=$sourceCommit --staged --worktree -- @paths
    if ($LASTEXITCODE -ne 0) { throw 'Could not stage preview content from main.' }
    & git -C $workspace diff --cached --quiet
    if ($LASTEXITCODE -eq 0) {
        Write-Host 'Preview content already matches live; no promotion PR created.'
        $success = $true
        return 'none'
    }
    if ($LASTEXITCODE -ne 1) { throw 'Could not inspect staged preview changes.' }
    $changedPaths = @(& git -C $workspace diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw 'Could not list staged preview changes.' }
    foreach ($changedPath in $changedPaths) {
        $allowed = @($paths | Where-Object { $changedPath -eq $_ -or $changedPath.StartsWith("$_/", [StringComparison]::Ordinal) }).Count -gt 0
        if (-not $allowed) { throw "Promotion contains a change outside the approved preview paths: $changedPath" }
    }
    & git -C $workspace -c 'user.name=Azclips Release Automation' -c 'user.email=azclips-release-automation@microsoft.com' commit --quiet -m "Promote AzClips $label preview docs"
    if ($LASTEXITCODE -ne 0) { throw 'Could not commit preview promotion.' }
    $currentLive = & gh api "repos/$repository/commits/live" --jq .sha
    if ($LASTEXITCODE -ne 0 -or $currentLive.Trim() -ne $liveCommit) {
        throw 'The live branch changed while preparing promotion; retry after reviewing its contents.'
    }
    $templatePath = Join-Path $workspace '.github/PULL_REQUEST_TEMPLATE.md'
    if (-not (Test-Path -LiteralPath $templatePath -PathType Leaf)) { throw 'Docs PR template not found.' }
    $template = Get-Content -Raw -LiteralPath $templatePath
    $heading = [regex]::Match($template, '(?m)^# PR Summary[^\r\n]*(?:\r?\n|$)')
    if (-not $heading.Success) { throw 'Docs PR template has no PR Summary heading.' }
    $syncContext = if ($PullRequestNumber -eq 'none') {
        'The tagged sync reported no documentation changes.'
    } else {
        "Tagged sync PR: https://github.com/$repository/pull/$PullRequestNumber. Its merge status was not checked."
    }
    $description = if ($Product -eq 'Cli') { 'CLI preview reference and conceptual docs' } else { 'PowerShell preview documentation' }
    $summary = "Promote $description from main at ``$sourceCommit``.`n`n$syncContext`n`nLive base: ``$liveCommit``. Review the complete diff before merging."
    $body = $template.Insert($heading.Index + $heading.Length, "`n$summary`n")
    & git -C $workspace push --quiet "https://github.com/$headRepository.git" "refs/heads/${branch}:refs/heads/${branch}"
    if ($LASTEXITCODE -ne 0) { throw "Could not push promotion branch '$branch'." }
    Write-Host "Pushed docs branch: $headRepository $branch"
    $head = if ($headRepository -eq $repository) { $branch } else { "$($headRepository.Split('/')[0]):$branch" }
    $prOutput = @(& gh pr create --repo $repository --base live --head $head --title "Promote AzClips $label preview documentation" --body $body 2>&1)
    if ($LASTEXITCODE -ne 0) { throw "Branch '$branch' was pushed to '$headRepository', but promotion PR creation failed:`n$($prOutput -join "`n")" }
    $prOutput | ForEach-Object { Write-Host $_ }
    $urls = @($prOutput | Where-Object { "$_" -match "^https://github\.com/$([regex]::Escape($repository))/pull/[1-9][0-9]*/?$" })
    if ($urls.Count -ne 1) { throw "Branch '$branch' was pushed and PR creation succeeded, but the promotion PR URL could not be determined." }
    $number = ([regex]::Match("$($urls[0])", '/pull/([1-9][0-9]*)/?$')).Groups[1].Value
    $success = $true
    return $number
}
finally {
    if ($success -and (Test-Path -LiteralPath $workspace)) {
        Remove-Item -LiteralPath $workspace -Recurse -Force
    } elseif (Test-Path -LiteralPath $workspace) {
        Write-Warning "Promotion workspace retained for inspection: $workspace"
    }
}

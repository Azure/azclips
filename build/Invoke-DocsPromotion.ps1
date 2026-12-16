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
    $configPath = Join-Path $PSScriptRoot 'cli-docs-sync.config.json'
    $label = 'CLI'
    $branchPrefix = 'azclips-cli-preview-promotion-'
} else {
    $repository = 'MicrosoftDocs/azure-docs-powershell'
    $headRepository = 'azure-powershell-bot/azure-docs-powershell'
    $configPath = Join-Path $PSScriptRoot 'ps-docs-sync.config.json'
    $label = 'PowerShell'
    $branchPrefix = 'azclips-ps-preview-promotion-'
}

$config = Get-Content -Raw -LiteralPath $configPath | ConvertFrom-Json -AsHashtable -ErrorAction Stop
if ($config -isnot [System.Collections.IDictionary] -or $config.promotionPaths -isnot [array] -or $config.promotionPaths.Count -eq 0) {
    throw "Expected a non-empty promotionPaths array in '$configPath'."
}
$paths = $config.promotionPaths
$seenPaths = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($path in $paths) {
    if ($path -isnot [string] -or $path -cnotmatch '^[A-Za-z0-9][A-Za-z0-9._/-]*$' -or
        $path.EndsWith('/') -or @($path.Split('/') | Where-Object { $_ -in @('', '.', '..') }).Count -gt 0) {
        throw "Invalid promotion path in '$configPath': '$path'. Paths must be literal, repo-relative paths."
    }
    if (-not $seenPaths.Add($path)) { throw "Duplicate promotion path in '$configPath': '$path'." }
}

$sourceCommit = & gh api "repos/$repository/commits/main" --jq .sha
if ($LASTEXITCODE -ne 0 -or $sourceCommit -notmatch '^[a-f0-9]{40}$') { throw 'Could not resolve the main docs commit.' }
$comparison = & gh api "repos/$repository/compare/$sourceCommit...live" --jq .status
if ($LASTEXITCODE -ne 0) { throw 'Could not compare the source commit with live.' }
if ($comparison -notin @('ahead', 'behind', 'diverged', 'identical')) { throw 'Could not determine the relationship between main and live.' }
if ($comparison -eq 'identical') {
    Write-Host 'The main commit is already in live; no promotion PR created.'
    return 'none'
}

$workspace = Join-Path ([System.IO.Path]::GetTempPath()) ("azclips-docs-promotion-" + [guid]::NewGuid().ToString('N'))
$success = $false
try {
    # The fork may not yet have the live commit or its recent history.
    & git clone --quiet --filter=blob:none --single-branch --branch live "https://github.com/$repository.git" $workspace
    if ($LASTEXITCODE -ne 0) { throw 'Could not clone the live docs branch.' }
    $liveCommit = (& git -C $workspace rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the live docs commit.' }
    & git -C $workspace fetch --quiet --depth=1 origin $sourceCommit
    if ($LASTEXITCODE -ne 0) { throw "Could not fetch docs commit $sourceCommit." }
    foreach ($path in $paths) {
        foreach ($commit in @($sourceCommit, $liveCommit)) {
            $null = & git -C $workspace rev-parse --verify "${commit}:$path"
            if ($LASTEXITCODE -ne 0) { throw "Preview path '$path' is missing at docs commit $commit." }
        }
    }

    $branch = $branchPrefix + [DateTime]::UtcNow.ToString('yyyyMMddHHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
    & git -C $workspace switch --quiet -c $branch
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the promotion branch.' }
    & git --literal-pathspecs -C $workspace restore --source=$sourceCommit --staged --worktree -- @paths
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
        $allowed = @($paths | Where-Object { $changedPath -ceq $_ -or $changedPath.StartsWith("$_/", [StringComparison]::Ordinal) }).Count -gt 0
        if (-not $allowed) { throw "Promotion contains a change outside the approved preview paths: $changedPath" }
    }
    & git -C $workspace -c 'user.name=Azclips Release Automation' -c 'user.email=azclips-release-automation@microsoft.com' commit --quiet -m "Promote AzClips $label preview docs"
    if ($LASTEXITCODE -ne 0) { throw 'Could not commit preview promotion.' }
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

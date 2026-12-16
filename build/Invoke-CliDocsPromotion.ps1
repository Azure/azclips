[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PullRequestNumber
)

& (Join-Path $PSScriptRoot 'Invoke-DocsPromotion.ps1') -Product Cli -PullRequestNumber $PullRequestNumber

[CmdletBinding()]
param(
  [Parameter(Mandatory)]
  [System.IO.FileInfo[]]$Files
)

$ErrorActionPreference = 'Stop'

# The signing jobs flatten producer directories. Bind both the final names and
# the contents, with identical ordering on Linux and Windows.
$entries = @{}
foreach ($file in $Files) {
  if ($file.Name -notmatch '\A[A-Za-z0-9_.+-]+\z' -or $entries.ContainsKey($file.Name)) {
    throw 'Invalid or duplicate signing input name.'
  }
  $entries[$file.Name] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
}

$names = [string[]]$entries.Keys
[Array]::Sort($names, [StringComparer]::Ordinal)
$lines = foreach ($name in $names) {
  "$($entries[$name]) $name"
}
$bytes = [Text.Encoding]::UTF8.GetBytes($lines -join "`n")
[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))

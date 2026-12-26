function Test-IsFirstPartyPayload {
  param([Parameter(Mandatory)][System.IO.FileInfo]$File)

  return $File.Name -in 'az.exe', 'az.dll', 'azclips-agent.dll', 'Azclips.Agent.Tools.dll' -or
    $File.Name -like 'Core.*.dll' -or
    $File.Name -like 'Microsoft.Azure.Azclips*.dll' -or
    $File.Name -like 'Microsoft.Azure.Azclips*.exe'
}

function Get-PayloadSignature {
  param(
    [Parameter(Mandatory)][System.IO.FileInfo]$File,
    [Parameter(Mandatory)][string]$WorkingRoot
  )

  if ($File.FullName.Length -lt 260) {
    return Get-AuthenticodeSignature -LiteralPath $File.FullName
  }

  # WinTrust can report UnknownError on long paths. Check an identical short
  # copy outside the ESRP input trees, never treating that error as NotSigned.
  $copy = Join-Path $WorkingRoot "$([guid]::NewGuid().ToString('N'))$($File.Extension)"
  try {
    [IO.File]::Copy($File.FullName, $copy)
    return Get-AuthenticodeSignature -LiteralPath $copy
  }
  finally {
    [IO.File]::Delete($copy)
  }
}

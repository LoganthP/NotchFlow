<#
.SYNOPSIS
  Authenticode-signs files with a PFX using signtool, with an RFC 3161 timestamp, and optionally verifies them.
.EXAMPLE
  ./scripts/sign.ps1 -Pfx cert.pfx -Password $pw -Path artifacts/installer/*.exe -Verify
#>
param(
  [Parameter(Mandatory)] [string] $Pfx,
  [Parameter(Mandatory)] [string] $Password,
  [Parameter(Mandatory)] [string[]] $Path,
  [string] $TimestampUrl = "http://timestamp.digicert.com",
  [switch] $Verify
)
$ErrorActionPreference = "Stop"

$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
  Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
if (-not $signtool) { throw "signtool.exe not found. Install the Windows SDK." }

$files = foreach ($p in $Path) { Get-ChildItem $p -File }
if (-not $files) { throw "No files matched: $Path" }

foreach ($f in $files) {
  & $signtool sign /fd SHA256 /f $Pfx /p $Password /tr $TimestampUrl /td SHA256 /d "NotchFlow" $f.FullName
  if ($LASTEXITCODE -ne 0) { throw "Signing failed: $($f.Name)" }
  if ($Verify) {
    & $signtool verify /pa /v $f.FullName | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Signature verification failed: $($f.Name)" }
    Write-Host "Signed and verified: $($f.Name)"
  }
}

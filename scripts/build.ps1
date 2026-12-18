<#
.SYNOPSIS
  Local Windows build: test, publish and (optionally) build the installer.
.EXAMPLE
  ./scripts/build.ps1                  # test + publish x64
  ./scripts/build.ps1 -Installer       # also build the Inno Setup installer
  ./scripts/build.ps1 -Arch arm64      # cross-publish ARM64 (test on ARM64 hardware before shipping)
#>
param(
  [ValidateSet("x64", "arm64")] [string] $Arch = "x64",
  [string] $Version = "0.0.0-local",
  [switch] $Installer,
  [switch] $SkipTests
)
$ErrorActionPreference = "Stop"
Set-Location (Split-Path $PSScriptRoot -Parent)

$rid = "win-$Arch"
$platform = if ($Arch -eq "arm64") { "ARM64" } else { "x64" }

if (-not $SkipTests) {
  dotnet test tests/NotchFlow.Core.Tests -c Release; if ($LASTEXITCODE) { exit $LASTEXITCODE }
  dotnet test tests/NotchFlow.Motion.Tests -c Release; if ($LASTEXITCODE) { exit $LASTEXITCODE }
  dotnet test tests/NotchFlow.Windows.Tests -c Release -p:Platform=x64; if ($LASTEXITCODE) { exit $LASTEXITCODE }
}

dotnet publish src/NotchFlow.App/NotchFlow.App.csproj -c Release -r $rid -p:Platform=$platform -p:Version=$Version -o "artifacts/publish/$rid"
if ($LASTEXITCODE) { exit $LASTEXITCODE }
Write-Host "Published to artifacts/publish/$rid"

if ($Installer) {
  $iscc = (Get-Command iscc -ErrorAction SilentlyContinue)?.Source
  if (-not $iscc) { $iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" }
  if (-not (Test-Path $iscc)) { throw "Inno Setup 6 not found. Install it from https://jrsoftware.org/isinfo.php" }
  & $iscc /DAppVersion=$Version /DArch=$Arch /DSourceDir=..\artifacts\publish\$rid installer\NotchFlow.iss
  if ($LASTEXITCODE) { exit $LASTEXITCODE }
  Get-ChildItem artifacts/installer/*.exe | ForEach-Object {
    "{0}  {1}" -f (Get-FileHash $_ -Algorithm SHA256).Hash.ToLower(), $_.Name
  }
}

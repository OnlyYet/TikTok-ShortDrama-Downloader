param(
  [string]$Configuration = "Release",
  [ValidateSet("win-x64")][string]$Runtime = "win-x64"
)
$ErrorActionPreference = "Stop"
& (Join-Path $PSScriptRoot "publish-release.ps1") -Configuration $Configuration -Runtime $Runtime
$compiler = Get-Command ISCC.exe -ErrorAction SilentlyContinue
$iscc = if ($compiler) { $compiler.Source } else { "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" }
if (!(Test-Path $iscc)) { throw "Install Inno Setup 6 first: https://jrsoftware.org/isdl.php" }
& $iscc (Join-Path $PSScriptRoot "packaging\installer.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed: $LASTEXITCODE" }
$installer = (Get-ChildItem (Join-Path $PSScriptRoot "artifacts\ShortDramaCN-Setup-*-x64.exe") | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).FullName
$hash = (Get-FileHash $installer -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $installer -Leaf)" | Set-Content (Join-Path $PSScriptRoot "artifacts\SHA256SUMS.txt") -Encoding ascii
Write-Host "Installer: $installer"

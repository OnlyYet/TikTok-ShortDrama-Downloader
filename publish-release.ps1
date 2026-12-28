param(
  [string]$Configuration = "Release",
  [ValidateSet("win-x64")][string]$Runtime = "win-x64"
)
$ErrorActionPreference = "Stop"
& (Join-Path $PSScriptRoot "packaging\prepare-tools.ps1")
$publish = Join-Path $PSScriptRoot "artifacts\publish"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish (Join-Path $PSScriptRoot "ShortDramaCN.csproj") -c $Configuration -r $Runtime --self-contained true -o $publish /p:DebugType=None /p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed: $LASTEXITCODE" }
Write-Host "Published: $publish"

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$tools = Join-Path $root "tools"
$cache = Join-Path $root "artifacts\downloads"
New-Item -ItemType Directory -Force $tools, $cache | Out-Null

function Get-VerifiedFile($Url, $Path, $Sha256) {
  if ((Test-Path $Path) -and ((Get-FileHash $Path -Algorithm SHA256).Hash -eq $Sha256)) { return }
  Invoke-WebRequest -Uri $Url -OutFile $Path
  if ((Get-FileHash $Path -Algorithm SHA256).Hash -ne $Sha256) {
    Remove-Item $Path -Force
    throw "SHA256 mismatch: $Url"
  }
}
Get-VerifiedFile 'https://github.com/yt-dlp/yt-dlp/releases/download/2026.08.19/yt-dlp.exe' (Join-Path $tools 'yt-dlp.exe') '66674953fe251b89f4d08c5f0e35e0728679bd67ab3d7d05c0562af101dd3e7a'
$archive = Join-Path $cache 'ffmpeg.zip'
Get-VerifiedFile 'https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2026-12-27-12-42/ffmpeg-N-130976-g4bb3912254-win64-gpl.zip' $archive 'ae909812df796c5df57ada303423e672dae82475b28d04a63663f03925b14a71'
$expanded = Join-Path $cache 'ffmpeg'
Expand-Archive $archive -DestinationPath $expanded -Force
$ffmpeg = @(Get-ChildItem $expanded -Recurse -Filter ffmpeg.exe)
if ($ffmpeg.Count -ne 1) { throw 'Expected exactly one ffmpeg.exe' }
Copy-Item $ffmpeg[0].FullName (Join-Path $tools 'ffmpeg.exe') -Force
@(
  'yt-dlp: https://github.com/yt-dlp/yt-dlp/releases/tag/2026.08.19',
  "yt-dlp.exe SHA256: $((Get-FileHash (Join-Path $tools 'yt-dlp.exe')).Hash)",
  'FFmpeg build: https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/tag/autobuild-2026-12-27-12-42',
  'FFmpeg source: https://github.com/FFmpeg/FFmpeg/tree/4bb3912254',
  'Build scripts: https://github.com/FFmpeg-Builds/FFmpeg-Builds',
  "ffmpeg.exe SHA256: $((Get-FileHash (Join-Path $tools 'ffmpeg.exe')).Hash)"
) | Set-Content (Join-Path $root 'licenses\TOOL-VERSIONS.txt') -Encoding utf8
$bootstrapper = Join-Path $cache 'MicrosoftEdgeWebview2Setup.exe'
Invoke-WebRequest 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $bootstrapper
$signature = Get-AuthenticodeSignature $bootstrapper
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
  throw 'WebView2 bootstrapper signature verification failed'
}

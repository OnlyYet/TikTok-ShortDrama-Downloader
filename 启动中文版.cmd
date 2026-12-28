@echo off
setlocal
set "app=%LOCALAPPDATA%\Programs\ShortDramaCN\ShortDramaCN.exe"
if not exist "%app%" set "app=%~dp0artifacts\publish\ShortDramaCN.exe"
if not exist "%app%" (
  echo Please install ShortDramaCN or run publish-release.ps1 first.
  pause
  exit /b 1
)
start "" "%app%"

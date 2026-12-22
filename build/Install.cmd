@echo off
rem Copies DeskGlide.exe to %LOCALAPPDATA%\DeskGlide\app and starts it from there, now and at every login (no admin needed).
if not exist "%~dp0DeskGlide.exe" (
  echo DeskGlide.exe isn't next to this file. Right-click the downloaded zip, choose "Extract All...",
  echo and double-click Install.cmd in the extracted folder.
  pause
  exit /b 1
)
rem Unblock first: Windows marks downloaded files and would ask before running them.
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%~dp0.' -File | Unblock-File"
"%~dp0DeskGlide.exe" --install
if errorlevel 1 pause

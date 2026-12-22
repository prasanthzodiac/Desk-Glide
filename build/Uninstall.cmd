@echo off
rem Removes DeskGlide: stops it, removes the shortcuts and the app folder. Your settings stay in %APPDATA%\DeskGlide.
if not exist "%~dp0DeskGlide.exe" (
  echo DeskGlide.exe isn't next to this file. Uninstall DeskGlide in Windows Settings, Apps, Installed apps.
  pause
  exit /b 1
)
"%~dp0DeskGlide.exe" --uninstall
pause

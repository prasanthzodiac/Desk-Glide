@echo off
rem Copies DeskGlide.exe to %LOCALAPPDATA%\DeskGlide\app and starts it from there, now and at every login (no admin needed).
rem Unblock first: Windows marks downloaded files and would ask before running them.
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%~dp0.' -File | Unblock-File"
"%~dp0DeskGlide.exe" --install
if errorlevel 1 pause

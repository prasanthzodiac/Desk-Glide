@echo off
rem Removes DeskGlide: stops it, removes the shortcuts and the app folder. Your settings stay in %APPDATA%\DeskGlide.
"%~dp0DeskGlide.exe" --uninstall
if errorlevel 1 pause

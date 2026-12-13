# DeskGlide 6 is one DeskGlide.exe. DeskGlide 5's auto-update copies only its own file names (this script among them)
# and then starts this script, so it finds the DeskGlide.exe that came in the same, already SHA-256-checked update and
# lets it install itself: shortcuts, startup and the running copy all move to DeskGlide.exe.
param([switch]$ShowWindow)
$exe = Get-ChildItem "$env:LOCALAPPDATA\DeskGlide\update" -Recurse -File -Filter DeskGlide.exe -ErrorAction SilentlyContinue |
  Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $exe) { $exe = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'DeskGlide.exe') -ErrorAction SilentlyContinue }
if ($exe) { Unblock-File -LiteralPath $exe.FullName; Start-Process -FilePath $exe.FullName -ArgumentList '--install'; return }
Add-Type -AssemblyName PresentationFramework
[void][Windows.MessageBox]::Show("DeskGlide couldn't finish updating to version 6. Download it from https://github.com/prasanthzodiac/Desk-Glide/releases and run Install.cmd.", 'DeskGlide')

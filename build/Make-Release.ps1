# Builds release\DeskGlide-<version>.zip and release\SHA256SUMS.txt for DeskGlide 6: DeskGlide.exe (self-contained
# .NET 11, one file), Install.cmd, Uninstall.cmd, README.md, LICENSE, and DeskGlide.ps1, which lets DeskGlide 5's
# auto-update hand over to DeskGlide.exe. Upload both to a GitHub release tagged v<version>.
param([string]$OutDir = (Join-Path (Split-Path $PSScriptRoot) 'release'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot; $proj = Join-Path $root 'src\DeskGlide\DeskGlide.csproj'
$ver = @(([xml](Get-Content -Raw $proj)).Project.PropertyGroup.Version | ? { $_ })[0]
if (-not $ver) { throw "No <Version> in $proj" }
$pub = Join-Path $OutDir "publish-$ver"
& "$env:ProgramFiles\dotnet\dotnet.exe" publish $proj -c Release -o $pub -nologo -v q
if ($LASTEXITCODE) { throw 'dotnet publish failed' }
# Code signing, only when a certificate is configured: DESKGLIDE_SIGN_SHA1 = the thumbprint of a code-signing certificate in
# the Windows certificate store (yours, or one on a smartcard). DESKGLIDE_SIGN_TIMESTAMP overrides the timestamp server.
# Not set: the exe stays unsigned, as before. docs/signing.md: free signing for open source.
if ($env:DESKGLIDE_SIGN_SHA1) {
  $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
  if (-not $signtool) { throw 'DESKGLIDE_SIGN_SHA1 is set, but signtool.exe was not found: install the Windows SDK' }
  $ts = if ($env:DESKGLIDE_SIGN_TIMESTAMP) { $env:DESKGLIDE_SIGN_TIMESTAMP } else { 'http://timestamp.digicert.com' }
  & $signtool.FullName sign /sha1 $env:DESKGLIDE_SIGN_SHA1 /fd sha256 /tr $ts /td sha256 /d DeskGlide "$pub\DeskGlide.exe"
  if ($LASTEXITCODE) { throw 'signtool failed' }
  "Signed DeskGlide.exe"
}
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$name = "DeskGlide-$ver"; $zip = Join-Path $OutDir "$name.zip"
if (Test-Path $zip) { Remove-Item $zip }
$files = "$pub\DeskGlide.exe", "$PSScriptRoot\Install.cmd", "$PSScriptRoot\Uninstall.cmd", "$PSScriptRoot\DeskGlide.ps1", "$root\README.md", "$root\LICENSE"
$z = [IO.Compression.ZipFile]::Open($zip, 'Create')
try { foreach ($f in $files) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $f, "$name/$(Split-Path $f -Leaf)") } } finally { $z.Dispose() }
$sha = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
Set-Content (Join-Path $OutDir 'SHA256SUMS.txt') "$sha  $name.zip" -Encoding ASCII
"Built $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
"SHA256 $sha"

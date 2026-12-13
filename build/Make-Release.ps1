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

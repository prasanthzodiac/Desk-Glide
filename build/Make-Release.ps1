# Builds, in release\: DeskGlide-<version>.zip (DeskGlide.exe, self-contained .NET 11 in one file, Install.cmd,
# Uninstall.cmd, README.md, the licenses, and DeskGlide.ps1, which lets DeskGlide 5's auto-update hand over to DeskGlide.exe),
# DeskGlide-Setup.exe (the same exe: double-clicked, it installs itself; the name has no version, so the README's download link
# always gives the latest) and, for the Microsoft Store, DeskGlide-<version>.msix; then SHA256SUMS.txt. Upload them to a GitHub release tagged v<version>. docs/store.md.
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
function Sdk($exe) { Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\$exe" -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1 }
if ($env:DESKGLIDE_SIGN_SHA1) {
  $signtool = Sdk 'signtool.exe'
  if (-not $signtool) { throw 'DESKGLIDE_SIGN_SHA1 is set, but signtool.exe was not found: install the Windows SDK' }
  $ts = if ($env:DESKGLIDE_SIGN_TIMESTAMP) { $env:DESKGLIDE_SIGN_TIMESTAMP } else { 'http://timestamp.digicert.com' }
  & $signtool.FullName sign /sha1 $env:DESKGLIDE_SIGN_SHA1 /fd sha256 /tr $ts /td sha256 /d DeskGlide "$pub\DeskGlide.exe"
  if ($LASTEXITCODE) { throw 'signtool failed' }
  "Signed DeskGlide.exe"
}
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$name = "DeskGlide-$ver"; $zip = Join-Path $OutDir "$name.zip"
if (Test-Path $zip) { Remove-Item $zip }
$files = "$pub\DeskGlide.exe", "$PSScriptRoot\Install.cmd", "$PSScriptRoot\Uninstall.cmd", "$PSScriptRoot\DeskGlide.ps1", "$root\README.md", "$root\LICENSE", "$root\THIRD-PARTY-NOTICES.txt"
$z = [IO.Compression.ZipFile]::Open($zip, 'Create')
try { foreach ($f in $files) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $f, "$name/$(Split-Path $f -Leaf)") } } finally { $z.Dispose() }
$out = @($zip)

# The download for people: opens the installer's window. Also for an EXE listing in the Microsoft Store, which runs it with
# --install --silent; there it must be signed.
$exe = Join-Path $OutDir 'DeskGlide-Setup.exe'; Copy-Item "$pub\DeskGlide.exe" $exe -Force; $out += $exe

# Microsoft Store, MSIX listing: build\msix\AppxManifest.xml with the identity Partner Center shows under Product identity
# (DESKGLIDE_MSIX_NAME, DESKGLIDE_MSIX_PUBLISHER = its "CN=...", DESKGLIDE_MSIX_PUBLISHER_NAME); test values without them.
# Left unsigned: the Store signs it. Needs makeappx.exe from the Windows SDK.
$makeappx = Sdk 'makeappx.exe'
if (-not $makeappx) { "makeappx.exe not found (Windows SDK): no MSIX" } else {
  $stage = Join-Path $OutDir "msix-$ver"; if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
  # as separate files, not one exe that unpacks itself: starts faster, and the Store can check every file
  & "$env:ProgramFiles\dotnet\dotnet.exe" publish $proj -c Release -o $stage -nologo -v q -p:PublishSingleFile=false -p:IncludeAllContentForSelfExtract=false -p:EnableCompressionInSingleFile=false -p:DebugType=none
  if ($LASTEXITCODE) { throw 'dotnet publish (MSIX) failed' }
  Copy-Item "$root\LICENSE", "$root\THIRD-PARTY-NOTICES.txt" $stage   # no README: it describes the version from GitHub. Open help shows the web page
  Copy-Item "$PSScriptRoot\msix\Assets" $stage -Recurse   # the logos, from build\logo\deskglide.svg
  $v = [version]$ver; $v4 = "$($v.Major).$($v.Minor).$([math]::Max($v.Build, 0)).0"   # the Store wants the 4th part 0
  $m = (Get-Content -Raw "$PSScriptRoot\msix\AppxManifest.xml").Replace('$VERSION$', $v4)
  $m = $m.Replace('$NAME$', $(if ($env:DESKGLIDE_MSIX_NAME) { $env:DESKGLIDE_MSIX_NAME } else { 'DeskGlide' }))
  $m = $m.Replace('$PUBLISHER$', $(if ($env:DESKGLIDE_MSIX_PUBLISHER) { $env:DESKGLIDE_MSIX_PUBLISHER } else { 'CN=DeskGlide' }))
  $m = $m.Replace('$PUBLISHERNAME$', $(if ($env:DESKGLIDE_MSIX_PUBLISHER_NAME) { $env:DESKGLIDE_MSIX_PUBLISHER_NAME } else { 'DeskGlide' }))
  [IO.File]::WriteAllText("$stage\AppxManifest.xml", $m)
  $msix = Join-Path $OutDir "$name.msix"
  & $makeappx.FullName pack /d $stage /p $msix /o | Out-Null
  if ($LASTEXITCODE) { & $makeappx.FullName pack /d $stage /p $msix /o; throw 'makeappx failed' }
  $out += $msix
}

$sums = foreach ($f in $out) { "$((Get-FileHash $f -Algorithm SHA256).Hash.ToLower())  $(Split-Path $f -Leaf)" }
Set-Content (Join-Path $OutDir 'SHA256SUMS.txt') $sums -Encoding ASCII
foreach ($f in $out) { "Built $f ($([math]::Round((Get-Item $f).Length / 1MB, 1)) MB)" }
$sums

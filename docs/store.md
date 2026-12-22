# DeskGlide in the Microsoft Store

`build/Make-Release.ps1` builds both kinds of Store package in `release\`:

| | MSIX (`DeskGlide-<version>.msix`) | EXE (`DeskGlide-<version>.exe`) |
|---|---|---|
| Signing | the Store signs it | you must sign it first ([signing.md](signing.md)) |
| Where it is hosted | uploaded to Partner Center | your own fixed HTTPS link per version |
| Updates | the Store | DeskGlide's own updater, and a new link in Partner Center |
| Risk | Microsoft reviews its restricted capabilities by hand | none special |

In Partner Center these are two different kinds of product, each with its own reserved name. Start with the MSIX: it needs
no certificate. Keep the EXE for the case where the review refuses the MSIX.

## Before either

1. Open a developer account at <https://storedeveloper.microsoft.com> (free; ID and selfie check for an individual).
2. Publish a privacy policy page. DeskGlide uses the network, so the Store asks for its address. It can say what is true:
   DeskGlide talks only to your other PC, encrypted, and to GitHub to look for updates (not in the MSIX); it collects nothing.
3. Have ready: a description, screenshots (at least 1366 x 768), `build/store/logo-300.png`, and answers for the age-rating questions.

## MSIX

1. In Partner Center: New product, **MSIX or PWA app**, reserve the name.
2. Open **Product identity** and build with its three values, exactly as shown there:

   ```powershell
   $env:DESKGLIDE_MSIX_NAME = '<Package/Identity/Name>'
   $env:DESKGLIDE_MSIX_PUBLISHER = '<Package/Identity/Publisher, starts with CN=>'
   $env:DESKGLIDE_MSIX_PUBLISHER_NAME = '<Package/Properties/PublisherDisplayName>'
   .\build\Make-Release.ps1
   ```

   Without them the package carries test values and Partner Center refuses it.
3. Upload `release\DeskGlide-<version>.msix` under Packages.
4. Submission options asks why each restricted capability is needed:
   - `runFullTrust`: "Desktop app. It shares one keyboard and mouse between two PCs (low-level input hooks and SendInput),
     switches the monitor's input over DDC/CI and streams sound."
   - `allowElevation`: "Optional. When the user turns on admin control, Windows asks for permission once to install the
     service that lets the user's other PC operate UAC prompts and the lock screen. Off by default."
   - `unvirtualizedResources`: "Settings stay in %APPDATA%\DeskGlide, shared with the version from GitHub."
5. Notes for certification: say that DeskGlide needs two PCs on one network, and how to pair them.

If `allowElevation` is refused, a Store version without admin control is the fallback: remove the capability from
`build/msix/AppxManifest.xml` and hide the switch when `Install.Packaged` is true.

Removing the MSIX can't remove admin control's service. Say in the description: turn admin control off before uninstalling.

## EXE

1. Sign: set `DESKGLIDE_SIGN_SHA1`, run `Make-Release.ps1`, or get the exe signed by SignPath.
2. Attach `DeskGlide-<version>.exe` to the GitHub release `v<version>`. Never replace that file afterwards: a new build is a new version.
3. In Partner Center: New product, **EXE or MSI app**, then a package with
   - Package URL: `https://github.com/prasanthzodiac/Desk-Glide/releases/download/v<version>/DeskGlide-<version>.exe`
   - Architecture: x64. Language: English. App type: EXE.
   - Installer parameters: `--install --silent`
   - Return codes: 0 = installation successful. 1 = failed.

## Still to try before submitting

- Install the MSIX on a test PC: sound, the edge, files, firewall without prompts, start with Windows, admin control.
- `DeskGlide-<version>.exe --install --silent`, then uninstall from Settings > Apps.
- The Windows App Certification Kit (`appcert.exe`, in the Windows SDK) on the MSIX.

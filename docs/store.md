# DeskGlide in the Microsoft Store

Checked against [Microsoft Store Policies 7.20](https://learn.microsoft.com/windows/apps/publish/store-policies) (in force since October 22, 2026)
and the [capability rules](https://learn.microsoft.com/windows/apps/package-and-deploy/app-capability-declarations).

`build/Make-Release.ps1` builds both kinds of Store package in `release\`:

| | MSIX (`DeskGlide-<version>.msix`) | EXE (`DeskGlide-Setup.exe`) |
|---|---|---|
| Signing | the Store signs it | you must sign it first ([signing.md](signing.md)), and the program files packed inside it too (10.2.9) |
| Where it is hosted | uploaded to Partner Center | your own fixed HTTPS link per version |
| Updates | the Store | a new link in Partner Center, and DeskGlide's own updater |
| Admin control | left out: the Store generally doesn't take services (10.2.4) | in it: must be named in the certification notes, and may be refused |

**Use the MSIX.** It needs no certificate and asks for `runFullTrust`, which every desktop app needs, and `globalMediaControl` (what plays). In Partner
Center the two are different kinds of product, each with its own reserved name.

## What the policies ask, and where DeskGlide stands

| Policy | Asks for | DeskGlide |
|---|---|---|
| 10.1.1 | a unique name; limits and needed devices in the description | reserve "DeskGlide"; the listing below says two PCs |
| 10.1.3 | at most 7 search terms, no other product's name | below |
| 10.1.5, 10.2.4 | no leading people to drivers or services; needed software named first | MSIX: no service, no VB-Cable link; the second PC is the listing's first sentence |
| 10.2.7 | uninstalls cleanly | MSIX: settings are in the package's folder and go with it |
| 10.2.8 | consent before changing Windows' settings | nothing runs before **Agree and continue** on the setup guide's second page; starting with Windows is off until the user turns it on (MSIX) |
| 10.3 | can be tested | notes for certification below |
| 10.5.1 | a privacy policy, always for desktop apps | [PRIVACY.md](../PRIVACY.md), linked on the setup guide's second page, where the user agrees to it, and on the Help page |
| 10.5.4 | personal information sent encrypted | everything between two DeskGlide 6 PCs once they have found each other, but the Wake-on-LAN packets |
| 10.6 | only the capabilities it needs | `runFullTrust`, and `globalMediaControl` for the control center (title, cover, play and pause) |
| 10.14 | company account if you act for a business | individual account for a personal project |
| 11.11 | age rating | answer the questionnaire: no content, no chat, no purchases, no location |

## Steps

1. Open a developer account at <https://storedeveloper.microsoft.com> (free; ID and selfie check for an individual).
2. Push this repository, so that <https://github.com/prasanthzodiac/Desk-Glide/blob/main/PRIVACY.md> opens. Partner Center asks for that address.
3. New product, **MSIX or PWA app**, reserve the name.
4. Open **Product identity** and build with its three values, exactly as shown there. Without them the package carries test
   values and Partner Center refuses it.

   ```powershell
   $env:DESKGLIDE_MSIX_NAME = '<Package/Identity/Name>'
   $env:DESKGLIDE_MSIX_PUBLISHER = '<Package/Identity/Publisher, starts with CN=>'
   $env:DESKGLIDE_MSIX_PUBLISHER_NAME = '<Package/Properties/PublisherDisplayName>'
   .\build\Make-Release.ps1 -OutDir .\release\store   # its own folder: the files published on GitHub stay as they are
   ```

5. Upload `release\store\DeskGlide-<version>.msix` under Packages, the texts below, the pictures in `build/store/`.
6. Submission options, why `runFullTrust` is needed: "DeskGlide is a desktop (WPF) app. It shares one keyboard and mouse between
   the user's two PCs with low-level input hooks and SendInput, switches the monitor's input over DDC/CI and streams sound with
   WASAPI. These Windows APIs need full trust."

## Listing

**Category:** Utilities & tools. **Price:** free. **Search terms:** keyboard sharing, mouse sharing, two PCs, monitor switch, DDC/CI, multiple computers, software KVM

**Short description:** One keyboard, mouse and monitor for two Windows PCs.

**Description:**

> Needs two Windows PCs with DeskGlide running on both, on the same network. For the monitor to switch by itself, both must be
> connected to it and it must support DDC/CI.
>
> Move the mouse off the edge of the screen and carry on typing on your other PC. The monitor changes its input to the PC that
> has the mouse, and the sound follows to your headphones.
>
> - One keyboard and mouse for both PCs
> - The monitor switches by itself; no hardware switch
> - Hear both PCs in one pair of headphones
> - Copy text, pictures and files on one PC, paste on the other
> - See when an app on the PC you can't see wants you, by its name only
> - A control center for both PCs: what plays, play and pause, volume and quick switches
> - Pair once with a code; keyboard, mouse, sound and files are encrypted
> - No account, no cloud, no ads. DeskGlide collects nothing
>
> Good to know: exactly two PCs, Windows only. The lock screen, administrator windows and permission prompts of the other PC can't
> be controlled. Using the headset's microphone on the other PC needs a virtual audio cable there, which is not included.

**Notes for certification:**

> DeskGlide needs two Windows PCs (or a PC and a virtual machine with a bridged network) on the same private network. No account.
> 1. Install and open DeskGlide on both and choose "Agree and continue" on the second page. On PC 1 choose "Show a code on this PC", type that code on PC 2 and choose Pair.
> 2. In step 4 of the setup guide pick the PC the keyboard and mouse are plugged into and choose "Right", then finish the guide.
> 3. Move the mouse off the right edge of that PC's screen: it now controls the other PC. Move back across the edge, or press Ctrl+Alt+Pause.
> 4. The monitor's input switches only on a monitor with DDC/CI that is connected to both PCs; everything else works without one.
> Alerts: while the mouse is on PC 2, a notification on PC 1 shows its app's name on PC 2. DeskGlide reads only that name, through Windows' accessibility interface.
> With one PC only, the setup guide and all settings pages can be opened. DeskGlide installs no driver and no service.
> Optional and not included: the microphone feature works only if the user has a virtual audio cable installed.

## Before you submit

- Install the MSIX on both PCs and try: pairing, the edge, sound, files, no firewall prompt, Start with Windows.
- Run the Windows App Certification Kit on it, in an administrator terminal:

  ```powershell
  & "${env:ProgramFiles(x86)}\Windows Kits\10\App Certification Kit\appcert.exe" test -appxpackagepath .\release\store\DeskGlide-6.0.0.msix -reportoutputpath "$env:TEMP\deskglide-wack.xml"
  ```

## EXE, only if the MSIX is refused

1. Sign: set `DESKGLIDE_SIGN_SHA1` and run `Make-Release.ps1`, or get it signed by SignPath. The Store wants the program files inside
   the exe signed too; .NET's are, `DeskGlide.dll` and `Concentus.dll` are not yet.
2. Attach `DeskGlide-Setup.exe` to the GitHub release `v<version>`. Never replace that file afterwards: a new build is a new version.
3. New product, **EXE or MSI app**, then a package with
   - Package URL: `https://github.com/prasanthzodiac/Desk-Glide/releases/download/v<version>/DeskGlide-Setup.exe`
   - Architecture: x64. Language: English. App type: EXE.
   - Installer parameters: `--install --silent`
   - Return codes: 0 = installation successful. 1 = failed.
4. Name the admin control service in the notes for certification: optional, off by default, installed only after Windows' permission prompt.

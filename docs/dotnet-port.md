# DeskGlide 6: port to .NET 11

Branch `dotnet`. `main` keeps shipping 5.3.x until 6.0 matches it feature for feature.

## Decisions

- **.NET 11, self-contained, single file, win-x64.** Nothing to install on either PC (a company laptop
  can't always install the .NET runtime). About 70 MB instead of 140 KB.
- **One exe, several modes.** `DeskGlide.exe` is the app; `--service` the admin control service,
  `--helper` its helper on the sign-in screen, `--selftest` the self-test. Admin control copies the same
  exe to Program Files instead of compiling C# on the user's PC with csc.exe as 5.x does.
- **Same settings, same wire protocol.** `%APPDATA%\DeskGlide\config.json` (DPAPI-protected keys) and
  every network message stay as in 5.3.x, so an upgraded PC keeps its pairing and still talks to a
  PC on 5.3.x while the other one updates.
- **Self-test stays built in** (`--selftest`), no test framework: the user can run it on either PC, and
  it must not disturb a running DeskGlide (separate ports, no real input injection).
- **No new dependencies** except Microsoft's `System.ServiceProcess.ServiceController` for the service and `Concentus` 2.2.3 (Opus in pure managed code, MIT, no native DLL) for sound.

## Layout

```
DeskGlide.slnx
src/DeskGlide/
  Program.cs            mode switch: app, --service, --helper, --selftest, --install, --uninstall
  App/                  window (XAML), tray, state, settings file, pairing, setup guide, updater
  Link/                 keyboard and mouse sharing (Link, Conn, Reliable, Coalescer, KeyMap, HookWatch, ...)
  Audio/                capture, playback, jitter buffer, microphone, VB-Cable
  Transfer/             files and clipboard (Files, Clip)
  Monitor/              DDC/CI input switching, monitor list
  Net/                  control channel, crypto, network adapters
  Admin/                service, helper, pipe, pairing with the service
  Native/               Win32 declarations
  SelfTest/             the checks from DeskGlide.ps1 -Test, ported
Install.cmd             unblocks, runs DeskGlide.exe --install
Make-Release.ps1        dotnet publish, zip, SHA256SUMS
```

## Order of work

1. Scaffold the project; move DeskGlide.cs, DeskGlideService.cs and DeskGlideHelper.cs in, split by area.
2. Port DeskGlide.ps1 (app logic, window, tray, install, updater) to C#.
3. Port the self-test; check it passes and behaves like 5.3.7 on both PCs.
4. Upgrade path: 5.3.x's updater must be able to install 6.0 (it expects DeskGlide.ps1 in the zip):
   ship a small DeskGlide.ps1 in the 6.0 zip that hands over to DeskGlide.exe --install.
5. Then the roadmap: Phase 1 (other PC's log, previous log kept, fetch once, safe self-test),
   Phase 2 (resumable transfers, drag across the edge, headphones follow, Opus, wake the other PC,
   health card), Phase 3 (code signing, admin control repairs itself). 3+ PCs: dropped (two PCs only).
6. Later, after Phase 3: Phase 4: rules by app, portable install (USB stick), phone as remote, and a Mac or Linux PC.

## Status

- [x] .NET 10 and 11 SDKs on the build PC
- [x] scaffold (src/DeskGlide, .NET 11, builds)
- [x] engine moved: DeskGlide.cs, DeskGlideService.cs, DeskGlideHelper.cs split into one file per type by area
- [x] app logic ported: settings, control channel, pairing, monitor, sound, files and clipboard, Link, hotkeys, updater,
      install/uninstall, admin control setup (src/DeskGlide/App, Admin/AdminClient.cs); runs headless
- [x] window and tray ported (App/MainWindow.xaml, Tray.cs; `--shot <png> [--theme light]` renders the window safely beside a running copy)
- [x] self-test ported and passing (310 checks)
- [x] Phase 1: other PC's log, previous log kept, Copy diagnostics, fetch once, quieter hook watchdog
- [x] Phase 2: resumable transfers (`resume` in cx; a cut transfer keeps `.partial-<hash>` in the drop folder and continues there, retried for 2 min)
- [x] Phase 2: drag across the edge (`drag` in cx, `dr` in the state message: App/Drag.cs); needs testing by hand on two PCs
- [x] Share a window built (Windows.Graphics.Capture, `share` in cx), then removed: not needed with one monitor; target back to `net11.0-windows`
- [x] Phase 3: admin control repairs itself (Health card: 5.x service, older build or no answer; `--service-repair`, one prompt, pairing kept)
- [x] Phase 3: code-signing prep (`Make-Release.ps1` signs when `DESKGLIDE_SIGN_SHA1` is set; docs/signing.md); applying is the user's step
- [x] Microsoft Store packages (MSIX and a versioned exe with `--install --silent`): docs/store.md; not submitted, not installed anywhere yet
- [x] new logo (build/logo/deskglide.svg)
- [ ] tested on both PCs

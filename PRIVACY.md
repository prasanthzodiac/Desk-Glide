# DeskGlide privacy policy

Last changed: 22 December 2026. It covers the DeskGlide app for Windows, from the Microsoft Store and from GitHub.

**DeskGlide collects nothing. There is no account, no server of ours, no advertising, no analytics and no tracking.** It connects two PCs of yours directly with each other.

## What goes from one of your PCs to the other

Only after you paired them with a code, and only to that PC:

| What | When |
|---|---|
| Keyboard and mouse input | while the mouse is on the other PC |
| Sound | while you have sound sharing on |
| Microphone | only if you turn it on; it is off at first |
| Text, pictures and files you copy, and their names | text and pictures when the mouse goes to the other PC, files when you paste them there; copying files has its own switch |
| PC names, network and MAC addresses, monitor names and inputs, DeskGlide's settings and version | while DeskGlide runs, so the two find each other and stay the same |
| DeskGlide's log | when you click **Get log** on the other PC |

Keyboard, mouse, sound, microphone, text, pictures and files are encrypted (AES-256) with a key made from your pairing code. The messages in which the PCs find each other are signed, and encrypted too once both PCs run DeskGlide 6. They are sent to your local network, so until then others on it could read what they hold: PC names, settings and the names of copied files.

## What is stored, and where

On your PCs only: the settings and pairing key (encrypted for your Windows account), a log of what DeskGlide did (no keys typed, no contents), and the files you fetched, in `Downloads\DeskGlide`.

- From the Microsoft Store: settings and log are in the app's own folder. Uninstalling removes them.
- From GitHub: they are in `%APPDATA%\DeskGlide`. Uninstalling keeps them; delete the folder to remove them.

## What goes to others

- **From the Microsoft Store:** nothing. Microsoft installs and updates the app under its own [privacy statement](https://privacy.microsoft.com/privacystatement).
- **From GitHub:** once a day DeskGlide asks GitHub whether there is a newer version, and downloads it if you say so. GitHub sees your IP address, under its own [privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement).
- A link you click in the app opens in your browser.

## Your choices

Each kind of sharing has its own switch in DeskGlide. **Pause** stops the monitor and sound, **Unpair** ends the connection and forgets the key, and quitting DeskGlide stops it (admin control, which only the version from GitHub has, runs until you turn it off).

## Children

DeskGlide isn't made for children and collects no information from anyone.

## Questions

Open an issue at <https://github.com/prasanthzodiac/Desk-Glide/issues>. Please don't put private information in it: issues are public. Changes to this policy are published on this page.

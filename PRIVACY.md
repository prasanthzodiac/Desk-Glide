# DeskGlide privacy policy

Last changed: 24 December 2026. It covers the DeskGlide app for Windows, from the Microsoft Store and from GitHub.

**DeskGlide collects nothing. There is no account, no server of ours, no advertising, no analytics and no tracking.** It connects two PCs of yours directly with each other.

On a new PC nothing in this policy happens before you choose **Agree and continue** in the setup guide.

## What goes from one of your PCs to the other

Only after you paired them with a code, and only to that PC:

| What | When |
|---|---|
| Keyboard and mouse input | while the mouse is on the other PC |
| Sound | while sound sharing is on and the headphones are at the other PC |
| Microphone | only if you turn it on; it is off at first |
| Text and pictures you copy, passwords you copy included. Text comes with its formatting, which can hold the address of the web page it is from | when the mouse goes to the other PC |
| Files you copy or drag across | when the mouse goes to the other PC |
| Names, number and size of the files you copy, and that you copied text or a picture | as soon as you copy |
| The name of an app that shows a notification or flashes in the taskbar, never what the notification says | while the mouse is on the other PC, unless you turn **Alerts from the PC you can't see** off |
| Title, artist, cover picture and playing state of what plays | only while the control center is open on the other PC |
| PC names, network and MAC addresses, monitor names and inputs, how long the PC has been unused, DeskGlide's settings and version | all the time DeskGlide runs, so the two find each other and stay the same |
| DeskGlide's log, the one from its previous start, the admin control service's log and the settings without the keys | when you click **Get log** on the other PC |

The switch **Copy and paste between the PCs** turns all copying off. Most settings are shared: the microphone turned on at one PC is on for both.

Keyboard, mouse, sound, microphone, text, pictures and files are encrypted (AES-256) with a key made from your pairing code.

The messages in which the PCs find each other (the last five kinds in the table, without the log and the cover picture) are broadcast on every network the PC is connected to, from the moment a pairing code is shown or typed. They are signed, and encrypted once both PCs run DeskGlide 6. Before that, and for the first messages while pairing, others on the network could read them. So could they see the short messages that wake a sleeping PC (Wake-on-LAN, on unless you turn it off), which hold its MAC address. Use DeskGlide on networks you trust.

## What DeskGlide does on each PC

It watches the clipboard and the mouse, and while the mouse is on the other PC also which apps show notifications or flash (only their names are read), holds keyboard and mouse input back while the mouse is on the other PC, switches the monitor's input, mutes other apps while their sound plays on the other PC, keeps a PC awake while you use it from the other one, and starts with Windows unless you turn that off. The version from GitHub adds shortcuts and an entry under Installed apps, and, only if you ask for it, the admin control service.

## What is stored, and where

On your PCs only:

- **Settings**, with the names and addresses of your PCs. The pairing keys in them are encrypted for your Windows account; the rest is not.
- **Logs** of what DeskGlide did: times, PC names, addresses, monitor names and the names of copied files. No keys you typed, nothing you copied and not which apps sent alerts or what played. Logs you got from the other PC are kept in `peer-logs`.
- **Files you got from the other PC**, in `Downloads\DeskGlide`. A transfer that was cut off leaves a `.partial-` folder there, until it is finished or a later transfer clears it away.
- **Admin control**, if you set it up: its key, settings and log in `C:\ProgramData\DeskGlide\service`. They go when you remove it.

From the Microsoft Store, settings and logs are in the app's own folder and go when you uninstall it. From GitHub, they are in `%APPDATA%\DeskGlide` and stay when you uninstall, unless you choose **Remove my settings too**. Received files always stay: they are yours.

## What goes to others

- **From the Microsoft Store:** nothing. Microsoft installs and updates the app under its own [privacy statement](https://privacy.microsoft.com/privacystatement).
- **From GitHub:** once a day DeskGlide asks GitHub whether there is a newer version, and downloads it if you say so. GitHub sees your IP address, under its own [privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement).
- A link you click in the app opens in your browser.
- **Copy the result**, after checking your monitor, puts its model and abilities, your Windows version and your graphics card on your clipboard. It goes nowhere unless you paste it.
- **Copy diagnostics** puts a text for a bug report on your clipboard, with PC names, addresses, settings (not the keys) and the last log lines. It goes nowhere unless you paste it; read it before you post it.
- If DeskGlide crashes, Windows may send Microsoft a crash report, as for any app. You control that in Windows' privacy settings.

## Your choices

Each kind of sharing has its own switch in DeskGlide.

- **Pause** stops the monitor, sound and microphone. Keyboard, mouse and copying go on.
- **Unpair** ends the connection and forgets the key on that PC, and offers to remove admin control there. Do it on both PCs.
- **Quitting** DeskGlide stops everything except admin control, which runs until you turn it off.

## Children

DeskGlide isn't made for children and collects no information from anyone.

## Questions

Open an issue at <https://github.com/prasanthzodiac/Desk-Glide/issues>. Please don't put private information in it: issues are public. Changes to this policy are published on this page.

# Code signing

An unsigned `DeskGlide.exe` makes Windows SmartScreen warn on first run ("Windows protected your PC"), and some company
PCs refuse it. Signing removes "Unknown publisher"; the SmartScreen warning fades as signed downloads build reputation.

## Signing a release here

`build/Make-Release.ps1` signs `DeskGlide.exe` before zipping when `DESKGLIDE_SIGN_SHA1` is set to the thumbprint of a
code-signing certificate in the Windows certificate store (it needs `signtool.exe` from the Windows SDK). It timestamps
with DigiCert's server unless `DESKGLIDE_SIGN_TIMESTAMP` names another. Without the variable nothing changes: the exe
stays unsigned.

```powershell
$env:DESKGLIDE_SIGN_SHA1 = '<certificate thumbprint>'
.\build\Make-Release.ps1
```

## Free signing for open source: SignPath Foundation

SignPath Foundation signs open-source projects for free. The certificate is theirs: Windows shows the publisher as
"SignPath Foundation", not your name. Signing happens on their service from a CI build, not with signtool here.

What they ask for (see signpath.org/terms; the page is still marked as a draft):

- an OSI license (DeskGlide: MIT), no closed-source parts, no malware or unwanted software;
- a project that is maintained and already released (DeskGlide 5.3.6 is), with its features described on the download page;
- binaries built by an automated, verifiable build of the repository: DeskGlide needs a GitHub Actions workflow that runs
  `dotnet publish` (today releases are built on a PC), and its build scripts get reviewed too;
- MFA on GitHub and on SignPath for everyone on the team, and team roles: authors, reviewers, approvers (for a one-person
  project, you in each role);
- each release approved by hand before it is signed;
- a page titled "Code signing policy" linked from the README and the releases page, with the line "Free code signing
  provided by SignPath.io, certificate by SignPath Foundation", the team roles, and a privacy statement (DeskGlide sends
  nothing anywhere but to your other PC and GitHub's update check);
- software that announces system changes and can be uninstalled (admin control explains the Ctrl+Alt+Del policy before
  changing it; `Uninstall.cmd` removes everything).

Steps:

1. Turn on two-factor authentication on your GitHub account.
2. Apply at signpath.org (the Apply page) with the repository link github.com/prasanthzodiac/Desk-Glide.
3. When accepted: add the "Code signing policy" page, install SignPath's GitHub app on the repository, add the API token
   they give you as a repository secret, and add a release workflow that builds `DeskGlide.exe` and submits it with
   SignPath's GitHub action. Approve each signing request in SignPath, then attach the signed exe's zip to the release.

Paid alternative that works with `Make-Release.ps1` as it is: an open-source code-signing certificate in your own name
(for example Certum's), kept on its smartcard; set `DESKGLIDE_SIGN_SHA1` to its thumbprint.

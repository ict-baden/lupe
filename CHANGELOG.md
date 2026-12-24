# Changelog

All notable changes to Lupe. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), versions follow [Semantic Versioning](https://semver.org/). The release notes of each version are its section below.

## [Unreleased]

## [1.1.0] – 2026-12-24

New: the history as an Excel workbook, a replacement for the GS1 separator when typing, and the image name or JSON on the command line. Updating is recommended for everyone: the new version of the recognition library fixes a memory error (see *Security*). Settings files, the history, the exit codes and the format of the command-line output from 1.0.0 stay valid.

On macOS, Lupe is still only partly tested: on a real Mac (Apple Silicon), the screen scan and the shortcut have now been tried as well; typing, a real camera, several monitors and Intel Macs have not ([Limitations](https://github.com/ict-baden/lupe/blob/v1.1.0/docs/limitations.md#linux-and-macos)). Where another change below has not been tried on a real system, its entry says so.

### Security
- MaxiCode: a crafted or damaged code whose content ends in the middle of a number or a change of character set made the recognition read past the end of its buffer and return the few bytes found there as content. zxing-cpp 3.2.2 no longer does; such a code is not read. Version 1.0.0 is affected.
- .NET 10.0.16 (1.0.0: 10.0.15), the security update of December 2026, in the packages that include .NET.

### Added
- *History › Export …* writes an Excel workbook (`.xlsx`): time as a date cell, contents always as text. In the CSV file, Excel turned digits into numbers – a GTIN lost its leading zero, an SSCC its last digits. Checked in Excel (opened and read by a script, German version), with the validator of the Open XML SDK and with openpyxl, ExcelDataReader and ClosedXML; not opened in LibreOffice yet ([Data & privacy](https://github.com/ict-baden/lupe/blob/v1.1.0/docs/data-and-privacy.md#export)).
- *Settings › On a detected code › GS1 separator*: a character that is typed in place of the group separator in GS1 codes, e.g. `|` – so batch and expiry date stay apart in the target field (`10CH-4711|17271231`). Default: leave it out, as before. The clipboard, the history and links keep the original; in the settings file: `TypeGroupSeparator` ([Settings](https://github.com/ict-baden/lupe/blob/v1.1.0/docs/settings.md#on-a-detected-code)).
- Command line: `read --with-file` puts the path of the image in front of every line, and `read --json` prints one line of JSON per image, with its codes, their position and the error if it could not be read. JSON arrives unchanged through every console code page and pipe. Without these options, the output is the same as before ([Command line](https://github.com/ict-baden/lupe/blob/v1.1.0/docs/command-line.md#json)).
- Screen scan without a mouse: in the selection, <kbd>Enter</kbd> or <kbd>Space</kbd> takes the whole monitor under the mouse pointer, like a click without dragging, or the main monitor if the mouse has not been used.
- Every file listed in `SHA256SUMS.txt` has a build attestation from GitHub: `gh attestation verify <file> -R ict-baden/lupe` checks that the workflow of this repository built it, and from which commit ([Installation › Checksum and origin](https://github.com/ict-baden/lupe/blob/v1.1.0/docs/installation.md#checksum-and-origin)). The files are still not code-signed.

### Changed
- *History*: the button *Export as CSV …* is now called *Export …* and suggests the Excel workbook. CSV is the second type in the dialog, its content is unchanged. The message names the number of exported entries.
- Default link rule: it now also matches addresses in capitals (`HTTPS://EXAMPLE.ORG/A1`), as many QR codes contain them. Existing settings files keep their rules; put `(?i)` in front of the pattern `^https://\S+$` to get the same.
- zxing-cpp 3.2.2 (1.0.0: 3.1.1) for reading codes, Avalonia 12.2.2 for the interface and FlashCap 1.14.0 for the camera on Linux; *About* and `THIRD-PARTY-NOTICES.txt` name the new versions.
- Documentation: [Settings](https://github.com/ict-baden/lupe/blob/v1.1.0/docs/settings.md#the-settings-file) now describes every key of the settings file, the language and the shortcut on macOS. [Data & privacy](https://github.com/ict-baden/lupe/blob/v1.1.0/docs/data-and-privacy.md) says where the single `Lupe.exe` unpacks its libraries, and that QR codes for two-factor authentication and Wi-Fi put a key or a password into the history. Corrected: *Type* under *Camera, file and clipboard* works for the camera, the command line follows the language set in Lupe, and what has been tried on a real Mac.
- `SECURITY.md` and the issue chooser: without a GitHub account, vulnerabilities are reported by email to security@ict-baden.de (policy: https://ict-baden.de/en/security/) instead of through the contact page. Customers with a support contract also receive security fixes for the previous major version until twelve months after its successor appears.
- CI: every action is pinned to a full commit and the container images of the zxing-cpp build to a digest, so a moved tag cannot bring foreign code into the packages; the run stops at one that is not. A test compares all places that name a package version, and Dependabot no longer mixes shipped packages with test packages.
- `CLAUDE.md` no longer refers to internal repositories; it points to `CONTRIBUTING.md` and `docs/development.md`.

### Fixed
- **MSI: a silent installation never restarts the computer by itself.** When a file was in use during `msiexec … /qn`, Windows Installer restarted the computer at once, without asking. The package now suppresses that and returns exit code 3010 (successful, restart required) instead. Versions up to 1.0.0 need `/norestart` for the same effect, also when they are being uninstalled.
- macOS screen scan: on a second desktop with an app in full screen (e.g. Chrome), the shortcut ⌥⌘Q showed the selection on the desktop of the Lupe window instead of the current one. The selection, the choice of several codes and the notification now appear on the current desktop, also over an app in full screen. While they are shown, Lupe has no Dock icon; macOS only lets such windows over another app in full screen then. Tested on a real Mac (Apple Silicon, macOS 26).
- Link rules: a pattern with catastrophic backtracking (`^([A-Z0-9]+-?)+$` on GS1 codes) took up to 0.1 s for every entry each time the page *History* was built – with 1,000 entries, the window froze for well over a minute. Lupe now evaluates such a pattern without backtracking as soon as it runs into the time limit. Codes that did not match only because of the limit now do.
- Typing: control characters in a code that no key can type, such as the group separator in GS1 codes, were left out without a word. The result now says so.
- Choice of several codes: <kbd>Enter</kbd> on *Cancel* or *Copy all* ran the actions for the selected code – with *Type* on, it was typed into the other program. It now presses the button that has the focus; in the list it still takes the selected code.
- Camera: when a second code came into view next to one already reported, its actions ran – with *Type* on, it was typed. With several codes in the picture, no action runs now, as documented; the page says so, the code goes to the history, and two lower beeps instead of one tell you without looking. If another program is in front and only one of the codes stays in view for a second, e.g. because the next label has replaced the previous one, its actions run then.
- Screen scan from the notification-area menu: with *Type* on, Lupe could type into the window the system brought to the front after the menu had closed. A scan started there no longer types, as documented. If the Lupe window is closed or minimised, or if you cancel the selection, the window from before gets the focus back; otherwise the Lupe window comes to the front with the result.
- Signing out and shutting down: with its window open, Lupe answered no when Windows asked whether it may end, which holds up the sign-out. It now ends. The same applies to ⌘Q and signing out on macOS, not yet tried on a real Mac.
- Wayland with a scaled display: the first screen scan after the start reduced the screenshot to the size XWayland reports (at 200 % a quarter of the pixels), so small codes were not found; from the second scan on, the selection could show only part of the screenshot. Every scan now uses the full screenshot, and the selection fits it to the monitor. Checked by calculation and with generated screenshots, not on a real Wayland desktop with scaling.
- Linux: the selection of the screen scan recognised Wayland differently from the rest of Lupe, e.g. not in sway started from a text console, and then opened as a normal window instead of full screen. Not tried on such a desktop.
- The message that Lupe cannot type into a program running as administrator, and the note on the language setting, now say that Lupe has to be quit first (notification-area icon › *Quit*). Before, starting it again only brought the running Lupe to the front, and nothing changed.
- If Lupe was running with higher privileges, a second, normal start failed with an unhandled error. It now ends without a message, like any second start. Checked with a lock that no program may open, not with a Lupe started as administrator.
- *Start with Windows* showed on although the entry had been switched off in Task Manager. It now shows off, and switching it on in Lupe lifts that block.
- Privacy: with a damaged settings file, Lupe started with the defaults and so saved the history again, even if *Save history* had been switched off. Without an existing history file, it now stays off until you switch it on again, and the message says so.
- Wayland: while the desktop asked for permission for the shortcut, the Lupe window did not appear or did not respond, for up to two minutes. The shortcut is now registered in the background; until then, Lupe shows it as not registered yet. Checked with a simulated desktop, not under Wayland.
- Linux (X11): typing no longer depends on the active keyboard layout and on Caps Lock. With two layouts set up and the second one active, characters came out wrong (e.g. y and z swapped); with Caps Lock on, capital and small letters were swapped. Lupe switches both back to what they were after typing.
- Linux: an image file with huge dimensions (a PNG of 76 KB can have 400 million pixels) took more than 2 GB of memory before it was reduced, or failed with a technical message. JPEG and WebP are now loaded reduced right away; the other formats are refused above 200 megapixels, before any memory is reserved.

## [1.0.0] – 2026-11-21

First stable version: from now on, a change that breaks the command line, the settings file or the exit codes needs a new major version.

Tested on Windows and Linux. On macOS, Lupe 1.0.0 is only partly tested: on a real Mac (Apple Silicon), the start with the window, the demo camera and the command line work; the screen scan, typing, the shortcut and a real camera have not been tried there yet ([Limitations](https://github.com/ict-baden/lupe/blob/v1.0.0/docs/limitations.md#linux-and-macos)).

### Fixed
- Linux camera: if the camera opened but failed to start streaming (e.g. `EBUSY` or too little USB bandwidth), Lupe kept the device open, and every *Try again* reported the camera as in use by another program. The device is now released right away.
- macOS camera: a stop from within a camera event could close a session started right after it, so the preview froze without an error. The stop now closes only its own session.
- macOS screen scan: with a Retina display next to a 1x display, the selection overlay on the 1x display was twice as large and its right and lower half could not be selected. Not yet tried on a real Mac.
- X11: holding the shortcut fired it again about every 30 ms; it now fires once per press.
- Camera page: without permission for the camera (macOS, Linux user not in the group `video`), the page said to connect a webcam. It now shows the reason, with a button to the system settings where there is one.
- Notification after a screen scan: the tip “drag the rectangle a little larger” appeared also when the screenshot failed or the recognition did not load; it now only appears for “No code found”. A failed copy no longer shows a green check mark.
- File page: the heading, the summary and *Copy all* of the previous image stayed visible while the next one was decoded, and for good if decoding failed.
- Settings: *After typing* shows the key names in the interface language (as the shortcut does) instead of always “Enter” and “Tab”.
- Linux: licence texts that were not next to the program were written under a fixed name to the shared /tmp, where another user could plant a symlink that Lupe then overwrote. Like the hit sound, they now go to a new folder of their own, removed when Lupe quits. The regular packages ship the files and were not affected.

### Changed
- Avalonia 12.1.6 and FlashCap 1.13.0. Tmds.DBus.Protocol stays at 0.94.1, the version Avalonia's Linux parts are built against, so the app loads only one copy; `THIRD-PARTY-NOTICES.txt` names the shipped versions.
- Publisher: *About*, `--info`, the MSI, the packages and the licence name the publisher as in the legal notice, ICT Baden GmbH.
- Documentation: *Download* leads to the current version (the release marked *Latest*); the pre-release `latest` is named as what it is, the newest build of `main`.
- CI: pushes and pull requests build and test only the Linux part (and compile the Windows tests); Windows, macOS, ARM, the packages and the pre-release `latest` are built nightly when `main` has changed, for tags, by hand or on request. Every job has a time limit.
- CI: in a repository without a release of its own, the MSI update test uses the MSIs of earlier versions from the pre-release `altversionen`; a tag without any earlier version to update from fails instead of passing with a warning.

## [0.1.2] – 2026-10-22

Not published as a release; the changes are part of 1.0.0.

### Fixed
- Windows: an MSI update from a build of the pre-release `latest` to the release of the same version could keep the old `Lupe.exe`: both had the same file version (`x.y.z.0`), and Windows Installer only replaces a file with a higher version. Lupe's own program files now carry the build number in their file version in every build, releases included (e.g. `0.1.2.70`), and the MSI also replaces files of an equal version (relevant for bundled libraries whose content changes but whose version does not). Updates to 0.1.1 were not affected; an update from a `latest` build to 0.1.0 kept that build's program file, which had the same code.
- Release run: a tag for a pre-release (e.g. `v1.0.0-rc1`) would have failed to create its release – PowerShell passed `--prerelease` to `gh` letter by letter. Not used so far.

### Changed
- CI tests the MSI as a fresh installation, as an update of the newest build in `latest` and as an update of the last version: exactly one installed product, every file installed with the checksum of the new build, `Lupe.exe` with the new file version.
- CI checks every PowerShell step of the workflow and every script before Lupe is built – also the steps that only run for tags – for parser errors and for typographic quotation marks that end a text.

## [0.1.1] – 2026-10-21

### Changed
- Command line in English, Spanish, French and Chinese: the help, its hints and the *About* page show the English keywords (`read`, `--help`, `--background`, `--screen`, `--theme light|dark|both`); the German interface keeps `lesen`, `--hilfe` and so on. Both work in every language, as before.
- *About* page and `--info`: *Data and privacy* opens the privacy notice for Lupe on ict-baden.de (https://ict-baden.de/datenschutz/lupe/), *Website* the product page (https://ict-baden.de/produkte/lupe/).
- MSI installer in English (Start menu description, messages). It replaces an installed 0.1.0 although that was a German package; CI now installs the MSI of the previous version first and checks that the new one replaces it.
- Linux: `install.sh` also takes `--remove` (besides `--entfernen`), refuses unknown arguments instead of installing, and reports in English unless the system language is German. The `.deb` names the product page as its homepage and no longer GitHub's address as its maintainer.
- Release notes are the section of this changelog for the version (a pre-release without its own section uses the one of its version or *Unreleased*); a tag without a section stops the release run right at the start. Their links point to the documentation of that version. The changelog is now in English.

### Fixed
- Camera loop: a handler of *Detected* that stopped and synchronously restarted the loop while the first `StartAsync` was still finishing could deadlock – seen once as a hanging test on Windows CI. `StartAsync` no longer waits for a running detection; only `StopAsync` does – now also when the loop had already stopped after a failure during the start, so no hit is reported after `StopAsync` returns. Lupe itself was not affected: it never restarts the camera synchronously from an event.
- Documentation: in the workflow “Scan from the screen, type into the ERP”, line breaks are typed as spaces (it still said <kbd>Enter</kbd>); the statements about the release status and about tests on a real Mac are up to date.

## [0.1.0] – 2026-10-21

First tagged version. Before, there were only builds in the release `latest` (`0.1.0-ci.N`).

### Added
- Reading codes from the webcam, a screen region (Win+Shift+Q, on the Mac ⌘⌥Q), image files and the clipboard, decoded with zxing-cpp.
- Copy the result, type it into the program in front or open it as a link through a link rule; the camera works like a hand scanner.
- History with CSV export, settings as JSON, autostart, notification-area icon.
- Command line with documented exit codes, `--demo` and `--screenshots`.
- Windows, Linux (X11 and Wayland, x64 and arm64) and macOS (Apple Silicon and Intel), user interface with Avalonia.
- Packages: MSI, single-file exe, framework-dependent ZIP, `.deb`, `tar.gz`, `Lupe.app`; `SHA256SUMS.txt` in every release.
- Interface in English, German, Spanish, French and Chinese (simplified), following the system language and switchable. Spanish, French and Chinese are machine translations, not yet reviewed by native speakers.
- *About* page with version, build, licence, third-party licences, website, legal notice (Impressum), privacy and support; the licence opens locally instead of in the browser.
- `lupe --version` and `lupe --info` (version, licence, links); English names for commands and switches (`read`, `--background`, `--screen`, `--help`, `--theme light|dark|both`). The help and the *About* page name the command of each system (`Lupe.exe`, `lupe`, on macOS the program inside `Lupe.app`) and the image formats it can read there.

### Changed
- The Linux package is now called `ictbaden-lupe` (was `lupe`) and replaces the old package on installation.
- Every package contains `LICENSE.txt`; the `.deb` has a `copyright` file.
- Package metadata in English by default: the Linux menu entry (with de, es, fr, zh_CN), the `.deb` description, `README.txt` next to `LIESMICH.txt` in the tar.gz; the macOS camera prompt in all five languages; `CFBundleVersion` numbers only.
- CI checks every bundled native library (glibc, minimum macOS version, VC++ runtime) and reads a code with every package – on Linux also on Ubuntu 20.04/22.04 and Debian 12, on Windows also after an MSI installation.
- macOS: signing with a Developer ID and notarisation are prepared and run as soon as the credentials are in the secrets.
- Typing: line breaks in a code are typed as spaces for the camera and the screen scan – a code in front of the camera or on a web page can no longer press <kbd>Enter</kbd> in the program in front. The key chosen to follow the typing still comes.
- Typing: if another window comes to the front while typing, Lupe stops and says so instead of typing the rest there.
- Language selection: Spanish, French and Chinese are marked as machine-translated.
- Release notes in English; documentation and screenshots show the English interface (German screenshots in `docs/assets/screenshots/de`). Legal notice at https://ict-baden.de/impressum/, support and security contact through the contact page.
- Linux and macOS: settings and history are readable only by the own user (folders 0700, files 0600). A CSV export still follows the umask; an overwritten file keeps its permissions.
- Command line: C1 control characters (`\xHH`), the line separators U+2028/U+2029 and characters that change the text direction (`\uXXXX`) are escaped as well; `--help` describes it.
- Linux: the documentation names glibc 2.31 (Ubuntu 20.04, Debian 11) as the minimum – the limit CI checks and tests for every library; the `.deb` needs ICU 66 or later.
- Release: `Lupe-sbom.cdx.json`, a software bill of materials (CycloneDX) of all components.
- History: wider time column (the date was cut off).

### Fixed
- Linux: on Debian 12, Ubuntu 22.04 and other systems with glibc below 2.38, every scan reported “No code found”, then Lupe crashed. The native zxing-cpp library is now built in-house (glibc 2.28, x64 and arm64), and the `.deb` declares the glibc version it needs.
- macOS: the zxing-cpp library required macOS 26 (Apple Silicon) or 15 (Intel); now macOS 12, like the app.
- Windows: the zxing-cpp library needed the VC++ runtime, which no package shipped; it is now linked statically.
- Linux: the hit sound was written under a fixed name to the shared /tmp, where another user could plant a symlink that Lupe then overwrote. It now goes to a new folder of its own. Likewise, the socket for “one Lupe per session” lives in the user's runtime folder instead of /tmp and only accepts connections of the same user.
- Starting without culture data (`DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`) failed (“… is an invalid culture identifier”) at start, with `--help` and when building the main window. Lupe now starts with the English interface in that case; tests start Lupe in this mode.
- `THIRD-PARTY-NOTICES.txt` complete: ANGLE, MicroCom, Avalonia.Native, the WiX custom action of the MSI, the notices of the SkiaSharp/HarfBuzzSharp native packages and of the .NET runtime in full instead of a link, Windows SDK licence corrected; CI checks every shipped file.
- Linux and macOS: an error while accepting a signal (for example from another user at the socket) ended the listening for “one Lupe per session”; after that, `--screen` no longer arrived until a restart.
- If the recognition library cannot be loaded, Lupe now reports an error with the code `LUP-0001` (command line: exit code 3; interface: a hint at start and on every scan) instead of “No code found”, and no longer crashes.

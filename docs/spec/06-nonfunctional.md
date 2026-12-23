# 06 Non-functional requirements

## 6.1 Performance

The reference product logs its own timings. On this machine (8 cores, built-in Retina display 1470×956 @2x) the log covers 1032 captures and 23 launches: [observed]

| Metric | Min | Median | 90th percentile | Max |
|---|---|---|---|---|
| Capture hotkey pressed to capture screen ready | 46 ms | 96 ms | 181 ms | 975 ms |
| Cold start | 391 ms | 578 ms | — | 1640 ms |

ScreenShotX targets (same hardware): [decision]

| Metric | Target |
|---|---|
| Capture screen ready, median | ≤ 80 ms |
| Capture screen ready, 90th percentile | ≤ 150 ms |
| Cold start to tray icon usable | ≤ 500 ms |
| Resident memory (no pins) | [to be decided; measure the reference product first] |
| Extra memory per pin | About the size of the decoded bitmap; not duplicated by zooming |

"Ready" means: the frozen image is shown and responds to the mouse. Both platforms must log this timing so regressions can be compared.

## 6.2 Screens and pixels

- Capture uses physical pixels. This machine's logical resolution is 1470×956 at 2x scale, so the frozen image is 2940×1912. [observed]
- Multiple displays: all screens freeze at once and the selection can span screens. The coordinate system has its origin at the top-left of the primary screen; secondary screens are offset according to the system arrangement. [observed] (an external 2560×1440 @1x display was at x=1470)
- With mixed scale factors (one 2x screen and one 1x screen), how the output size of a selection spanning screens is determined. [to verify]
- After a display is connected or disconnected while running, the reference product may produce blurry captures until it is restarted. [docs] ScreenShotX must watch for display configuration changes and rebuild at once; this problem must not occur. [decision]
- HDR: the reference product added HDR color correction in 2.11; this machine's log shows it as unsupported (HDR is off on the built-in display). [changelog] [observed] ScreenShotX's approach: on HDR screens, map the capture to SDR output, and the frozen image must look the same as the live screen. [decision] Approach to be validated.
- Color: on macOS picked colors are given in sRGB by default. [changelog] [observed macOS 2.11.3]
- UI elements (toolbar, size label, magnifier) have the same visual size on screens with different scale factors. [changelog]
- A pin dragged across screens with different scale factors is recomputed at once and must not freeze. [changelog] (mentions a cross-screen hang)
- Unit of the displayed selection size: on macOS the reference product shows points, as `W × H pt`, with both end points included (a drag from (300, 300) to (800, 600) gives `501 × 301 pt`). [observed macOS 2.11.3] This corrects the earlier assumption that physical pixels are shown. On Windows the unit has not been observed. [to verify] Pro can switch to a unit independent of scaling.

## 6.3 Permissions (macOS)

| Permission | Used for | When missing |
|---|---|---|
| Screen recording | Capturing the screen image | Only the desktop wallpaper is captured; other windows are not visible [docs] |
| Accessibility | UI element detection; moving the mouse pointer with the keyboard | These two features do not work; everything else does [docs] |
| Desktop / Documents / Downloads / removable volumes | Saving files to these locations | The system asks on the first save [observed] |

Known problems of the reference product: when the screen recording permission is ticked but has no effect, untick it, quit, tick it again and relaunch; when the accessibility permission stops working, remove it from the list and add it again. [docs] This usually happens when the signature changes after an app update; ScreenShotX keeps a stable signing identity to avoid it. [decision]

Requirements: [decision]

- On first launch, guide the user to grant the screen recording permission and explain why. Without it, the capture hotkey shows a clear message instead of silently capturing an empty image.
- Request the accessibility permission only when the user turns on element detection.
- A permission change does not require restarting the app (except where a system limitation forces a restart; then say so clearly).

## 6.4 Permissions and environment (Windows, for later development)

- When the foreground window runs as administrator and the app does not, global hotkeys do not respond. [docs]
- Some anti-screenshot software kills the processes of known screenshot tools. [docs]
- A config file placed in a folder that needs administrator rights cannot be saved. [docs] ScreenShotX then says so instead of losing the changes silently: in the preferences window when it opens and whenever something is changed there, and with a notification when a change made elsewhere (the tray's "Disable hotkeys", for example) cannot be saved. [decision]
- Starting at sign-in as administrator is offered, so that the hotkeys also work over elevated windows; see 05, 5.6. [decision]
- With "show window contents while dragging" off, a pin cannot be dragged past the top edge of the screen. [docs]

## 6.5 Data storage

The reference product's layout on macOS: [observed]

```
~/.<product name>/
  config.ini        settings
  splog.txt         log
  history/
    <group ID>/     one folder per pin group
    snip/           capture history, one file per capture, numbered
```

ScreenShotX: [decision]

- Settings, pin backups, capture history and logs are stored in separate folders; locations in 05.
- Capture history and pin backups contain the user's screen content and are sensitive data: never uploaded, never synced, and the clear commands must really delete the files.
- Logs do not record clipboard content or file content.

## 6.6 Process model

- Single instance. A repeated launch hands its command-line parameters to the existing instance. [observed] When that one is just exiting, the repeated launch takes its place (04 §4.7). [decision] (Windows)
- Stays resident in the background; on macOS no Dock icon. [observed]
- At startup, restore the last pins; at quit, handle pins that are still "closed" (see 03).
- On macOS the reference product's startup log shows, in order: settings import, clean-up of unreferenced history files, pin restore, silent update check. [observed macOS 2.11.3]

## 6.7 Updates

- Check for updates silently at startup and notify when a new version exists. [observed] macOS defaults: check on startup on, and check every 24 hours. [observed macOS 2.11.3]
- [decision] The check compares the running version with the latest release on the project's GitHub page. It runs at most once a day, can be turned off, and sends nothing but the request itself. A check asked for by the user always answers; the daily one only speaks up, with a notification, when there is a newer release.
- [decision] Release packages are named `ScreenShotX-<version>-<platform>.zip`, where `<version>` is the release's tag without the leading `v` and `<platform>` is `macos` or `windows-x64`. The macOS package holds `ScreenShotX.app`; the Windows package holds `ScreenShotX.exe` with the files it needs beside it (the Windows App SDK that draws its ordinary windows, in a few subfolders) and `LICENSE`; unpacked into one folder, it runs from there without an installer.
- [decision] Installing in place: when the newer release carries a package for this platform, the app offers "Install and Restart". It downloads the package, checks it, puts it in place of the running copy and starts again; pins come back as after any restart. Nothing is installed without the user choosing so, and not while a capture is open. Before anything is replaced, all of these must hold, otherwise the running copy stays as it is and the user is told why:
  - the package comes from the project's release page over HTTPS, and its SHA-256 equals the digest the release lists for it;
  - it contains this app (same identifier) in exactly the release's version, with an intact code signature;
  - when the running copy is signed by a developer team, the new one is signed by the same team.
- [decision] A copy that cannot replace itself (it sits in a folder that cannot be written to, runs from a read-only disk image or download location, or the release has no package for the platform) offers the download page instead.
- [decision] The request is one HTTPS GET to `https://api.github.com/repos/amemiya02/ScreenShotX/releases/latest`. It carries no cookies and nothing about the user or the machine; the sender is named only by a generic User-Agent (Windows: `ScreenShotX/<version>`). No published release yet (the server answers 404) counts as up to date. Versions are compared part by part as numbers; a leading `v` and anything from the first `-` or `+` are ignored.
- [decision] Only pages under the project's own release page are ever opened for the user, whatever address the answer names.
- [decision] Windows: the daily check starts a few seconds after the app does and looks again every hour whether a day has passed since the last answer, so a copy that runs for weeks still checks daily. A check that got no answer from the server (no connection) does not count and is tried again within the hour. The request uses the system's proxy settings. The request is not sent on anywhere: an answer that redirects counts as a failed check. A newer release is announced with a tray notification; clicking it asks the question below, and the tray menu then has "Install version N…" (or "Download version N…" for a copy that cannot install it) which asks the same. A check the user asked for (tray menu, the preferences window, `check-updates`) answers at once: with that question when there is a newer release, otherwise in a message box saying up to date, or why the check did not finish.
- [decision] Windows: the question about a newer release names both versions and has the buttons "Install and restart", "Release notes" and "Later". A copy that cannot install the release in place is told why in the same dialog and gets "Open download page" and "Later" instead. Closing the dialog means "Later".
- [decision] Windows, what the conditions for installing in place mean there. The Windows build is not code-signed, so the digest stands in for the signature: the package's SHA-256 must equal the digest the release lists (a release that lists none cannot be installed in place), and that listing comes from the project's release page over HTTPS with the server's certificate checked by the system. In detail:
  - The address of the package is not taken from the answer on trust. It must be exactly `https://github.com/amemiya02/ScreenShotX/releases/download/<tag>/ScreenShotX-<version>-windows-x64.zip`, where the release's version is plain numbers (one to four parts, each 0–65535, no leading zeros) and `<tag>` is that version with or without a leading `v`. Anything else gets the download page.
  - The download is HTTPS GET requests with the same generic User-Agent as the check, no cookies and no credentials. The release page sends the request on to GitHub's file store; the app follows at most 5 such steps, each only to `https://github.com/amemiya02/ScreenShotX/releases/download/…`, `https://release-assets.githubusercontent.com/…` or `https://objects.githubusercontent.com/…`, and gives up on any other address without asking it.
  - The package may be at most 160 MiB, a file in it at most 128 MiB, and all files together at most 400 files and 512 MiB unpacked; a download that says it is larger, or keeps coming past the limit, is given up. A download that ends short of the announced length is not accepted.
  - The digest is checked before anything of the package is read. The package must be a zip archive, stored or deflated entries, not encrypted, each file unpacking to exactly the size and CRC-32 the archive says, with exactly one entry named exactly `ScreenShotX.exe` at its top level. Every name in the archive is checked before anything is unpacked, and one bad name refuses the whole package: a name is a relative path with `/` between at most four parts, each part made of ASCII letters, digits, `.`, `-` and `_`, starting with a letter or digit, not ending with a dot, and not a Windows device name (`CON`, `NUL`, `COM1`, …, with any extension). So no name can have a drive, a root, `..`, a backslash or a colon. Two names that are the same file on Windows (they differ only in case), or a file where another name needs a folder, refuse the package as well; entries for folders are skipped. Each name is held against the program's folder once more when it becomes a path.
  - "This app in exactly the release's version": the file is a Windows program whose version resource names the product `ScreenShotX` and whose file version equals the release's version (missing parts count as 0). The file is read for this, not run.
  - "Same team": the Windows build cannot check who signed a program. A running copy that carries a code signature therefore does not install in place and offers the download page. This is to be replaced by a same-signer check when signed Windows builds exist.
  - A copy that runs as administrator does not install in place either; it offers the download page.
- [decision] Windows, how the program is replaced. The files of the new version are written into a folder of their own beside the running program (`ScreenShotX.update-<process id>`), one after the other; each is held open so that it cannot be written to, and then its size and checksum are compared with the archive's as it lies there; the program's version is checked there too. Then, file by file and the program last, a file the new version replaces is moved into `ScreenShotX.previous` beside the program (keeping its subfolder), the new file takes its place, and the app checks that the file now carrying that name is the very file it checked. Files of the running copy that the new version does not have stay where they are. Then it starts the new program; it gets the settings file the running copy was started with (`--config`), but not the command that started it. The new version reports that it runs once it has started and accepted what it was started with, through a signal whose name only the two processes know. Only then does the old one exit, saving the pins as at any exit; the new one waits for that (up to two minutes), restores the pins and removes `ScreenShotX.previous`. A new version that starts, reports and fails later is not rolled back. If a file cannot be put in place, or the new version does not report within 15 seconds, every step is undone in reverse order: each new file is taken out, each previous file goes back to its place, the staging folder is removed and the user is told; the running copy goes on unchanged. Should putting a file back fail as well, the message says that the previous files are in `ScreenShotX.previous`. As long as the new version was not accepted, that folder is marked as unfinished and nothing in it is ever deleted: the next start of the app puts its files back where they belong, after a crash in the middle of the swap as well, and another update does the same before it replaces anything; if that is still not possible, it is refused with the same message.
- [decision] Windows: while the package is downloaded a small window shows the progress and has a Cancel button; cancelling, or quitting the app, takes effect at once, also when the connection hangs, and leaves nothing behind; a staging folder that survives because the app was ended by force is removed at the next start. Once the package is checked the installation can no longer be cancelled. Installing does not start while a capture is open (a notification says so); if a capture is opened during the download, the swap waits until it is closed. A failed installation is explained in a message box that also says that the running version is unchanged.
- [decision] Windows: with `autoBackup` off, pins are not kept across any restart, this one included.
- [decision] Platform state: both platforms implement the check and installing in place. The Windows build is unsigned, so on Windows the signature conditions are met as written in the Windows entries above; the first release that can be installed in place on Windows is the one after the first build that contains the installer, since an older copy can only offer the download page.

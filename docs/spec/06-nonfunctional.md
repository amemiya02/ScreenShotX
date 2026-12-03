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
- A config file placed in a folder that needs administrator rights cannot be saved. [docs] ScreenShotX then says so instead of losing the changes silently: in the preferences window when it opens and when OK is pressed, and with a notification when a change made elsewhere (the tray's "Disable hotkeys", for example) cannot be saved. [decision]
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

- Single instance. A repeated launch hands its command-line parameters to the existing instance. [observed]
- Stays resident in the background; on macOS no Dock icon. [observed]
- At startup, restore the last pins; at quit, handle pins that are still "closed" (see 03).
- On macOS the reference product's startup log shows, in order: settings import, clean-up of unreferenced history files, pin restore, silent update check. [observed macOS 2.11.3]

## 6.7 Updates

- Check for updates silently at startup and notify when a new version exists. [observed] macOS defaults: check on startup on, and check every 24 hours. [observed macOS 2.11.3]
- [decision] The check compares the running version with the latest release on the project's GitHub page. It runs at most once a day, can be turned off, and sends nothing but the request itself. A check asked for by the user always answers; the daily one only speaks up, with a notification, when there is a newer release.
- [decision] Release packages are named `ScreenShotX-<version>-<platform>.zip`, where `<version>` is the release's tag without the leading `v` and `<platform>` is `macos` or `windows-x64`. The macOS package holds `ScreenShotX.app`; the Windows package holds `ScreenShotX.exe`, which runs from any folder without an installer.
- [decision] Installing in place: when the newer release carries a package for this platform, the app offers "Install and Restart". It downloads the package, checks it, puts it in place of the running copy and starts again; pins come back as after any restart. Nothing is installed without the user choosing so, and not while a capture is open. Before anything is replaced, all of these must hold, otherwise the running copy stays as it is and the user is told why:
  - the package comes from the project's release page over HTTPS, and its SHA-256 equals the digest the release lists for it;
  - it contains this app (same identifier) in exactly the release's version, with an intact code signature;
  - when the running copy is signed by a developer team, the new one is signed by the same team.
- [decision] A copy that cannot replace itself (it sits in a folder that cannot be written to, runs from a read-only disk image or download location, or the release has no package for the platform) offers the download page instead.
- [decision] The request is one HTTPS GET to `https://api.github.com/repos/amemiya02/ScreenShotX/releases/latest`. It carries no cookies and nothing about the user or the machine; the sender is named only by a generic User-Agent (Windows: `ScreenShotX/<version>`). No published release yet (the server answers 404) counts as up to date. Versions are compared part by part as numbers; a leading `v` and anything from the first `-` or `+` are ignored.
- [decision] Only pages under the project's own release page are ever opened for the user, whatever address the answer names.
- [decision] Windows: the daily check starts a few seconds after the app does and looks again every hour whether a day has passed since the last answer, so a copy that runs for weeks still checks daily. A check that got no answer from the server (no connection) does not count and is tried again within the hour. The request uses the system's proxy settings. A newer release is announced with a tray notification; clicking it opens the release page, and the tray menu then has "Download version N…". A check the user asked for (tray menu, the Updates page, `check-updates`) answers in a message box: newer (with the offer to open the release page), up to date, or why the check did not finish.
- [decision] Platform state: macOS implements the check and installing in place. Windows implements the check and offers the release page; it does not download or install anything yet, so the conditions for installing in place above are not in force there.

# macOS implementation notes

The macOS line works on the Mac and owns `macos/`, this file, `docs/observation-checklist.md` and the `macos-*` files in `docs/observations/`.

## Status

The app builds, is signed with a development identity, and runs as a menu-bar application. Code is in `macos/`.

| Area | State |
|---|---|
| Core logic (`ScreenShotXCore`) | Selection geometry, capture state machine, color formats, file name templates, command parser, hotkey model, settings, pin model, clipboard classification, annotation model. Covered by unit tests |
| App shell | Menu-bar status item, single instance with command forwarding, global hotkeys, log file |
| Capture | Freezes every display with ScreenCaptureKit; window detection; selection with handles, keyboard nudging, region history; magnifier and color picking; copy, pin, save, quick save, auto save; preset regions and silent captures from the command line |
| Annotation | Rectangle, ellipse, line, arrow, pencil, marker, mosaic, blur, text; undo and redo; color presets; stroke size by wheel or keys |
| Pins | From captures, clipboard images, image files, text, HTML and color values; move, zoom, opacity, rotate, flip; close / hide all / destroy with the recoverable-close stack; context menu; backup and restore across launches |
| Settings | A settings window with capture, pin, output and hotkey pages; hotkeys can be re-recorded. The JSON file stays editable by hand and edits are picked up |
| Not started | Capture history replay, UI element detection, pin groups, thumbnail mode, click-through hotkey, whiteboard, hot corners, text recognition, update checks, app icon |

What has been verified by running it, and what has not:

- Verified: build, unit tests, launch (about 60 ms to ready), command forwarding to the running instance, pinning text at a given position, pins coming back after a restart, hide-all being lifted by a new pin, clearing pins, toggling hotkeys, the refusal message when the screen recording permission is missing.
- **Not yet run:** everything behind the capture screen. The development Mac has not granted the app the screen recording permission, and synthetic input was off limits while the code was written, so the overlay, selection, magnifier, annotation, capture output and the settings window have been code-reviewed (an independent review found 31 issues; the serious ones are fixed) but never executed. Treat them as untested until someone grants the permission and walks through the first-milestone checklist below.

Observation of the reference product 2.11.3 free edition is partly done; results are in [observations/macos-reference-2.11.3.md](../observations/macos-reference-2.11.3.md) and folded into the spec. The remaining items are in the observation checklist.

## Known issues

Found by code review and not fixed yet. None has been confirmed by running the capture screen.

- A capture started from the command line may show the capture screen without giving it the keyboard, because macOS does not always let a background app activate itself. Captures started by hotkey are not affected. The likely fix is to make the overlay a non-activating panel.
- Any process running as the same user can send commands to the app, including a silent full-screen capture to a file. This is inherent in having a command line that drives a process holding the screen recording permission; the reference product works the same way. It should be stated in user documentation, and silent captures could be made opt-in.
- Text entry while annotating: ⌘V, ⌘A and ⌘Z do not work inside the text field (the app has no Edit menu), and clicking another display while typing leaves the first field uncommitted.
- If one display fails to capture, the whole capture fails. Mirrored displays may be captured twice.
- The front-to-back order of pins is not saved; after a restart or "show all" pins stack in creation order.
- Quick save shows no notification yet.
- The app's own pins are not offered as window-detection targets.
- A capture that spans two displays, and a rotated pin when copied or saved, are converted to sRGB; a single-display capture keeps the display's color space.
- The overlay sits at the pop-up menu window level so that input-method candidate windows can appear above it. Whether they do needs a check with a Chinese or Japanese input method.
- Settings window: no control yet for the capture sound, the color format list, or text pin font; edit the JSON file for those.

The manual pass that will confirm or clear these is in [macos-manual-test.md](macos-manual-test.md).

## Building and running

```
cd macos
swift build                 # compile
swift test                  # unit tests for the core library
Scripts/bundle.sh           # build/ScreenShotX.app, signed
open build/ScreenShotX.app
```

The same executable is the command-line client. While the app is running, a second invocation forwards its command and exits:

```
build/ScreenShotX.app/Contents/MacOS/ScreenShotX --help
build/ScreenShotX.app/Contents/MacOS/ScreenShotX capture --full -o clipboard
build/ScreenShotX.app/Contents/MacOS/ScreenShotX pin --text "note" --pos 100 100
```

## Code layout

```
macos/
  Package.swift
  Sources/
    ScreenShotXCore/        platform-neutral logic, no AppKit, strict concurrency
    ScreenShotXApp/         AppKit application (Swift 5 language mode, see below)
  Tests/ScreenShotXCoreTests/
  Resources/Info.plist
  Scripts/bundle.sh
```

- All model geometry is in one space: global points with a top-left origin, as `CGDisplayBounds` reports them. Conversions to AppKit's bottom-left space live in `Support.swift`.
- The app target is built in Swift 5 language mode because ScreenCaptureKit and Carbon are not annotated for strict concurrency. The core library is built in Swift 6 mode.
- Hotkeys use Carbon `RegisterEventHotKey`; no accessibility permission is needed for them.
- A second process finds the first through an advisory file lock and sends its command as JSON in a distributed notification.

## Tech stack

| Area | Choice |
|---|---|
| Language | Swift 6 |
| Capture overlay, pin windows | AppKit, `NSPanel` (non-activating, always on top) |
| Settings and other ordinary UI | SwiftUI (not started) |
| Drawing | Core Graphics / Core Animation, Metal where needed |
| Screen capture | ScreenCaptureKit |
| Window and element detection | `CGWindowList` + Accessibility API |
| Global hotkeys | Carbon `RegisterEventHotKey` |
| Text recognition | Vision |
| Distribution | Developer ID signing + notarization, distributed from the website; updates via Sparkle |

Not on the Mac App Store: UI element detection depends on the Accessibility API, which is not available inside the sandbox.

The minimum system version is provisionally macOS 14, to be confirmed in the prototype phase.

## Toolchain on the development Mac

| Item | Version |
|---|---|
| Swift | 6.4 |
| Xcode | 27.1 |
| macOS SDK | 27.0 |
| Hardware | Apple silicon |

An Apple Development signing identity is available on this Mac. Use it for local builds. The system ties the screen recording and accessibility grants to the app's signature, so an ad-hoc or changing signature loses those grants on every rebuild; a stable identity keeps them.

## Testing constraint

- Do not send synthetic mouse or keyboard input to the desktop during automated work. Other automation may be using the screen at the same time.
- Drive the app through its command interface (see spec 04, 4.4) and verify the result with passive screen captures.
- Leave tests that open the full-screen capture overlay for an idle window that has been explicitly agreed in advance.

## First milestone

The same minimal loop as on Windows: global hotkey → freeze all screens → selection → copy or pin. The done criteria are the same as in the matching section of [windows.md](windows.md), with Ctrl replaced by ⌘ in the shortcuts, plus:

- Without the screen recording permission, show a clear message; never silently capture an empty image.
- It can still be triggered when the foreground is a full-screen app and the menu bar is not visible.
- After an external display is connected or disconnected while running, the next capture is still sharp and correctly positioned.

## Data location

`~/Library/Application Support/ScreenShotX/`

| File | Content |
|---|---|
| `settings.json` | User settings. Missing keys take their defaults |
| `state.json` | Region history |
| `pins/manifest.json`, `pins/<id>.png` | Pin backup |
| `screenshotx.log` | Log, rotated at 2 MB |
| `instance.lock` | Single-instance lock |

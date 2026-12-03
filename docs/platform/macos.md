# macOS implementation notes

The macOS line works on the Mac and owns `macos/`, this file and `macos-manual-test.md`.

## Status

The app builds, is signed with a development identity, and runs as a menu-bar application. Code is in `macos/`.

| Area | State |
|---|---|
| Core logic (`ScreenShotXCore`) | Selection geometry, capture state machine, color formats, file name templates, command parser, hotkey model, settings, pin model and groups, snapping, clipboard classification, annotation model, capture history records, version comparison, hot corners. interface language. Covered by 382 unit tests |
| App shell | Menu-bar status item, single instance with command forwarding, global hotkeys, hot corners, start at login, update check with install and restart, log file, application icon |
| Capture | Freezes every display with ScreenCaptureKit; window and UI element detection; selection with handles, keyboard nudging, region history; magnifier and color picking; captured pointer as a layer; capture history replay; whiteboard; copy, pin, save, quick save, auto save, print, text recognition; preset regions, the custom capture dialog and silent captures from the command line |
| Annotation | Rectangle, ellipse, line, arrow, pencil, marker, mosaic, blur, text, step number, eraser; undo and redo; color presets; sizes by wheel, keys or buttons; styles remembered per tool. The same toolbar and editor serve the capture screen and pins |
| Pins | From captures, clipboard images, image files, text, HTML and color values; move (with snapping), zoom (wheel, keys, pinch), opacity, rotate, flip, thumbnail mode, click-through, annotation, drag and drop; close / hide all / destroy with the recoverable-close stack; groups; context menu; backup and restore across launches, including stacking order |
| Settings | A settings window with a sidebar (general, capture, pin, output and hotkey pages); hotkeys can be re-recorded. The JSON file stays editable by hand and edits are picked up |
| Look and language | Annotation toolbar, its tooltips and toasts on Liquid Glass (macOS 26 and later; a blurred material before), heads-up panels with key caps, menu icons. English and Simplified Chinese interface, following the system by default and switchable in settings without a restart |
| Not implemented | Listed at the end of the "ScreenShotX choices" sections of the spec (01, 1.13; 02, 2.7; 03, 3.9; 04, 4.7) |

What has been verified by running it on the development Mac (one built-in display, 2x):

- Build, 382 unit tests, launch, command forwarding, the refusal message without the screen recording permission.
- Capture: the frozen frame, window highlighting, the magnifier, drag selection with the size label, keyboard nudging, growing and shrinking, select-all, click-to-take-window, right-click and Esc behavior, color copy, the F1 hotkey.
- Pointer shape: arrow inside the region and over the toolbar, crosshair while choosing or drawing. Toolbar buttons highlight under the pointer and show their label after a moment.
- Output: copy (pixel-identical to the screen at 2x), pin at the captured position, quick save, the save panel and returning from it, silent captures from the command line.
- Annotation: rectangle, circle, line, arrow, pencil, marker, mosaic, blur, step numbers, eraser, text entry with Return and Esc, undo and redo, Tab between mosaic and blur, the wheel changing width and strength; the copied image matches the preview.
- Text with a Chinese input method (Pinyin): letters compose in the field, Return first confirms the composition and a second Return or a click ends the text. Where the candidate window appears was not looked at.
- Capture history: a capture is recorded, `,` shows it again with its region and annotations, `.` returns to the live screen.
- Whiteboard: opens blank with the pencil, draws, asks for a second Esc.
- Text recognition from the command line: Chinese and English text in a region came back as text.
- Pins: keyboard right after creation, rotate, flip, zoom, opacity, copy (matches what is shown), close and restore, destroy, the context menu, restore after restart, text and clipboard pins, annotating a pin and keeping the result through a rotation, thumbnail mode, creating a group and switching between groups, closing a group.
- Timing: capture ready in 47–177 ms over the runs so far, typically about 60 ms. The target is a median of 80 ms.

Not yet exercised: the new look (the glass toolbar on the capture screen and on pins, the sidebar settings window, the restyled magnifier and key tips) and the Simplified Chinese interface, including switching the language while the app runs; triggering a capture while a full-screen app is in front; a second display (mixed scale factors, plugging and unplugging), a real trackpad (scrolling and pinch), UI element detection (it needs the Accessibility permission, which has not been granted on this Mac), click-through on a real pin, snapping, drag and drop onto a pin, hot corners, the quick-save notification, printing, QR codes and barcodes, start at login, and the remaining items of [macos-manual-test.md](macos-manual-test.md).

Defects that only showed up when the app was run, all fixed: a capture started from the command line appeared without keyboard input; the marker was invisible on dark backgrounds; Esc and Return stopped working after typing a text annotation; the pointer stayed a crosshair after a region was chosen and toolbar buttons gave no feedback under the pointer.

Observation of the reference product 2.11.3 free edition is partly done; results are folded into the spec, and what is still open is tagged `[to verify]` there.

## Known issues

- Any process running as the same user can send commands to the app, including a silent full-screen capture to a file. This is inherent in having a command line that drives a process holding the screen recording permission; the reference product works the same way. It should be stated in user documentation, and silent captures could be made opt-in.
- A capture that spans two displays, and a rotated or annotated pin when copied or saved, are converted to sRGB; a single-display capture keeps the display's color space.
- The overlay sits at the pop-up menu window level so that input-method candidate windows can appear above it. Composition works with Pinyin; that the candidate window is visible above the overlay still needs a look by a person.
- Text recognition: the first use after a restart of the Mac can take the system up to a minute to prepare (a message is shown meanwhile); after that it takes well under a second.
- A pin manifest entry that cannot be read is skipped and then left out when the manifest is next written; its image file is kept.
- Annotating a pin makes the drawing part of the image when annotation ends, at the image's own resolution; it cannot be taken back after that.
- Capture history stores every display as a PNG, about 5 MB per Retina display and record. With the default of 20 records that is on the order of 100 MB per display.
- Releases are signed ad-hoc unless `SCREENSHOTX_SIGN_IDENTITY` is set when building them, and are not notarized. Consequences: the first launch of a downloaded copy has to be allowed under System Settings → Privacy & Security, and because macOS ties the screen recording grant to the signature, the grant has to be given again after each update. Both go away with a Developer ID signature and notarization. If after an update the Screen Recording switch for ScreenShotX is on but the app still reports no permission, the list holds an entry for the old signature: select ScreenShotX, remove it with −, then add it again with + or grant the permission again on the next capture (`tccutil reset ScreenCapture io.github.amemiya02.ScreenShotX` does the same from a terminal).
- An update's package is checked against the digest on the release page and for an intact signature; the same-team check only applies when the running copy is team-signed. With ad-hoc releases, trust rests on the release page itself.
- Settings window: no control yet for the capture pointer layer default per session, text pin colors, or custom hot-corner commands other than the presets; edit the JSON file for those.

The manual pass that will confirm or clear these is in [macos-manual-test.md](macos-manual-test.md).

## Building and running

```
cd macos
swift build                 # compile
swift test                  # unit tests for the core library
Scripts/bundle.sh           # build/ScreenShotX.app, signed
Scripts/release.sh          # build/ScreenShotX-<version>-macos.zip for the release page (universal binary)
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
  Resources/Info.plist, AppIcon.icns
  Scripts/bundle.sh         builds and signs build/ScreenShotX.app
  Scripts/make-icon.swift   draws AppIcon.icns
```

- All model geometry is in one space: global points with a top-left origin, as `CGDisplayBounds` reports them. Conversions to AppKit's bottom-left space live in `Support.swift`.
- The app target is built in Swift 5 language mode because ScreenCaptureKit and Carbon are not annotated for strict concurrency. The core library is built in Swift 6 mode.
- Hotkeys use Carbon `RegisterEventHotKey`; no accessibility permission is needed for them.
- The capture overlay is a non-activating panel. It takes the keyboard without making the app active, so the app in front is left as it was and "another app became active" is detected through `NSWorkspace`.
- A second process finds the first through an advisory file lock and sends its command as JSON in a distributed notification. Relative paths in the command are made absolute by the sending process.
- `settings.json` follows spec 05, 5.5: hotkeys as text, and keys this build does not know are kept when the file is rewritten (`SettingsStore.merged`).
- `AnnotationEditor` and `AnnotationToolbar` are shared by the capture screen and pins. The toolbar is drawn by SwiftUI in an `NSHostingView` (a subview of the capture view; on a pin, a small child panel that never takes the keyboard), but the hosting view handles the mouse itself from the geometry in `ToolbarLayout` rather than through SwiftUI buttons: hover and clicks must work in non-activating panels while the app is not active. Transparent parts of the hosting view pass clicks through to the capture view.
- Look: `Design.swift` holds the shared theme. Floating surfaces (annotation toolbar, its tooltip, toasts) use Liquid Glass on macOS 26 and later and a blurred `NSVisualEffectView` material before that. The heads-up panels drawn on the capture screen (size label, magnifier, key tips, notices) are drawn by Core Graphics in a dark translucent style with key caps. The settings window is a sidebar layout in the manner of System Settings; the shortcut list is a searchable list of key caps that still copies as the plain text.
- The pointer shape on the capture screen is set on every mouse move from what a click would do there (`CaptureSession.pointerRole`); cursor rectangles alone are not reliable for a panel that does not activate the app.
- Interface language (spec 05, 5.7): `Localization.swift` looks texts up by their English wording in `Resources/<language>.lproj/Localizable.strings`, which `Scripts/bundle.sh` copies into the app. The system's own lookup (`String(localized:)`, SwiftUI's `LocalizedStringKey`) is not used, because it fixes the language when the process starts and could not follow the setting. So every text goes through `L("…")`, and SwiftUI views get a `String`, never a bare literal (a literal would be looked up in the system language). Texts held as data (toolbar tooltips, the hot-corner presets) stay English in the code and are looked up when shown. Views observe `Localization.shared`; menus are built when opened; the main menu and the status item tooltip are rebuilt on `Localization.didChange`. The shortcut list is translated as one text under the key `@shortcut-list` and keeps the English layout. To add a text, write `L("English wording")` and add the line to each `Localizable.strings`; `%@` and `%d` must appear in the same order in the translation.
- UI element queries run on their own queue with a 0.2 s messaging timeout; only the newest answer is used.
- Capture history is written on a background queue after the capture screen has closed.

## Tech stack

| Area | Choice |
|---|---|
| Language | Swift 6 |
| Capture overlay, pin windows | AppKit, `NSPanel` (non-activating, always on top) |
| Settings and other ordinary UI | SwiftUI (`NavigationSplitView`, grouped `Form`) |
| Floating surfaces | Liquid Glass (`glassEffect`, `NSGlassEffectView`) on macOS 26+, `NSVisualEffectView` before |
| Drawing | Core Graphics / Core Animation, Metal where needed |
| Screen capture | ScreenCaptureKit |
| Window and element detection | `CGWindowList` + Accessibility API |
| Global hotkeys | Carbon `RegisterEventHotKey` |
| Text recognition | Vision |
| Distribution | A zip of the app on the GitHub release page, built by `Scripts/release.sh`; the app updates itself from there (spec 06, 6.7). Developer ID signing and notarization are still to come |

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

## Data location

`~/Library/Application Support/ScreenShotX/`

| File | Content |
|---|---|
| `settings.json` | User settings. Missing keys take their defaults |
| `state.json` | Region history, annotation styles, time of the last update check |
| `history/<number>/` | Capture history: `record.json` and one PNG per display |
| `pins/manifest.json`, `pins/<id>.png` | Pin backup |
| `screenshotx.log` | Log, rotated at 2 MB |
| `instance.lock` | Single-instance lock |

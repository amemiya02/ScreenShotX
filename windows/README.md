# ScreenShotX for Windows

Native Windows implementation. Behaviour is defined by `docs/spec/`; the plan and milestones
are in `docs/platform/windows.md`. This file records how to build and check the code, what
exists, and what has been verified on a real machine.

## Layout

```
ScreenShotX.slnx
src/
  ScreenShotX.Core/   Platform-free logic, unit tested: geometry, selection state, annotation
                      document, undo and JSON, toolbar layout, image transforms, settings and pin
                      manifest formats, pin groups, HTML subset parser, hotkey notation,
                      command-line parsing, hot corners, custom capture, update check
  ScreenShotX.App/    The executable: Win32 windows, tray, hotkeys, commands, preferences window,
                      custom capture dialog, update check, start with Windows, self-test
    Capture/          Screen grab, per-monitor capture windows, capture session, annotations,
                      window and UI element detection, capture history
    Pin/              Pin windows, clipboard-to-pin conversion, HTML and text rendering, drop
                      target, pin entries of the tray menu, pins on disk
tests/
  ScreenShotX.Core.Tests/
tools/
  smoke-test.ps1      Real-input test of a published build
```

The split is by testability: whatever can be decided without a window lives in Core. Win32
interop types are generated per project, so all Win32 code is in the one App project.

## Build and run

Needs the .NET 11 SDK and the Visual Studio C++ build tools (for the NativeAOT linker).

```
dotnet test  windows/tests/ScreenShotX.Core.Tests
dotnet publish windows/src/ScreenShotX.App -c Release -o <output directory outside the repo>
```

The result is one self-contained `ScreenShotX.exe`. The app needs no installer: a release is
`ScreenShotX-<version>-windows-x64.zip`, a zip that holds `ScreenShotX.exe`, to be unpacked
anywhere. The exe is not signed, so SmartScreen may warn on the first start.

Running `ScreenShotX.exe` puts an icon in the tray and restores the pins of the last run.

| Entry point | Default |
|---|---|
| Capture | F1, or left click on the tray icon |
| Capture and copy as soon as a region is chosen | Ctrl+F1 |
| Custom capture (a dialog asks for the region and a delay) | Shift+F1 |
| Paste (pin the clipboard, or bring back the last closed pin) | F3, or middle click on the tray icon |
| Hide / show all pins | Shift+F3 |
| Switch to the next pin group | Ctrl+F3 |
| Click-through for the pin under the pointer | not set |
| Menu | right click on the tray icon |

All seven hotkeys can be changed on the Hotkeys page of the preferences window or in the
settings file. A hotkey that another program holds is reported in a tray notification and
left unregistered. The tray menu has, in order: capture, capture and copy, custom capture,
paste, hide / show all pins, the "Pin groups" submenu, restore off-screen pins, clear capture
history, disable hotkeys, preferences, help, check for updates, quit.

### Command line

The grammar is `docs/spec/04-commands-hotkeys.md` §4.7: `ScreenShotX [--config PATH] <command>
[options]`. This is what `ScreenShotX.exe --help` prints:

```
Commands:
  capture                         Start a capture
    --area X Y W H                Preset region (physical pixels, primary screen's top-left is 0 0)
    --size W H                    Fixed size centred on the pointer
    --full                        All displays
    --screen                      The display under the pointer
    --last                        Region of the last successful capture
    --window                      The active window
    --delay SECONDS               Wait before freezing the screen (0-3600, may be fractional)
    -o, --output TARGETS          clipboard | pin | quick-save | file-dialog | file:PATH
                                  Several targets joined with ';'
  custom-capture                  Ask for a region and a delay, then capture
  whiteboard                      A blank screen to draw on
  pin                             Pin the clipboard content
    --text TEXT                   Pin this text instead
    --file PATH [PATH...]         Pin these image files instead
    --pos X Y                     Top-left corner of the pin
  show-pins | hide-pins | toggle-pins
  restore-pins                    Move pins that are off every display back into view
  group new NAME                  Create a pin group and switch to it
  group switch NAME | group next
  group close NAME                Close a group and destroy its pins
  group rename OLD NEW
  clear-group                     Destroy every pin in the current group
  clear-history                   Delete the capture history
  enable-hotkeys | disable-hotkeys | toggle-hotkeys
  click-through                   Toggle click-through on the pin under the pointer, or turn it off on all
  preferences                     Open the settings
  check-updates                   Look for a newer release
  quit
  --help, --version
```

For example `ScreenShotX.exe capture --full -o file:shot.png` saves the whole desktop without
showing anything, and `capture --area 100 100 300 200 -o clipboard` copies a 300×200 region.

The launching process checks the words itself: a mistake prints a message and exits with 2,
an accepted command exits with 0 (1 if the running instance could not be reached). Messages,
`--help` and `--version` go to the caller's console or to redirected output. A launch while
the app is running hands the command to it, with relative `file:` paths resolved against the
caller's directory; a launch that starts the app also performs its command. `quit` with
nothing running exits at once. `--config` only takes effect on the launch that starts the app.
An instance that runs as administrator takes no commands from ordinary processes.

### Settings

`%APPDATA%\ScreenShotX\settings.json`, or the file given with `--config`. The format is the
flat object of `docs/spec/05-settings-output.md` §5.5, shared with macOS: only values that
differ from the defaults are written, plus `version`; out-of-range numbers are clamped, values
of the wrong type fall back to the default, and keys this build does not know are kept when it
rewrites the file. Hotkeys are stored as `Mod+Alt+F1` (`Mod` is Ctrl) and shown as `Ctrl+Alt+F1`.
Folders accept `~`, `~/Desktop`, `~/Pictures` (the real known folders, OneDrive included) and
`%VARIABLES%`. A file that cannot be parsed is reported and left untouched; changes are not
saved until it is fixed. Saving the file by hand applies it at once.

"Preferences" in the tray menu opens a window with seven pages: General, Capture, Output,
Pins, Hotkeys, Hot corners, Updates. It shows the settings this build acts on; nothing is
applied until OK is pressed. "Start with Windows" and "start as administrator" are on the
General page; their state is kept by Windows, not in the settings file.

### Files

Everything except the log lives next to the settings file:

| File | Content |
|---|---|
| `settings.json` | Settings |
| `toolstyles.json` | The style last used with each annotation tool |
| `regions.txt` | Regions of earlier captures |
| `update-check.txt` | Time of the last update check that got an answer |
| `pins\` | `manifest.json` plus one `<ID>.png` per pin |
| `snips\` | Capture history: `NNNNNN.png` (the whole frozen screen), `NNNNNN.json` (annotations, only when there are any), `NNNNNN.txt` (area and selection) |

The pin manifest has the shape of `docs/spec/03-pin.md` §3.10, ids being upper-case UUIDs.
Windows keeps turns and flips in the image itself and writes 0 / false for them; a record from
elsewhere with a turn or flip has it applied to the pixels and its image rewritten. A pin that
would be off every screen is moved back onto the primary one. An unreadable manifest is renamed
to `manifest.unreadable-<time>.json` and the images are left alone. Pins of every group are
loaded; only those of the current group are shown.

The log is always at `%APPDATA%\ScreenShotX\logs\screenshotx.log`, also with `--config`; every
capture logs the time from trigger to ready.

## What exists

- **Capture**: frozen screen on every monitor; the window under the pointer offered as the
  region, or the UI element under it after Tab; drag to select, eight handles, move and resize
  by mouse and by keys; magnifier with colour readout and colour copy; size label, named
  region presets (P or a click on the size label), regions of earlier captures (R), cross
  lines on an Alt tap, key hints, captured pointer shown or hidden; F5 freezes the screen
  again; capture history that can be stepped through (`,` and `.`) with its annotations;
  copy / pin / save / quick save, configurable actions for Enter, double click and middle
  click; preset regions and silent captures from the command line, delayed capture, the
  custom capture dialog, automatic saving; whiteboard.
- **Annotation** during capture, on a pin and on the whiteboard: rectangle, ellipse, line,
  arrow, pencil, marker, mosaic, blur, text (system edit box, so input methods work), step
  numbers, eraser; polylines, line styles, filled and rounded shapes; eight colours plus the
  system colour dialog; size by wheel, keys and toolbar; a style per tool that survives
  restarts; a drawn shape can be picked up again and moved, resized, restyled or deleted;
  undo / redo / clear all; toolbar that follows the selection.
- **Pins**: from a capture, the clipboard (image, text, HTML as styled text, colour value,
  copied files), text or image files given on the command line; move, zoom (at the pointer,
  by the edge, by wheel), opacity, rotate, flip, greyscale, invert, thumbnail mode,
  click-through, snapping with Shift, transparency with four background modes, dropping image
  files or image data on a pin, selecting several pins and acting on them together, a
  duplicate check on paste; right-click menu, copy, save, quick save, replace from clipboard,
  annotate; close / hide all / destroy as three different things; groups (create, switch,
  rename, close, move a pin to a group, clear); saved to disk and restored at the next start.
- **App**: tray icon and menu, seven configurable global hotkeys with clear failure messages,
  single instance with a command line, JSON settings reloaded on change, preferences window,
  hot corners, sounds and a notification for copy and quick save, update check against the
  project's releases (daily, from the tray, and with `check-updates`), start with Windows,
  optionally as administrator, PNG / JPEG / BMP output.

## Self-test

```
ScreenShotX.exe --selftest <directory> [--clipboard]
```

Drives the real capture, annotation and pin code on the live desktop and writes `report.txt`
plus pictures of the screen into the directory. It covers the screen for a moment several
times, and with `--clipboard` it overwrites the clipboard. The pictures contain whatever is
on screen, so keep the directory outside the repository. Pins created by the self-test go to
a store inside that directory, never to the user's.

## Smoke test

```
pwsh windows/tools/smoke-test.ps1 -Exe <published ScreenShotX.exe> -Dir <empty directory outside the repo>
```

Drives a published build with injected keyboard and mouse input, the way a person would. It
takes over the mouse and keyboard for about fifteen seconds, assumes a primary monitor of at
least 1920×1080 at 100 %, and writes screenshots of the desktop into the directory. The app
runs with its own settings file and pins there, on hotkeys nobody else uses
(Ctrl+Alt+Shift+F9 / F10 / F11). No other instance of ScreenShotX may be running.

## Verified so far

Machine: Windows 11 (build 26200), .NET SDK 11.0.100, one 1920×1080 monitor at 100%.

| Item | Result |
|---|---|
| Unit tests (`ScreenShotX.Core.Tests`) | 379 pass |
| Self-test | 230 checks pass |
| Smoke test | 39 checks pass |
| CsWin32, Direct2D, DirectWrite and WIC under NativeAOT | Work; no trim or AOT warnings |
| Trigger to ready, 1920×1080 | Median about 35 ms (targets: median 80, 90th percentile 150); the self-test measures it on every run |
| Selection, window and element highlight, magnifier, key hints, cross lines, presets, F5, whiteboard, history replay | Checked by the self-test, pixel-for-pixel where it matters |
| Annotations: every tool, picking a shape up again, undo and redo, the JSON round trip | Checked by the unit tests and, drawn through the mouse handlers, by the self-test |
| Pins: groups, HTML, transparency, drop, multi-select, edge resize, thumbnail, click-through, close / restore / destroy, save and restore across an exit | Checked by the self-test |
| Preferences window, hot corners, custom capture, update check (against a prepared answer), the scheduled-task definition for "start as administrator" | Checked by the self-test |
| Real input: a global hotkey starts a capture, drag, Enter copies, right click, text box and Esc, Alt tap, Space, F5, preset menu, whiteboard, drawing and moving a rectangle, undo, Ctrl+T pins, close / paste back / hide all, restore after a restart, Shift+Esc | Checked by the smoke test |
| Command line: silent capture to PNG and BMP, delay, quick save with a custom folder and name, exit 2 with a message for a bad option, `--version`, `--help`, `quit` with nothing running, `capture --area` starting the app, `--size`, `--last`, relative `file:` paths, `pin --text`, `clear-group`, `clear-history` | Checked with real second processes |

## Not verified yet

- **More than one monitor, and mixed scale factors.** Only a single monitor at 100 % was
  available. The code is written for it (one window per monitor, everything in physical
  pixels, selection in virtual-screen coordinates) but none of that has run on two screens.
- **A full-screen program in the foreground.**
- **"Start as administrator".** It has never been run through its UAC prompt: automated tests
  must not raise one. Only the task definition was registered, read back and removed, without
  elevation.
- **The default hotkeys F1, F3 and Ctrl+F3.** Other programs hold them on the test machine,
  so they could not be registered there. The smoke test proves that global hotkeys fire, on
  other keys.
- **Use by hand.** The tests call the same handlers the mouse and keyboard reach, or inject
  input. The tray and pin menus, typing text with an input method, the dialogs and the
  preferences window have not been worked through by a person.
- **Minimum Windows version.** The project file sets Windows 10 2004 (10.0.19041) as the
  minimum; nothing older than the Windows 11 test machine has been tried.

## Missing or provisional

The list of spec features that are not done is "Not done yet" in `docs/platform/windows.md`,
ordered by capture, annotation, pins and the rest; it is kept there and not repeated here. The
points that matter most to someone building or trying the app:

- **No in-place update.** The update check tells that a newer release exists and opens its
  page; a new version is installed by replacing `ScreenShotX.exe`.
- **The exe is unsigned**, and there is no installer.
- **Some settings of the file format have no effect yet** and therefore no row in the
  preferences window; they are named in `docs/platform/windows.md`.
- **Screen grab uses GDI `BitBlt`.** It costs about 13 ms per megapixel: fine at 1920×1080,
  too slow for the 80 ms target on large multi-monitor desktops, and it does nothing for HDR.
  `ScreenGrabber` is the only class involved.
- **Looks are provisional** where the spec has no values yet: toolbar size, palette, pin
  frame, text-pin style. They are constants at the top of the classes that use them.
- **User-visible text** is in Chinese, in the `Strings*.cs` files. No localisation mechanism
  yet.
- **The tray icon** is drawn in code as a stand-in for a real icon.

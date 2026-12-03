# ScreenShotX for Windows

Native Windows implementation. Behaviour is defined by `docs/spec/`; the plan and milestones
are in `docs/platform/windows.md`. This file records how to build and check the code, what
exists, and what has been verified on a real machine.

## Layout

```
ScreenShotX.slnx
src/
  ScreenShotX.Core/   Platform-free logic, unit tested: geometry, selection state, annotation
                      document and undo, toolbar layout, image transforms, settings and pin
                      manifest formats, hotkey notation, command-line parsing, snapping
  ScreenShotX.App/    The executable: Win32 windows, tray, hotkeys, commands
    Capture/          Screen grab, per-monitor capture windows, capture session, annotations
    Pin/              Pin windows, clipboard-to-pin conversion, pins on disk
tests/
  ScreenShotX.Core.Tests/
```

This differs from the layout suggested in `docs/platform/windows.md` (one project per feature
area). Win32 interop types are generated per project, so splitting the Win32 code across
projects costs more than it gives at this size.

## Build and run

Needs the .NET 11 SDK and the Visual Studio C++ build tools (for the NativeAOT linker).

```
dotnet test  windows/tests/ScreenShotX.Core.Tests
dotnet publish windows/src/ScreenShotX.App -c Release -o <output directory outside the repo>
```

Running `ScreenShotX.exe` puts an icon in the tray and restores the pins of the last run.

| Entry point | Default |
|---|---|
| Capture | F1, or left click on the tray icon |
| Capture and copy as soon as a region is chosen | Ctrl+F1 |
| Paste (pin the clipboard, or bring back the last closed pin) | F3, or middle click on the tray icon |
| Hide / show all pins | Shift+F3 |
| Click-through for the pin under the pointer | not set |
| Menu | right click on the tray icon |

### Command line

The grammar is `docs/spec/04-commands-hotkeys.md` §4.7: `ScreenShotX [--config PATH] <command>
[options]`, with the commands `capture`, `pin`, `show-pins`, `hide-pins`, `toggle-pins`,
`clear-group`, `clear-history`, `enable-hotkeys`, `disable-hotkeys`, `toggle-hotkeys`,
`click-through`, `preferences` and `quit`, plus `--help` and `--version`. For example
`ScreenShotX.exe capture --full -o file:shot.png` saves the whole desktop without showing
anything, and `capture --area 100 100 300 200 -o clipboard` copies a 300×200 region.

The launching process checks the words itself: a mistake prints a message and exits with 2,
an accepted command exits with 0 (1 if the running instance could not be reached). Messages,
`--help` and `--version` go to the caller's console or to redirected output. A launch while
the app is running hands the command to it, with relative `file:` paths resolved against the
caller's directory; a launch that starts the app also performs its command. `quit` with
nothing running exits at once. `--config` only takes effect on the launch that starts the app.

### Settings

`%APPDATA%\ScreenShotX\settings.json`, or the file given with `--config`. The format is the
flat object of `docs/spec/05-settings-output.md` §5.5, shared with macOS: only values that
differ from the defaults are written, plus `version`; out-of-range numbers are clamped, values
of the wrong type fall back to the default, and keys this build does not know are kept when it
rewrites the file. Hotkeys are stored as `Mod+Alt+F1` (`Mod` is Ctrl) and shown as `Ctrl+Alt+F1`.
Folders accept `~`, `~/Desktop`, `~/Pictures` (the real known folders, OneDrive included) and
`%VARIABLES%`. A file that cannot be parsed is reported and left untouched; changes are not
saved until it is fixed. Saving the file by hand applies it at once; "Preferences" in the tray
menu opens a window with the most used settings.

### Files

Pins are kept in `pins\` next to the settings file: `manifest.json` in the shape of
`docs/spec/03-pin.md` §3.10 plus one `<ID>.png` per pin, ids being upper-case UUIDs. Windows
keeps turns and flips in the image itself and writes 0 / false for them; a record from
elsewhere with a turn or flip has it applied to the pixels and its image rewritten. A pin that
would be off every screen is moved back onto the primary one. An unreadable manifest is renamed
to `manifest.unreadable-<time>.json` and the images are left alone. Pins of groups other than
the current one are kept in the manifest but not shown (Windows has no groups yet).

The log is at `%APPDATA%\ScreenShotX\logs\screenshotx.log`; every capture logs the time from
trigger to ready.

## What exists

- **Capture**: frozen screen on every monitor, window under the pointer offered as the
  region, drag to select, eight handles, move and resize by mouse and by keys, magnifier with
  colour readout and colour copy, size label, copy / pin / save / quick save, preset regions
  and silent captures from the command line, delayed capture, automatic saving.
- **Annotation** during capture: rectangle, ellipse, line, arrow, pen, mosaic, text (system
  edit box, so input methods work), eight colours, stroke width by wheel, undo / redo /
  clear all, toolbar that follows the selection.
- **Pins**: from a capture, the clipboard (image, text, colour value, copied files), text or
  image files given on the command line; move, zoom, opacity, rotate, flip, greyscale, invert,
  thumbnail mode, click-through, snapping with Shift, right-click menu, copy, save, replace
  from clipboard; close / hide all / destroy as three different things; saved to disk and
  restored at the next start.
- **App**: tray icon and menu, configurable global hotkeys with clear failure messages,
  single instance with a command line, JSON settings reloaded on change, PNG / JPEG / BMP
  output.

## Self-test

```
ScreenShotX.exe --selftest <directory> [--clipboard]
```

Drives the real capture, annotation and pin code on the live desktop and writes `report.txt`
plus pictures of the screen into the directory. It covers the screen for a moment several
times, and with `--clipboard` it overwrites the clipboard. The pictures contain whatever is
on screen, so keep the directory outside the repository. Pins created by the self-test go to
a store inside that directory, never to the user's.

## Verified so far

Machine: Windows 11 (build 26200), .NET SDK 11.0.100, one 1920×1080 monitor at 100%.

| Item | Result |
|---|---|
| CsWin32, Direct2D, DirectWrite and WIC under NativeAOT | Work; no trim or AOT warnings |
| Trigger to ready, 1920×1080 | Median 34 ms, 90th percentile 43 ms over 20 runs (targets: 80 and 150) |
| Start to tray ready | About 250 ms (target: 500) |
| Selection, window highlight, magnifier, copy, pin, zoom | Checked by the self-test, pixel-for-pixel where it matters |
| Annotations | Drawn through the mouse handlers by the self-test; the pinned image matches what was on screen |
| Pins: colour card, thumbnail, click-through, close / restore / destroy, save and restore across an exit | Checked by the self-test |
| Command line: silent capture to PNG and BMP, delay, quick save with a custom folder and name, paste text, quit | Checked with a real second process |
| Command line (§4.7 grammar): exit 2 with a message for a bad option, `--version`, `--help`, `quit` with nothing running, `capture --area` starting the app, `--size`, `--last`, relative `file:` paths, `pin --text`, `clear-group`, `clear-history` | Checked with real second processes; `--last`, `--size` and the manifest shape also by the self-test |

## Not verified yet

- **Mixed-scale dual monitors.** Only a single monitor was available. The code is written for
  it (one window per monitor, everything in physical pixels, selection in virtual-screen
  coordinates) but none of that has run on two screens.
- **Use by hand.** Everything above was driven by the self-test, which calls the same handlers
  the mouse and keyboard reach, or by the command line. Real dragging, the tray and pin menus,
  typing text with an input method, global hotkeys actually firing, snapping and dropping the
  focus have not been tried by a person. On the test machine the reference product was running
  and holding F1 and F3, so the default hotkeys could not be registered there.
- **A full-screen program in the foreground.**
- **Minimum Windows version.** Set to Windows 10 1903 without testing on it.

## Missing or provisional

- **Settings window covers a few settings.** The others are changed in the JSON file.
- **Screen grab uses GDI `BitBlt`**, not the Windows.Graphics.Capture / DXGI plan in
  `docs/platform/windows.md`. It costs about 13 ms per megapixel: fine at 1920×1080, too slow
  for the 80 ms target on large multi-monitor desktops, and it does nothing for HDR.
  `ScreenGrabber` is the only class involved.
- **Capture**: no interface-element detection (only top-level windows), no capture history,
  no pointer capture, no hint panel, no whiteboard, no fixed aspect ratio.
- **Annotation**: no polyline, marker, blur, eraser or numbered labels; mosaic is rectangle
  only; shapes cannot be selected and edited after they are drawn; no colour dialog or
  per-tool memory; not available on pins yet.
- **Pins**: no groups, no edge resizing, no drag and drop, no HTML rendering, no animated
  images, transparent images are flattened onto white, no printing.
- **Looks are placeholders** where the spec has no values yet: toolbar, palette, pin frame,
  text-pin style, thumbnail size. They are constants at the top of the classes that use them.
- **User-visible text** is in Chinese, all in `Strings.cs`. No localisation mechanism yet.
- **The tray icon** is drawn in code as a stand-in for a real icon.
- No installer, no start-with-Windows option, no update check.

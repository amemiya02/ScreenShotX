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
                      command-line parsing, hot corners, custom capture, update check, update
                      package checks (zip reader, inflate, CRC-32), GIF frame composition
  ScreenShotX.App/    The executable: Win32 windows, tray, hotkeys, commands, preferences window,
                      custom capture dialog, update check and installer, start with Windows,
                      self-test
    Capture/          Screen grab, per-monitor capture windows, capture session, annotations,
                      window and UI element detection, capture history, text recognition, printing
    Pin/              Pin windows, clipboard-to-pin conversion, HTML and text rendering, drop
                      target, pin entries of the tray menu, pins on disk, animated GIFs, printing,
                      virtual desktops, group manager, paste as image / as plain text
tests/
  ScreenShotX.Core.Tests/
tools/
  smoke-test.ps1      Real-input test of a published build
  package.ps1         Builds the release zip and prints its SHA-256
```

The split is by testability: whatever can be decided without a window lives in Core. Win32
interop types are generated per project, so all Win32 code is in the one App project.

## Build and run

Needs the .NET 11 SDK and the Visual Studio C++ build tools (for the NativeAOT linker).

```
dotnet test  windows/tests/ScreenShotX.Core.Tests
dotnet publish windows/src/ScreenShotX.App -c Release -o <output directory outside the repo>
```

The result is a self-contained folder: `ScreenShotX.exe` and the Windows App SDK files its
preferences window (WinUI 3) loads on first use. The app needs no installer: a release is
`ScreenShotX-<version>-windows-x64.zip`, a zip that holds the program folder (pruned to the
files the app needs) and `LICENSE`, to be unpacked anywhere into one folder. The exe is not signed, so SmartScreen may warn on the first start. A
release zip is made with:

```
pwsh windows/tools/package.ps1 -Out <directory outside the repo>
```

The script publishes the app with the version of the project file, builds that zip and prints
its SHA-256.
GitHub lists the same value as the asset's digest once the zip is uploaded to a release, and
that digest is what a running copy checks a download against, so compare the two after
uploading. The script uploads nothing; there is no CI step for Windows releases.

Running `ScreenShotX.exe` puts an icon in the tray and restores the pins of the last run
(unless `autoBackup` is off).

| Entry point | Default |
|---|---|
| Capture | F1, or left click on the tray icon |
| Capture and copy as soon as a region is chosen | Ctrl+F1 |
| Scrolling capture (`scrollCapture`); also `L` during a capture, once a region is chosen | not set |
| Custom capture (a dialog asks for the region and a delay) | Shift+F1 |
| Paste (pin the clipboard, or bring back the last closed pin) | F3, or middle click on the tray icon |
| Hide / show all pins | Shift+F3 |
| Switch to the next pin group | Ctrl+F3 |
| Click-through for the pin under the pointer | not set |
| Paste the clipboard's text into the program in front as a picture (`pasteAsImage`) | not set |
| Paste the clipboard's formatted text there as plain text (`pasteAsText`) | not set |
| Menu | right click on the tray icon |

All ten hotkeys can be changed in the preferences window, the first eight on the Hotkeys page
and the two paste hotkeys on the Pins page, or in the settings file. A hotkey that another
program holds is reported in a tray notification and left unregistered. The tray menu has, in
order: capture, capture and copy, scrolling capture, custom capture, paste, hide / show all pins, the "Pin
groups" submenu (a submenu per group, next and previous group, the group manager, new, rename,
close and clear), restore off-screen pins, then "show all pins" while some are shown alone
(Solo) and "turn click-through off for all pins" while any pin is click-through, clear capture
history, disable hotkeys, preferences, help, "install version N" (or "download version N" for
a copy that cannot install it) once a check has found a newer release, check for updates, quit.

### Command line

The grammar is `docs/spec/04-commands-hotkeys.md` §4.7: `ScreenShotX [--config PATH] <command>
[options]`. This is what `ScreenShotX.exe --help` prints:

```
Usage: ScreenShotX [--config PATH] <command> [options]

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
                                  | ocr | print. Several targets joined with ';'
    --scroll                      Join what scrolls through the region into one tall picture
  custom-capture                  Ask for a region and a delay, then capture
  whiteboard                      A blank screen to draw on
    --color RRGGBB                Fill colour instead of white
    --screen                      Only the display under the pointer
  pin                             Pin the clipboard content
    --text TEXT                   Pin this text instead
    --file PATH [PATH...]         Pin these image files instead
    --pos X Y                     Top-left corner of the pin
  show-pins | hide-pins | toggle-pins
  restore-pins                    Move pins that are off every display back into view
  group new NAME                  Create a pin group and switch to it
  group switch NAME | group next | group previous
  group close NAME                Close a group and destroy its pins
  group rename OLD NEW
  group manager                   Open the window that renames, closes and reorders groups
  paste-as-image                  Paste the clipboard's text into the program in front, as a picture
  paste-as-text                   Paste the clipboard's formatted text there as plain text
  clear-group                     Destroy every pin in the current group
  clear-history                   Delete the capture history
  enable-hotkeys | disable-hotkeys | toggle-hotkeys
  click-through                   Toggle click-through on the pin under the pointer, or turn it off on all
  preferences                     Open the settings
  check-updates                   Look for a newer release
  quit
  --help, --version

--config PATH names the settings file when the app starts; pins and history live next to it.
```

`paste-as-image` and `paste-as-text` send Ctrl+V to whatever window has the keyboard at that
moment, so they are meant for their hotkeys rather than for a script.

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
| `pins\` | `manifest.json` plus one `<ID>.png` per pin; an animated pin also has its `<ID>.gif` |
| `snips\` | Capture history: `NNNNNN.png` (the whole frozen screen), `NNNNNN.json` (annotations, only when there are any), `NNNNNN.txt` (area and selection) |

The pin manifest has the shape of `docs/spec/03-pin.md` §3.10, ids being upper-case UUIDs.
For a still pin Windows keeps turns and flips in the image itself and writes 0 / false for
them; a still record from elsewhere with a turn or flip has it applied to the pixels and its
image rewritten. An animated pin keeps its GIF unchanged (`animationFile`) and its turns and
flips in `quarterTurns` and `flippedHorizontally`. A pin fixed to one virtual desktop records it
in `desktop`. A pin that
would be off every screen is moved back onto the primary one. An unreadable manifest is renamed
to `manifest.unreadable-<time>.json` and the images are left alone. Pins of every group are
loaded; only those of the current group are shown.

The log is always at `%APPDATA%\ScreenShotX\logs\screenshotx.log`, also with `--config`; every
capture logs the time from trigger to ready.

## What exists

- **Capture**: frozen screen on every monitor; the window under the pointer offered as the
  region, or the UI element under it after Tab, with the wheel stepping to its parents and
  back; programs can be left out of detection or detected conservatively; drag to select
  (Shift for a square), eight handles, move and resize by mouse and by keys, a typed size or
  fixed proportions; magnifier with colour readout and colour copy in the chosen formats; size
  label, named region presets (P or a click on the size label), regions of earlier captures
  (R), cross lines on an Alt tap, key hints, captured pointer shown or hidden; F5 freezes the
  screen again; capture history that can be stepped through (`,` and `.`) with its
  annotations; copy / pin / save / quick save / print (Ctrl+P) / text recognition,
  configurable actions for Enter, double click and middle click; preset regions and silent
  captures from the command line, delayed capture, the custom capture dialog, automatic
  saving; whiteboard in any fill colour, on all displays or one; optionally, a lone press of
  the Windows key does not open the Start menu while a capture is open.
- **Scrolling capture**: choose a region, press `L` or the toolbar button, and scroll; what
  comes into view is joined into one tall picture (up to 60 000 rows or 100 million pixels). A
  panel beside the region, which is never in the picture, shows its end and size, can scroll by
  itself, and copies, saves or pins the result. Also from the tray, a hotkey and
  `capture --scroll`. Page headers appear once, and a view that does not fit is refused rather
  than joined wrongly.
- **Text recognition** uses the recognizer built into Windows and copies the text it finds,
  followed by the content of QR codes. Text needs a recognition language installed in Windows;
  QR codes do not. When nothing is found the clipboard is left alone and a message says so.
  Barcodes are not read.
- **Annotation** during capture, on a pin and on the whiteboard: rectangle, ellipse, line,
  arrow, pencil (drawn as smooth curves), marker, mosaic, blur, text (system edit box, so input
  methods work; bold, italic, outline and font), step numbers, eraser; polylines, line styles,
  filled and rounded shapes; brush and rectangle modes for marker, eraser, mosaic and blur;
  strength of mosaic and blur; an opacity slider; eight colours plus the system colour dialog,
  Alt+C for the colour under the pointer; size by wheel, keys and toolbar; a style per tool
  that survives restarts; any annotation can be picked up again with Ctrl and moved, resized
  (also Shift+wheel), restyled or deleted; undo / redo / clear all; toolbar that follows the
  selection, with the button under the pointer highlighted and labelled, and Shift+click on
  save for a quick save.
- **Pins**: from a capture (where it was taken, or centred), the clipboard (image, text, HTML
  as styled text, colour value, copied image files; text only while `textToImage` is on, the path
  of a copied file that is not an image only while `neverPinFilePaths` is off), text or image files given on the command line;
  animated GIFs play; move, zoom (at the pointer, by the edge, by wheel), opacity, rotate,
  flip, greyscale, invert, thumbnail mode, click-through, snapping with Shift, a soft shadow
  or a thin frame, transparency with four background modes, dropping image files, image data,
  text or HTML on a pin, selecting several pins and acting on them together, Solo (show only
  the selected pins), a duplicate check on paste; right-click menu, copy, save, quick save,
  print (Ctrl+P), replace from clipboard or from a file, view in folder, annotate; close / hide
  all / destroy as three different things; groups (create, switch to the next or previous,
  rename, close, reorder in the group manager window, move a pin to a group, clear); a pin can
  be fixed to one virtual desktop; saved to disk and restored at the next start.
- **Paste converted**: paste the clipboard's text into the program in front as a picture, or
  its formatted text as plain text (`paste-as-image`, `paste-as-text`, and hotkeys that are not
  set by default).
- **App**: tray icon and menu, ten configurable global hotkeys with clear failure messages,
  single instance with a command line, JSON settings reloaded on change, preferences window,
  hot corners, sounds (the system's or a chosen `.wav` file) and a notification for copy and
  quick save, update check against the project's releases (daily, from the tray, and with
  `check-updates`) and installing a newer release in place, start with Windows, optionally as
  administrator, PNG / JPEG / BMP output with a JPEG quality setting, a save dialog that can
  start with the last chosen format.

## Self-test

```
ScreenShotX.exe --selftest <directory> [--clipboard] [--scroll-only]
```

Drives the real capture, annotation and pin code on the live desktop and writes `report.txt`
plus pictures of the screen into the directory. It covers the screen for a moment several
times, so leave the mouse and keyboard alone while it runs, and with `--clipboard` it
overwrites the clipboard. `--scroll-only` runs just the part on scrolling capture. The pictures contain whatever is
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
| Unit tests (`ScreenShotX.Core.Tests`) | 889 pass |
| Self-test | 380 checks pass |
| Smoke test | 47 checks pass, last run before scrolling capture was added |
| CsWin32, Direct2D, DirectWrite and WIC under NativeAOT | Work; no trim or AOT warnings |
| Trigger to ready, 1920×1080 | Median about 35 ms (targets: median 80, 90th percentile 150); the self-test measures it on every run |
| Selection, window and element highlight, stepping to parent elements, magnifier, key hints, cross lines, presets, typed sizes and proportions, F5, whiteboard, history replay | Checked by the self-test, pixel-for-pixel where it matters |
| Scrolling capture: joining, headers, scrolling back, jumps, scrolling by itself, the panel and frame staying out of the picture, every way to start and end it | The joining by unit tests on generated pages, and on articles, a table, a card grid and a chat drawn by Edge without a window at 100, 125 and 150 % (no visibly different row; the chat only by its height), and on lists of similar entries with a highlight under the pointer drawn by Chromium without a window at 100, 125 and 150 % (every line of text in its place). The rest by the self-test on a scrolling window of its own, compared pixel for pixel |
| Text recognition and QR codes | Run for real by the self-test on pictures it makes, and by the smoke test through `-o ocr`; text needs a recognition language installed. The QR reader was also run on 46 codes made by another program (libqrencode), turned, mirrored, inverted, blurred, noisy and in perspective, and read all of them |
| Printing, of a capture and of a pin | Checked by the self-test up to a page drawn in memory; nothing has been sent to a real printer |
| Annotations: every tool, picking any annotation up again, brush and rectangle modes, strength, opacity, text styles, undo and redo, the JSON round trip | Checked by the unit tests and, drawn through the mouse handlers, by the self-test |
| Pins: groups and the group manager, HTML, transparency, shadow, animated GIFs, Solo, drop, multi-select, edge resize, thumbnail, click-through, fixing to one virtual desktop, paste as image / as plain text, close / restore / destroy, save and restore across an exit | Checked by the self-test |
| Preferences window, hot corners, custom capture, update check (against a prepared answer), the scheduled-task definition for "start as administrator" | Checked by the self-test |
| Installing an update in place: download, digest and version check, swap, restart, roll-back | Checked by the self-test in copies of the published exe, against releases served from files |
| Real input: a global hotkey starts a capture, drag, Enter copies, right click, text box and Esc, Alt tap, Space, F5, preset menu, whiteboard (also with a colour and one screen), toolbar labels, the Windows key guard, Ctrl picking up a stroke, Shift+click quick save, drawing and moving a rectangle, undo, Ctrl+T pins, close / paste back / hide all, restore after a restart, Shift+Esc | Checked by the smoke test |
| Command line: silent capture to PNG and BMP, delay, quick save with a custom folder and name, exit 2 with a message for a bad option, `--version`, `--help`, `quit` with nothing running, `capture --area` starting the app, `--size`, `--last`, relative `file:` paths, `pin --text`, `clear-group`, `clear-history` | Checked with real second processes |

## Not verified yet

- **Installing a real release to a successful restart.** Against the real release page the
  installer was run once by hand in a scratch copy: check, download through the redirect to
  GitHub's file store, digest and version check and the swap all passed with release 0.1.0,
  and the run ended in the roll-back, as it must, because 0.1.0 predates the installer and does
  not report back after the restart. A real release installing over the network and restarting
  successfully stays untried until the next release exists. The refusals for a signed copy and
  for one running as administrator are code the tests cannot reach without a signed build or an
  elevated process.
- **Virtual desktops and pasting converted content.** The test machine has one virtual
  desktop, so moving a fixed pin between desktops was not tried. Paste as image / as plain text
  was tried only into a window of the test's own.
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
- **Scrolling capture in other programs.** The whole feature ran only over a window of the
  self-test's own. Joining was also tried on pages drawn by Edge, but not in a browser
  window, a chat program or a document viewer that is really on the screen.
- **Use by hand.** The tests call the same handlers the mouse and keyboard reach, or inject
  input. The tray and pin menus, typing text with an input method, the dialogs and the
  preferences window have not been worked through by a person.
- **Minimum Windows version.** The project file sets Windows 10 2004 (10.0.19041) as the
  minimum; nothing older than the Windows 11 test machine has been tried.

## Missing or provisional

The list of spec features that are not done is "Not done yet" in `docs/platform/windows.md`,
ordered by capture, annotation, pins and the rest; it is kept there and not repeated here. The
points that matter most to someone building or trying the app:

- **Updates.** When a check finds a newer release, the app offers to install it and restart.
  It downloads the release's Windows zip, checks that its SHA-256 equals the digest the release
  lists, that every file name in it is a plain path inside the program folder, and that the
  program inside names ScreenShotX in exactly the release's version, then moves each file it
  replaces into `ScreenShotX.previous`, moves the new files in and starts the new program. If
  the new copy does not report back within 15 seconds, every step is undone and the running
  version stays. Pins and the `--config` settings file carry over. A copy that
  cannot install in place (it carries a code signature, runs as administrator, or the release
  has no Windows package or no digest) offers the download page instead. Release 0.1.0 has no
  installer, so a copy of 0.1.0 is updated by replacing `ScreenShotX.exe` by hand.
- **The exe is unsigned**, and there is no installer. Because nothing is signed, the digest
  check stands in for a signature check.
- **The legacy-bitmap clipboard option** of the spec is not offered; the clipboard already gets
  a plain `CF_DIB` without alpha next to the PNG.
- **Screen grab uses GDI `BitBlt`.** It costs about 13 ms per megapixel: fine at 1920×1080,
  too slow for the 80 ms target on large multi-monitor desktops, and it does nothing for HDR.
  `ScreenGrabber` is the only class involved.
- **Looks are provisional** where the spec has no values yet: toolbar size, palette, pin
  frame, text-pin style. They are constants at the top of the classes that use them.
- **User-visible text** is in English and Simplified Chinese, side by side in the
  `Strings*.cs` files; the `language` setting chooses (spec 05 §5.7).
- **The tray icon** is drawn in code as a stand-in for a real icon.

# Windows implementation notes and handover guide

This document is for the person or coding assistant who takes over development on a Windows machine. Once you have read it and `AGENTS.md`, you can start the first milestone.

## State at handover

- There is no Windows code in the repository. You create the `windows/` folder.
- The behavior spec is in `docs/spec/`, first draft complete. It is based mainly on the reference product's public docs and changelog. First-hand observation has only been done on macOS, and only partly.
- Every behavior marked Windows-only in the spec has only a docs source; nobody has verified it on Windows.
- The macOS line works in parallel on another machine and does not touch `windows/`.

## Tech stack

Below are the decisions made so far and the reasons. Items marked "unverified" were decided without a Windows machine; verifying them is your first task.

| Area | Choice | Reason |
|---|---|---|
| Language and runtime | C# + the latest stable .NET, with NativeAOT | Fast startup, small memory; a new project has no migration burden |
| Capture overlay, pin windows | Plain Win32 windows, custom drawn | The overlay must appear the instant the hotkey is pressed, and there may be dozens of pins at once; borderless, always-on-top, layered windows are most controllable in Win32 |
| Win32 interop | CsWin32 source generator | No hand-written P/Invoke declarations; NativeAOT friendly |
| Drawing | Direct2D, through Win2D or directly | Annotation, mosaic, blur and pin scaling all need hardware acceleration |
| Settings and other ordinary UI | WinUI 3 (Windows App SDK) | Modern, native look; used only for ordinary windows, not for the overlay or pins |
| Screen capture | Windows.Graphics.Capture first, DXGI Desktop Duplication as fallback | The former supports HDR and per-display capture; the latter covers older systems |
| Window and element detection | Win32 enumeration for windows, UI Automation for elements | Matches spec 01, section 1.5 |
| Global hotkeys | `RegisterHotKey` | The standard way; "capture by holding a modifier and dragging" needs a low-level hook and is P2 |
| Text recognition | Windows.Media.Ocr | Built into the system, offline |
| Distribution | Mainly an unpackaged portable build | The spec requires a portable mode that keeps the config in the program folder |

WPF is not chosen because it does not support NativeAOT. Avalonia, Qt, Tauri and Electron are not chosen because the project has decided that each platform uses native technology.

### Must verify before starting (unverified)

1. **.NET version**: confirm which is the latest stable release (when this was written, expected to be .NET 11 + C# 15). Create the project with it.
2. **NativeAOT compatibility**: whether WinUI 3, Win2D and CsWin32 compile and run under NativeAOT on that version. If any of them does not, move the target framework back to the previous LTS, keep everything else, and write the result back into this document.
3. **WinUI 3 alongside custom Win32 windows**: confirm that one process can have both a WinUI 3 settings window and its own Win32 windows and message loop. If not, the settings window can use another approach; the overlay and pins stay on Win32.
4. **Minimum system version**: provisionally Windows 10 1903. Confirm how Windows.Graphics.Capture differs across target versions (in which version removing the yellow capture border and the pointer capture switch become available), and fix the final number.

Write the results straight into the table above and remove "unverified".

## Folder layout

```
windows/
  ScreenShotX.sln
  src/
    ScreenShotX.App/        entry point, tray, single instance, command dispatch
    ScreenShotX.Capture/    capture, overlay window, selection, window and element detection, magnifier
    ScreenShotX.Annotate/   annotation model and rendering
    ScreenShotX.Pin/        pin windows, groups, backup and restore
    ScreenShotX.Settings/   settings read/write, WinUI 3 settings UI
  tests/
```

This is a suggested starting point. Adjust it as needed and update this section when you do.

## First milestone: the minimal loop

Goal: press the global hotkey → all screens freeze and fill the display → drag out a selection → press Enter to copy to the clipboard, or press `Ctrl+T` to pin it as a small always-on-top window.

To do:

1. A single-instance process resident in the tray; a repeated launch hands its command-line parameters to the existing instance (spec 04 section 4.4, 06 section 6.6).
2. One global hotkey triggers capture, default F1.
3. Grab the current image of every display, in physical pixels.
4. One borderless always-on-top window per display shows the frozen image, with a dark mask outside the selection.
5. Drag with the mouse to create the selection; anchors can be dragged to adjust it; a size label is shown.
6. Enter or `Ctrl+C`: write the selected image to the clipboard. Esc or right click: cancel.
7. `Ctrl+T`: create a pin window at the selection's original position; it can be dragged, zoomed with the wheel, and closed with Esc.
8. Log the time from hotkey to overlay interactive.

Done criteria:

- On a dual-display setup with one screen at 100% and one at 150% or 200%, the selection, size label and output image pixels are all correct, and the selection can span screens.
- Overlay ready time median no more than 80 ms, 90th percentile no more than 150 ms (spec 06 section 6.1).
- Pin windows do not appear in the Alt-Tab list.
- It can still be triggered and displays correctly when the foreground is a full-screen program.

This milestone deliberately includes the two things most likely to go wrong: multiple displays with mixed scale factors, and how fast the overlay appears. If they do not pass, every later feature is built on a wrong foundation.

## Order after that

| Milestone | Content | Spec |
|---|---|---|
| 2 | Window detection and highlight, magnifier and color picking, pixel-level keyboard control, save to file and quick save | 01, 05 |
| 3 | Annotation: rectangle, ellipse, line and arrow, pencil, mosaic, text, undo and redo | 02 |
| 4 | Full pin features: all kinds of clipboard content, opacity, rotate and flip, close and restore, groups, restore after restart | 03 |
| 5 | Settings UI, all global hotkeys, command-line interface | 04, 05 |
| 6 | UI element detection, capture history replay, whiteboard, remaining P1 | 01 |

P2 features are scheduled after that. Priorities are marked in the spec tables; they are first-draft suggestions that the product owner has not yet confirmed item by item.

## Spec items that need special care on Windows

These behaviors are in the spec but hold only on Windows, or have special cases on Windows:

- A hotkey containing Alt closes any open menu; when the app is not elevated and the foreground window is elevated, global hotkeys do not respond (04 section 4.2).
- Combinations with the Win key are often taken by the system; PrintScreen may be taken by OneDrive or the built-in screenshot tool (04 section 4.2).
- During capture a single Win key press can optionally be blocked, without affecting Win combinations (05, capture settings).
- Windows can be excluded from detection by process name; programs that element detection would bring down get the conservative method (01 section 1.5).
- Window detection bounds must fit the visible edges: the window rectangle the system returns often includes invisible borders, so correct it with DWM's extended frame bounds (01 section 1.5).
- The clipboard can optionally be written in the legacy bitmap format for compatibility with a few programs; the DPI must then be written correctly (05 section 5.4).
- Pins fixed to a given virtual desktop or to all of them (03 section 3.8).
- Turn clipboard text into an image and paste it straight into the current program; turn HTML into plain text and paste it (03 section 3.8).
- When the config is placed in a folder that needs administrator rights it cannot be written; show a message instead of losing it silently; portable mode (05 section 5.2, 06 section 6.4).
- Run on startup, optionally as administrator (05, general settings).
- How pin dragging behaves when "show window contents while dragging" is off (06 section 6.4).
- Some anti-screenshot software kills the processes of known screenshot tools (06 section 6.4). This is for awareness only; do not fight it.

## Observing the reference product on Windows

Many `[to verify]` items in the spec, and all Windows-only behaviors, need someone to actually use the reference product on Windows to confirm them. The reference product started on Windows, and the Windows version has more features than the macOS version, so these observations are valuable.

- The boundaries are in the "Information boundary" section of `AGENTS.md`: only user-level operation and observation, no analysis of its executable.
- The observation items can reuse sections A to F of `docs/observation-checklist.md`; most of them are platform independent. That file is maintained by the macOS line, so do not edit it. Write Windows observations straight back into the matching items in `docs/spec/`, tagged `[observed Windows]` plus the reference product's version number.
- When the two platforms' results differ, do not overwrite the other platform's result. Write both platforms' behavior side by side in the spec.
- Observe first what the first milestone needs: the look of the overlay, the selection border and anchors, the position and format of the size label, the pin window's shadow and default position.

## Shared data formats

The formats of the settings file, the pin manifest and the annotation data must be the same on both platforms, but none of them is defined yet. The rule: whichever platform needs a format first drafts its definition under `docs/spec/` (versioned JSON), says "affects the other platform" in the commit message, and the other platform implements it as written. The first milestone needs no persisted format, so it is not blocked by this.

Storage location on Windows: settings and data default to `%APPDATA%\ScreenShotX\`; in portable mode they go in the program's folder.

## When the spec does not cover a case

1. First see how the reference product does it on Windows, write it into the spec and tag it `[observed Windows]`.
2. If the reference product's way is clearly bad or does not fit, decide one yourself, write it into the spec tagged `[decision]`, and give the reason.
3. If it is a behavior both platforms must follow (not Windows-only), name it in the commit message so the macOS line sees it.

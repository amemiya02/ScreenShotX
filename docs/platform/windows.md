# Windows implementation notes

This document describes how the Windows app is built and what state it is in. How to build, run and test it is in `windows/README.md`.

## Current state

- The app is in `windows/`. It covers all six milestones below; the parts of the spec that are still missing are listed under "Not done yet".
- Three layers of tests: 889 unit and property-based tests for the pure logic (including shrinking property tests covering historical bug classes), a self-test of 380 checks that runs the real app in-process (`ScreenShotX.exe --selftest <folder>`), and a real-input smoke test of 47 checks that drives a published build with injected mouse and keyboard input (`windows/tools/smoke-test.ps1`). All of them pass on the test machine; the smoke test was last run before scrolling capture was added.
- Verified on one machine only: Windows 11, one 1920 × 1080 screen at 100 %. Screens with mixed scale factors and a full-screen foreground program have not been tried.
- Observation of the reference product on Windows covers only the capture screen right after the trigger. The reference product runs elevated on the development machine, so injected input cannot drive it; anything further needs a person at the keyboard.

## Tech stack

What is in use, and why. Where the plan made before there was a Windows machine turned out differently, the reason is given.

| Area | Choice | Reason |
|---|---|---|
| Language and runtime | C# on .NET 11, NativeAOT, `win-x64`, target `net11.0-windows10.0.19041.0` | Fast startup, small memory, self-contained |
| Capture overlay, pin windows, tray and pin menus | Plain Win32 windows, custom drawn with Direct2D; native menus | The overlay must appear the instant the hotkey is pressed, and there may be dozens of pins |
| Preferences window | WinUI 3 (Windows App SDK 2.7, component package `Microsoft.WindowsAppSDK.WinUI` only), unpackaged and self-contained, loaded the first time the window opens | Fluent controls, Mica, light/dark/high contrast and a hotkey control a first-party app has; loading it lazily keeps startup and the capture path free of it. The other ordinary windows (custom capture, group manager, update progress, message boxes) are still Win32 |
| Win32 interop | CsWin32 source generator, `allowMarshaling: false` | No hand-written P/Invoke declarations; NativeAOT friendly. The APIs in use are listed in `NativeMethods.txt` |
| Drawing | Direct2D and DirectWrite, called directly | The same renderer draws annotations on screen and into the output image |
| Image files | WIC for reading and for JPEG / BMP, our own writer for PNG | No dependency beyond the system |
| Screen capture | GDI `BitBlt` into a DIB, about 13 ms per megapixel | Simple and fast enough: the overlay is ready in about 35 ms (median) on the test machine. Windows.Graphics.Capture or DXGI duplication is the next step when HDR or speed asks for it |
| Window detection | Win32 enumeration with DWM extended frame bounds | Matches spec 01, section 1.5. UI elements come from UI Automation, asked on a worker thread |
| Global hotkeys | `RegisterHotKey` | The standard way |
| Settings and manifests | System.Text.Json with source generation | Reflection-free, as NativeAOT needs |
| Distribution | Unpackaged: one folder with `ScreenShotX.exe`, the Windows App SDK files and `LICENSE`, released as `ScreenShotX-<version>-windows-x64.zip` (made by `windows/tools/package.ps1`); no installer, a running copy replaces itself with a newer release | `--config PATH` gives a portable setup: all data except the log lives next to that file |

Win2D was planned but not used: Direct2D covers it.

WinUI in a NativeAOT Win32 app, as it is done here (`Fluent/` in the app):

- Every initializer of the Windows App SDK is off (`WindowsAppSdk*Initialize=false`), and `DISABLE_XAML_GENERATED_MAIN` keeps the program's own `Main`. `XamlHost.Ensure` does by hand what the self-contained initializer would do, on the UI thread and only when a WinUI window is first wanted: it sets `MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY` (and `…_PID`) for the process, calls `WindowsAppRuntime_EnsureIsLoaded`, creates a `DispatcherQueueController` on the thread, creates the `Application` object, calls `WindowsXamlManager.InitializeForCurrentThread`, and only then loads the application's XAML resources. Any other order fails (no dispatcher queue, `E_UNEXPECTED`, or `RPC_E_WRONG_THREAD`).
- The application object (`FluentApp.xaml`) must be the project's `ApplicationDefinition`; as an ordinary page it gets no XAML type information and not even `XamlControlsResources` can be read ("XAML parsing failed").
- `EnableMsixTooling` must stay on although the app is not packaged: without it the publish has no `ScreenShotX.pri`, and XAML cannot be found.
- The app's message loop gives every message to `ContentPreTranslateMessage` (exported by `Microsoft.UI.Windowing.Core.dll`) first, so that keyboard navigation and access keys work in WinUI windows.
- The WinUI window extends its content into the title bar (the `TitleBar` control), with a Mica backdrop and caption-button colours set per theme. Its handle comes from `Win32Interop.GetWindowFromWindowId`, so the rest of the app, and the self-test, treat it as any window.
- CsWinRT's analyzer warning CsWinRT1032 (collection expressions typed as read-only interfaces) is suppressed for the project: only the code under `Fluent/` passes values to WinRT, and it passes concrete types.
- The publish brings about 240 files (100 MB): every language of the SDK, WebView2, debugging symbols and metadata. `package.ps1` keeps 39 of them (62 MB unpacked, a 24 MB zip): the program, the WinUI binaries and `.pri` files, the `Microsoft.UI.Xaml` assets folder and the `en-us` and `zh-CN` resources.
- What it cost, measured on the test machine from the unpacked package (warm disk cache; before = the single-exe build without WinUI): start to tray ready 323 ms (before 299 ms; WinUI is not loaded at start); idle working set 43 MB (42 MB); preferences open, from the command to a visible window, 318 ms the first time, of which loading WinUI is about 50 ms and building the window about 300 ms, and 188 ms afterwards (before 140 ms each time); working set after the window was open 153 MB (72 MB); capture trigger to overlay ready, median of 7, 36.5 ms before and 34.7 ms after the window was opened (35.2 and 34.4 ms). The release zip is 24.3 MB with 39 files (before 2.1 MB with 2). The first start after unpacking took about 1 s, the virus scanner reading the new files.

Things that turned out to matter:

- Per-monitor-v2 DPI awareness is declared in the manifest. All geometry is in physical pixels of the virtual screen.
- Keys are matched by scan code, so shortcuts do not move on other keyboard layouts. Input from tools that send no scan code is mapped from the virtual key.
- The capture and pin windows turn the input method off for themselves, otherwise a Chinese input method swallows the letter shortcuts. The text annotation's edit box keeps it.
- A multi-line edit control does nothing with Esc; the text box is subclassed so Esc ends typing only.
- Hiding the capture windows raises a deactivation notice, so the capture state is cleared before the windows are hidden.
- The update check goes through WinHTTP (part of Windows) on a worker thread and posts its result to the host window. `HttpClient` was not used: it would have added far more to the exe than the whole feature.
- Installing an update (spec 06 §6.7) uses only what Windows has: WinHTTP with redirects, cookies and authentication switched off (each redirect is judged by the app), BCrypt for SHA-256, and the version functions for the program's version resource. The zip reader, inflate and CRC-32 are the app's own (`UpdatePackage.cs` in Core, with unit tests that damage every byte of an archive), so `System.IO.Compression` is not linked in. The rules live in Core (`UpdatePackage`), the steps that touch the system in `UpdateInstaller.cs`: `Prepare` (download, check the digest, check every name in the archive with `UpdatePackage.ExtractFiles`, unpack the files into `ScreenShotX.update-<pid>` beside the exe, read each back and hold it open, check the program's version there), `Commit` (file by file, the exe last: move the file it replaces into `ScreenShotX.previous`, move the new one in, check it is the held file; then start the exe with `--after-update <pid> <secret>` and wait for the named event `Local\ScreenShotX.Update.<pid>.<secret>` that it sets once it has accepted its arguments; the secret is a new GUID per attempt, so only the two processes know the name), and the roll-back, which undoes the recorded steps in reverse. The restarted instance waits for the single-instance mutex, then deletes `ScreenShotX.previous`. `UpdateFlow` is the user's side: the task dialog, the progress window, the messages.
- The self-test never asks the network for a release. `Updater.Open`, the function that sends one HTTPS request, can be replaced by code only (nothing in the settings or on the command line reaches it); the self-test copies the published exe (alone: it runs without the WinUI files until a WinUI window opens) and a library file into a folder per case and starts the copy with `--selftest <out> --update-fixture <dir>`, which answers every request from files and then runs the app's own path from the check to the restart. That mode does nothing unless the file `ScreenShotX.selftest-copy` lies beside the exe, which the self-test writes into the copies it makes: an installed copy cannot be talked into it by a shortcut.
- `windows/tools/package.ps1 -Out <directory outside the repo>` publishes the app, puts `ScreenShotX.exe`, the Windows App SDK files it needs and `LICENSE` into `ScreenShotX-<version>-windows-x64.zip` (entry names with `/`, checked against the app's name rules) and prints its SHA-256, the value GitHub lists as the asset's digest after upload. `.github/workflows/release.yml` runs this script on `windows-latest` and `macos/Scripts/release.sh` on `macos-15` whenever a `v*` tag is pushed (or via manual `workflow_dispatch`), creating or updating the GitHub Release with both packages.
- JPEG quality is set through the WIC encoder's `ImageQuality` option. A chosen sound file is played with `PlaySound` (winmm).
- Size discipline under NativeAOT: one asynchronous stream call (`ReadToEndAsync` on a child process's output) pulled in about 250 KB of async machinery, `WindowsIdentity` about 35 KB, and `DateTime.ParseExact` about 12 KB. The code uses synchronous reads, three Win32 calls for the user's SID, and a plain number for the stored time instead. `-p:IlcGenerateMapFile=true` on publish shows where size goes.
- Hot corners poll the pointer ten times a second with `GetCursorPos`, and only while a corner has a command; there is no mouse hook.
- The preferences window is a table (`BuildPages` in `Fluent/SettingsWindow.Pages.cs`): sections and one line per setting, bound to a key of the settings file through `Settings.Value` and `Settings.With`, which read and write any key the same lenient way the file is read. `Fluent/SettingsWindow.cs` turns each line into a card (`ToggleSwitch`, `NumberBox`, `ComboBox`, `TextBox`, a folder field with the SDK's `FolderPicker`, or `HotkeyBox`, a key-cap display with a recording dialog). The table is built again when the texts are applied (`ApplyTexts`), so no text is cached. Opening it the first time takes about 0.2 s longer than the Win32 window did, the price of loading WinUI; later openings in the same run about 50 ms longer.
- "Start as administrator" is a scheduled task (logon trigger for the user, `HighestAvailable`, no time limit, normal priority), registered from an XML definition with `schtasks.exe` by an elevated second launch of the program (`--autostart-task on|off SID`, verb `runas`). The description of the task carries an ASCII token derived from the exe path, which is how the unelevated app recognises its own task in `schtasks /Query /XML` whatever the console code page does to the path. `schtasks` refuses a definition file that any process still holds open for writing, whatever the share mode, so the helper writes the file, closes it, reopens it read-only without write or delete sharing, checks that the bytes are still the ones it wrote, and keeps that handle until `schtasks` has read it. When `schtasks` fails, its error text goes to the log. The host window lets `TaskbarCreated` through the message filter so an elevated instance gets its tray icon back; `WM_COPYDATA` is not let through, so an elevated instance takes no commands from ordinary processes. Changing the option blocks the preferences window until the helper exits (at most 60 s).
- UI element detection cannot ask the system what is at a point, because the capture windows cover the screen and would be the answer. The window list taken when the screen is frozen keeps the window handles; a worker thread (multithreaded apartment) asks UI Automation for that window's element and walks the control view down to the smallest child containing the point. Calls have a 400 ms time limit (`IUIAutomation2`), a query a budget of 500 ms, only the newest question is answered, the answer comes back as a posted message, and a worker that does not come back within 2 s is abandoned and replaced. The calls go through the interfaces' method tables, because the generated wrappers throw on every failure and failures are ordinary here.
- F5 hides the capture windows, waits for two compositor passes (`DwmFlush`) and grabs again; deactivation is ignored meanwhile.
- The eraser is drawn with a bitmap brush of the unannotated frame, so it is the same code on screen and in the output. Mosaic, blur and eraser each compute a bit-exact copy scoped to the active selection (padded by `3 × radius` for blur and snapped to the block grid for mosaic) the first time they are needed, avoiding full-screen work on every strength.
- Annotations travel as the JSON of spec 02 section 2.8 (`AnnotationJson` in Core). A capture record is `snips/NNNNNN.png`, `NNNNNN.json` (only when annotated) and `NNNNNN.txt`, written in that order; the text file completes the record. Each tool's style is kept in `toolstyles.json` beside the settings file, as style objects of the same shape with sizes in logical units; that file is private to Windows.
- The whiteboard is an ordinary capture session over a white frame (or the `--color` fill) with a fixed, full selection.
- Text recognition (`TextRecognizer.cs`) uses `Windows.Media.Ocr` through its activation factory and plain method-table calls (no projection library), on a worker thread; it needs a recognition language installed in Windows and says so when there is none. How the recognized lines become text is `OcrText` in Core.
- Printing a capture (`Printing.cs`) goes through `PrintDlgW` and GDI (`StretchDIBits` onto one page); where the picture goes is `PrintLayout.Fit` in Core, the same for captures and pins. The tests draw onto a memory device context and never reach a printer.
- Text recognition cuts a picture taller than the recognizer's limit into strips between lines of text (`TextStrips` in Core). QR codes are found by our own reader, `QrReader` in Core, since Windows has none. Core knows no code pages, so text in one goes through `MultiByteToWideChar`. A code that does not name its encoding is read as UTF-8 when it is valid. With bytes that Latin-1 has no letters for it is Shift JIS if that gives kana, Windows-1252 if those bytes stand alone (curly quotes, dashes), and else what the system's own code page makes of it. Without them it is in the system's code page when its high bytes come in pairs (GBK, Big5, Korean), and else Latin-1; a single pair inside a word of Latin letters is two accented letters. Japanese without any kana is therefore misread on a Chinese system. About 170 codes in one picture are the most it looks for. A code found is painted white before the text is recognized, or its pattern would be taken for letters. A 1920 × 1080 screen without codes takes 10 to 25 ms.
- Scrolling capture is three parts. `ScrollStitcher` in Core joins the views: how it finds the movement is described at the class. `AutoScroll` in Core decides when to turn the wheel and by how much, from what came of the last look; it learns how far a notch goes. The stitcher remembers which cells of the view it has seen moving: only those can vouch that nothing moved, since a wallpaper that stays in place looks the same after a jump of any length. A browser that springs back at the end of a page leaves a plain strip there, which `TrimOverscroll` takes off when the picture is delivered. `ScrollCapture` in the app grabs the region 15 times a second into one reused bitmap and owns the two windows, `ScrollFrame` and `ScrollPanel`; `CaptureSession.Scroll.cs` starts it and delivers the picture. It tries out every file target (`ImageOutput.CanWrite`) and shows the print dialog before it closes the capture.
- The panel can lie over the region because of `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`, which works from Windows 10 2004 on, the minimum anyway. `BitBlt` then sees what is behind it, its shadow left out too. The frame needs no such thing: it is a window cut to a ring outside the region, layered and transparent to the mouse. Neither ever takes the focus; Enter and Esc come through `RegisterHotKey` for as long as the scrolling capture runs.
- `CAPTUREBLT` is used for those grabs only when the program underneath is itself a layered window, because it makes the pointer flicker on some machines. The pointer is never in the picture: `BitBlt` does not copy it.
- What the entries of a list share outvotes what tells them apart, so `ScrollStitcher` compares the best distances with each other directly (`Compare`): what fits at a wrong distance fits at the right one as well. `Agrees` then refuses a distance that only a narrow strip speaks for while another column contradicts it (the seconds of a log fit again after a minute, the minutes do not), one that hardly anything unique speaks for while another fits as well, and one at which more would have vanished than stayed.
- Each cell of a view has two fingerprints. `Hash` is exact and answers whether anything changed. `Form` finds the movement and only says which pixels are lighter or darker than the one to their left, so the highlight that follows the pointer through a list does not look like new content. With exact colors alone, the highlight joined lists of similar entries one entry off. Where the shapes cannot decide between two distances the exact colors do (rows that differ only in a status light), leaving out rows whose ground is another one. `Relit` keeps a page that darkens behind a message out of the picture: nearly all of it changes one way at once, while a highlight that moves on darkens one entry and lightens another. A page that darkens slowly is not noticed; it is bright in the picture again once the message is closed.
- Known limits of the joining: a blank stretch taller than the region cannot be crossed, since nothing in it shows how far it moved (the panel asks to scroll back; a taller region helps). A jump further than the region is tall is caught except where the content repeats at a fixed rhythm and nearly all of it is the same, such as a log of one message every few seconds, or bubbles of similar shape over a color gradient: there a few such jumps still find a wrong place. Scrolling by itself never jumps that far. Many photos that load late one after the other can make it ask to scroll back. So can a list whose entries all have the very same picture and hardly any text; beside an animation such a list, or a table whose rows differ only in a number, is in rare cases joined wrongly. The same goes for content without text: rows that differ only in one or two small marks, and long smooth slopes of color. Blocks of flat color without any text can lose a few rows where scrolling comes to rest.
- `ScrollStitcher` refuses a view rather than guess. When a program is found that it cannot follow, imitate it in `ScrollStitcherTests` first (the `Page` class there draws pages with headers, side panes, wallpapers, cards and scroll bars).
- The Windows key guard (`blockWinKey`) is a low-level keyboard hook that exists only while a capture is open. The key that keeps the Start menu shut is sent a moment later from another thread: sent from inside the hook call it does not work on Windows 11.
- The smaller rules of the capture screen added in the second round (color formats, typing a size, stepping between an element and its parents, stroke smoothing, where a toolbar button's label goes, when the Windows key guard acts, the lists of excluded and conservatively detected programs) are in `CaptureExtras.cs` in Core, with unit tests.

The same for pins:

- Every group's pins exist as windows; only the current group's are shown. `PinWindow` is split into parts: the window itself, `Drawing`, `Groups` (groups, selection, commands on several pins), `Menu` and `Extras` (shadow, animation, Solo, virtual desktop, printing, replacing by file). The pin entries of the tray menu are in `PinTrayMenu`. The rules that need no window (which clipboard format is pinned, orientation, composing animation frames) are `PinExtras.cs` in Core.
- An opaque pin is painted with GDI in `WM_PAINT` and its opacity is `SetLayeredWindowAttributes`. A pin with transparency hands a premultiplied bitmap to `UpdateLayeredWindow`; alpha 0 lets the mouse through ("transparent"), alpha 1 does not ("pseudo-transparent"). Changing between the two ways needs `WS_EX_LAYERED` cleared and set again.
- Drag and drop: `IDropTarget` is a hand-built COM object (a block of native memory with a function table of `UnmanagedCallersOnly` methods), since NativeAOT here has no COM marshalling. It needs `OleInitialize` on the UI thread.
- HTML: the "HTML Format" clipboard data is cut to its fragment and parsed by `HtmlSubset` in Core into text plus style runs; `HtmlImage` lays them out in one DirectWrite text layout (ranges for weight, style, size, family; brushes as drawing effects for colors; `HitTestTextRange` for backgrounds) and draws it with Direct2D into a bitmap.
- Transparency travels on the clipboard as the registered format "PNG", next to a flattened `CF_DIB`.
- The duplicate check compares a 64-bit fingerprint of the pixels and the source text, and is skipped while the clipboard sequence number is still the one from the pin's own copy.
- Annotating a pin reuses the capture session over the pin's image at 100 %; what is drawn becomes part of the pin's image.
- A pin with a shadow is always drawn through `UpdateLayeredWindow`, opaque or not: the shadow is a ring of premultiplied pixels around the picture; at 1:1 scale opaque pixels are copied directly without allocating a GDI DIB, and when scaled an opaque picture is scaled into the same surface by GDI, after which its alpha bytes are set. The window is larger than the picture by the shadow (8 logical units) or the frame (2) on each side; `FrameMargin` is that distance and everything that places a pin works from the picture's corner, not the window's.
- Animated GIFs are decoded with WIC frame by frame (`PinAnimation`); the position, disposal and delay of each frame come from the metadata query reader (`/imgdesc`, `/grctlext`), whose values are read straight out of the `PROPVARIANT`. The frames are composed into whole pictures up front by `Animation.Compose` in the core library and played by a window timer, which only idles while the pin is hidden.
- Virtual desktops use the documented `IVirtualDesktopManager`, called through its method table. It only tracks windows the shell lists: a tool window is on every desktop, and so is a window whose taskbar button was removed with `ITaskbarList::DeleteTab` (tried: the desktop id turns to all zeros at once). So fixing a pin to a desktop means taking `WS_EX_TOOLWINDOW` away and living with the taskbar button.
- Printing is `PrintDlgW` for a printer device context, then one page with `StretchDIBits`; where the picture goes is `PrintLayout.Fit` in the core library. The self-test replaces the dialog and draws the page into a bitmap in memory, so no test ever prints.
- "Paste as image" and "paste as plain text" rewrite the clipboard and then send Ctrl+V with `SendInput`, after waiting for the hotkey's own modifier keys to be released.
- The group manager is a `FormWindow` with a list box; it works through the same functions as the tray menu and the command line.

## Look

What the app draws itself with Direct2D (the capture chrome, pins, hints, the tray icon) follows the Windows 11 Fluent look, so it sits with the system instead of next to it. The tokens are in `Capture/Theme.cs`, the only place colours, radii, type sizes and motion timings are defined:

- Mode: light or dark from `AppsUseLightTheme`, the accent from `DwmGetColorizationColor` (adjusted when it is too dark or too light to read; fallback `#0067C0`), high contrast from `SPI_GETHIGHCONTRAST`, using the system colours from `GetSysColor` then. `AppHost` refreshes the tokens on `WM_SETTINGCHANGE`, `WM_DWMCOLORIZATIONCOLORCHANGED`, `WM_SYSCOLORCHANGE` and `WM_THEMECHANGED`, and redraws open pins and a running capture. `SCREENSHOTX_THEME=light|dark` forces a mode, for screenshots.
- Shape: controls 4 logical units round, surfaces (toolbar, cards, magnifier, toasts) 8; a 1-unit hairline border and a soft shadow of stacked translucent rounded layers on every surface.
- Surfaces: the toolbar and the key-hint panel show an acrylic-like fill, a blur of the frozen frame behind them under a tint. The blur is made on the CPU from block averages of the frame into a small bitmap that Direct2D scales up with linear filtering; it is made again only when the surface moves or the frame changes, so dragging the selection costs one small bitmap per move. Other cards use a plain layer colour.
- Type: Segoe UI Variable Text (Segoe UI where it is missing) for Latin text and numbers, Microsoft YaHei UI for Chinese, Consolas for coordinates; 12 for captions, 14 for body text. Icons are glyphs of Segoe Fluent Icons (Segoe MDL2 Assets on Windows 10); mosaic, blur, number and a few toggles are drawn as vectors, as the fonts have no fitting glyph.
- States: rest, hover and pressed fills, the selected tool and toggles on in the accent colour, disabled icons in the disabled text colour. Groups in the toolbar are set off by thin dividers.
- Motion: the toolbar and tooltips fade in (120 and 100 ms, ease-out, the toolbar sliding 4 units), toasts fade in and out (120 / 160 ms). Nothing moves when the system's animation effects are off (`SPI_GETCLIENTAREAANIMATION`), in high contrast, or in the self-test. The timer that drives it runs only while something is moving.
- Cost: text layouts are cached by text, font and size, and dropped with `InvalidateTexts()`, which is what a language switch must call; numbers are formatted into stack buffers; geometries, layers and stroke styles are made once per render target. Hotkey to ready stayed at the same median.
- Pins: a neutral shadow, a little deeper below, with a crisp ring of the accent or selection colour along the picture when the pin is active or selected. Hints near the pointer are layered windows drawn by Direct2D into a premultiplied bitmap.
- The tray icon is our own mark, drawn in code at the exact size asked for: a blue tile with a white viewfinder, readable on light and dark taskbars.
- Not changed: native popup menus. Dark menus need `SetPreferredAppMode`, which uxtheme exports only by ordinal and does not document, so the menus stay in the system's default look.

## Folder layout

```
windows/
  ScreenShotX.slnx
  src/
    ScreenShotX.Core/       pure logic without Win32: geometry, selection, annotations and their JSON
                            (AnnotationJson), toolbar layout, image operations, hotkeys, settings,
                            command line, pin manifest and groups (PinLogic), HTML subset (HtmlText),
                            hot corners, custom capture, scrolling capture (ScrollStitcher, AutoScroll), QrReader, update check, the autostart task definition,
                            the smaller capture rules (CaptureExtras), pin clipboard rules and
                            animation frames (PinExtras), update package checks with the zip reader,
                            inflate and CRC-32 (UpdatePackage)
    ScreenShotX.App/        the app: entry point, tray, single instance, command dispatch (AppHost),
                            custom capture dialog,
                            Updater, UpdateInstaller, Autostart, HotCornerWatcher, Feedback (sounds,
                            notifications), image reading and writing, the self-test (SelfTest*.cs)
      Capture/              screen grab, overlay windows, capture session, annotation editor and
                            renderer, scrolling capture, WindowFinder, ElementFinder, SnipHistory,
                            TextRecognizer, Printing
      Fluent/               WinUI: lazy loading (XamlHost), the window frame (FluentWindow), the
                            preferences window (SettingsWindow), the hotkey field (HotkeyBox)
      Pin/                  pin windows, clipboard content, drop target, HTML and text rendering,
                            tray menu entries, pin store, PinAnimation, PinPrinter, VirtualDesktops,
                            GroupManagerWindow, PasteConverted
  tests/
    ScreenShotX.Core.Tests/ unit tests for Core
  tools/
    smoke-test.ps1          real-input test of a published build
    package.ps1             builds the release zip (program folder, pruned) and prints its SHA-256
```

The split is by testability, not by feature: whatever can be decided without a window lives in Core and is unit-tested.

## First milestone: the minimal loop

Status: done, except that the dual-display and full-screen criteria below have not been checked (no such setup at hand).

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
- Pin windows do not appear in the Alt-Tab list. (Later exception: a pin fixed to one virtual desktop does appear there and in the taskbar, because the system keeps no window on a single desktop that it does not list; spec 03 section 3.9.)
- It can still be triggered and displays correctly when the foreground is a full-screen program.

This milestone deliberately includes the two things most likely to go wrong: multiple displays with mixed scale factors, and how fast the overlay appears. If they do not pass, every later feature is built on a wrong foundation.

## Order after that

| Milestone | Content | Spec | Status |
|---|---|---|---|
| 2 | Window detection and highlight, magnifier and color picking, pixel-level keyboard control, save to file and quick save | 01, 05 | Done |
| 3 | Annotation: rectangle, ellipse, line and arrow, pencil, mosaic, text, undo and redo | 02 | Done, plus marker, blur, step numbers, eraser, polylines, line styles, filled and rounded shapes, picking any annotation up again, opacity, mosaic and blur strength, brush and rectangle modes, text styles |
| 4 | Full pin features: all kinds of clipboard content, opacity, rotate and flip, close and restore, groups, restore after restart | 03 | Done; animated GIFs play (APNG and animated WebP show their first frame); also HTML as styled text, transparency, drop, multi-select, shadow, Solo, printing, the group manager, one virtual desktop |
| 5 | Settings UI, all global hotkeys, command-line interface | 04, 05 | Done |
| 6 | UI element detection, capture history replay, whiteboard, remaining P1 | 01 | Done: element detection with stepping to parents by wheel, history replay, earlier regions, pointer layer, key hints, cross lines, region presets, typing a size and fixed proportions, F5, whiteboard, text recognition with QR codes, printing, the Windows key guard, scrolling capture. What is left of each is under "Not done yet" |

## Interface language

- Every user-visible text is a property in `Strings*.cs` that returns `Lang.T("English", "简体中文")`, both wordings side by side. `Lang` resolves the `language` setting (resolver and tests in `ScreenShotX.Core/InterfaceLanguage.cs`), reads `system` from `GetUserPreferredUILanguages`, and raises `Lang.Changed` when the language changes. `AppSettings.Load` and `AppSettings.Replace` apply it, so OK in the preferences window and a hand edit of the file both switch at once.
- Whatever keeps a text builds it again: form windows register their texts (`FormWindow.Localized` and the `Func<string>` overloads of `Label`, `Button`, `CheckBox` and `CreateForm`) and override `OnLanguageChanged` for lists; the preferences window rebuilds its page table and relabels tabs, rows and lists without touching values; the hotkey table holds `Func<string>` names; the tray tip is rewritten and an open capture is redrawn. Menus, key hints and toolbar tooltips are built when shown.
- A unit test reads `Strings*.cs` and checks every pair (both wordings, the same placeholders, no Chinese in the English). The self-test runs in English, records every pair asked for through `Lang.Recorded`, and switches the language by editing its settings file while the preferences window is open.

## Not done yet

- Capture: quick annotation of an element by right click; a continuous F5 refresh without the capture windows flickering (holding F5 repeats the plain refresh); a transparent whiteboard over the live screen; reading barcodes and other codes than QR; scrolling capture sideways or upwards, and carrying annotations into it.
- Annotation: text has no background or shadow. Annotations are stored with capture history but not with pins: what is drawn on a pin becomes part of its image. The four most recently used mosaic/blur strength caches (scoped to the active selection) are kept.
- Pins: APNG and animated WebP (only their first frame is shown; GIF plays), pausing an animation, a pin fixed to one virtual desktop has not been tried with more than one desktop (the test machine has one) and is listed in the taskbar and by Alt+Tab while it is fixed, pasting as an image or as plain text has been tried only into a window of the test's own and only when that window could take the keyboard, right click on a group's name in the tray menu (each group has a submenu instead), bulk save of selected pins, always-on-top switch per pin, dragging a pin out as a file (not in the spec).
- Other: a same-signer check for updates (a signed copy does not install in place; the build is unsigned today), installing in place for a copy that runs as administrator, hot corners and tray clicks that can be customized further, tray icon styles, proxy settings of its own (the update check uses the system's), the legacy-bitmap clipboard option (the clipboard already gets a plain `CF_DIB` without alpha, which is the form that option is about). The tray icon is drawn in code, and the exe is not signed.
- Verification: installing an update has been run to a successful restart only with releases served from local files (the self-test, and once by hand with a package made by `package.ps1`). Against the real release page it was run once by hand in a scratch copy: check, download through the redirect to GitHub's file store, digest and version check and the swap all passed with release 0.1.0, and the run ended in the roll-back, as it must, because 0.1.0 predates the installer and does not report back after the restart. A real release installing over the network to a successful restart is therefore still untried until the next release exists. The same-signer and administrator refusals are decided by code the tests cannot enter without a signed build or an elevated process. Mixed scale factors, more than one screen, and a full-screen foreground program have not been tried. "Start as administrator" is written but has never been run through its confirmation prompt: automated tests must not raise one. Only the task definition was registered, read back and removed, without elevation. The default hotkeys F1, F3 and Ctrl+F3 could not be registered on the test machine because other programs hold them there; the tests use other keys.

## Spec items that need special care on Windows

These behaviors are in the spec but hold only on Windows, or have special cases on Windows:

- A hotkey containing Alt closes any open menu; when the app is not elevated and the foreground window is elevated, global hotkeys do not respond (04 section 4.2).
- Combinations with the Win key are often taken by the system; PrintScreen may be taken by OneDrive or the built-in screenshot tool (04 section 4.2).
- During capture a single Win key press can optionally be blocked, without affecting Win combinations (05, capture settings).
- Windows can be excluded from detection by process name; programs that element detection would bring down get the conservative method (01 section 1.5).
- Window detection bounds must fit the visible edges: the window rectangle the system returns often includes invisible borders, so correct it with DWM's extended frame bounds (01 section 1.5).
- The clipboard can optionally be written in the legacy bitmap format for compatibility with a few programs; the DPI must then be written correctly (05 section 5.4).
- Pins fixed to a given virtual desktop or to all of them (03 sections 3.8 and 3.9). A pin fixed to one desktop has to be a window the shell lists, so it shows in the taskbar and in Alt+Tab while it is fixed; the desktop is kept in the manifest's `desktop` key, which means something only on the machine that wrote it.
- Turn clipboard text into an image and paste it straight into the current program; turn HTML into plain text and paste it (03 sections 3.8 and 3.9). The keys are sent to whatever window has the keyboard, so the hotkeys `pasteAsImage` and `pasteAsText` are not set by default.
- When the config is placed in a folder that needs administrator rights it cannot be written; show a message instead of losing it silently; portable mode (05 section 5.2, 06 section 6.4).
- Run on startup, optionally as administrator (05, general settings).
- How pin dragging behaves when "show window contents while dragging" is off (06 section 6.4).
- Some anti-screenshot software kills the processes of known screenshot tools (06 section 6.4). This is for awareness only; do not fight it.

## Observing the reference product on Windows

Many `[to verify]` items in the spec, and all Windows-only behaviors, need someone to actually use the reference product on Windows to confirm them. The reference product started on Windows, and the Windows version has more features than the macOS version, so these observations are valuable.

- The boundaries are in the "Information boundary" section of `AGENTS.md`: only user-level operation and observation, no analysis of its executable.
- Write Windows observations straight back into the matching items in `docs/spec/`, tagged `[observed Windows]` plus the reference product's version number.
- When the two platforms' results differ, do not overwrite the other platform's result. Write both platforms' behavior side by side in the spec.
- Observe first what the first milestone needs: the look of the overlay, the selection border and anchors, the position and format of the size label, the pin window's shadow and default position.

## Shared data formats

The settings file, the pin manifest and the annotation data are defined in spec 05 section 5.5, spec 03 section 3.10 and spec 02 section 2.8, and Windows implements them as written. The capture history, the list of earlier regions and the per-tool styles are private to each platform.

Storage on Windows, by default under `%APPDATA%\ScreenShotX\`, or next to the file given with `--config`:

```
settings.json     settings
toolstyles.json   the style last used with each annotation tool
regions.txt       regions of earlier captures, newest first, one "x,y,width,height" per line
update-check.txt  the time of the last update check that got an answer, in seconds since 1970 UTC
pins/             manifest.json and one PNG per pin (<id>.png); an animated pin also keeps its GIF
                  beside it (<id>.gif, named in the manifest's animationFile)
snips/            capture history: NNNNNN.png (the whole frozen screen), NNNNNN.json (the annotations,
                  only when there are any) and NNNNNN.txt (the screen's area and the selection)
```

The log is always `%APPDATA%\ScreenShotX\logs\screenshotx.log`, also when `--config` is given: it is opened before the command line is read. Several processes can write to it at once (the running app, the elevated autostart helper, a second launch), so it is opened with Win32 `FILE_APPEND_DATA` and each line is written in a single atomic `WriteFile` call at the kernel's true EOF rather than racing `Seek` + `Write`.

A history record counts only when its `.txt` exists; it is written last, so an interrupted write leaves nothing that looks complete, and leftovers are removed at the next start.

## When the spec does not cover a case

1. First see how the reference product does it on Windows, write it into the spec and tag it `[observed Windows]`.
2. If the reference product's way is clearly bad or does not fit, decide one yourself, write it into the spec tagged `[decision]`, and give the reason.
3. If it is a behavior both platforms must follow (not Windows-only), name it in the commit message so the macOS line sees it.

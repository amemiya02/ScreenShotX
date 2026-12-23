# 01 Capture

Capture is a modal process. When triggered, it freezes the current image of every screen and shows it full screen. On the frozen image the user chooses a selection, optionally annotates it, and then outputs it or cancels.

## 1.1 Triggers

| Method | Description | Source | Priority |
|---|---|---|---|
| Global hotkey | Default F1, can be changed | [docs] [observed macOS 2.11.3] | P0 |
| Single click on the tray icon | Left click starts a capture | [docs] [observed macOS 2.11.3] | P0 |
| Command line | `snip` and its parameters, see 04 | [docs] | P1 |
| Delayed capture | Freeze the screen after a given number of seconds, for capturing menus and other UI that disappears | [docs] | P1 |
| Custom capture dialog | Enter position, size and delay before starting. On macOS it has its own global hotkey (default ⇧F1) and tray menu item | [docs] [observed macOS 2.11.3] | P2 |
| Capture by holding a modifier and dragging | Does not use a global hotkey. The reference product calls it modifier-drag capture; its example is Win + drag | [docs] Pro | P2 |
| Hot corners | Run a chosen command when the pointer rests in a screen corner | [docs] Pro | P2 |
| Scrolling capture | Join what scrolls through a region into one tall picture, see 1.15 | [decision] | P1 |

Preset selections after triggering (given on the command line or when binding a hotkey):

- Full screen (all screens)
- The screen under the pointer
- The current active window (Pro in the reference product)
- The area of the last successful capture
- A given rectangle `X Y W H`
- A given size `W H`, centered on the pointer, with optional locked aspect ratio

## 1.2 "Successful capture"

This concept is used throughout: only a successful capture enters capture history and triggers auto save. [docs]

Any of the following actions makes the capture successful:

| Action | How |
|---|---|
| Copy to clipboard | Toolbar copy button / `Mod+C` / Enter / left double-click inside the selection |
| Save to file | Toolbar save button / `Mod+S` (opens the save dialog) |
| Quick save | Shift + save button / `Mod+Shift+S` (saves straight into the quick save folder, no dialog) |
| Pin to screen | Toolbar pin button / `Mod+T` / middle click inside the selection |

On macOS the defaults are: double-click copies to the clipboard, Enter copies to the clipboard, middle click pins to the screen, and each of the three then quits capture. Each of the three is configured as an action plus a separate "then quit capture" checkbox, so an action can also be performed while staying in capture. [observed macOS 2.11.3]

The docs do not say whether print (`Mod+P`) counts as success. [to verify]

An optional fifth one: the command line can "only mark as successful", with no output anywhere, just to enter history and trigger auto save. [docs]

## 1.3 Cancel

- Press Esc at any time.
- Click the toolbar's close button at any time.
- Right click outside the editing state: with a selection, go back to "choose the selection again"; without a selection, quit capture.
- Cancel automatically when another program's window is activated (can be turned off in settings). [docs] [observed] (the log shows the capture screen quits when it loses focus)
- Optional: ask for confirmation when Esc is pressed. [observed] (config key `ask_for_confirm_on_esc`) Default off on macOS. [observed macOS 2.11.3]

Pro has an option "keep all capture history", so cancelled captures also enter history and a stray Esc loses nothing. [docs] Pro

Right click and Esc on macOS, with "confirm on Esc" off: [observed macOS 2.11.3]

| State | Input | Result |
|---|---|---|
| No region | Right click | Quits capture |
| Region chosen, no tool selected | Right click | The region is discarded; back to "no region" |
| Tool selected | Right click inside the region | Stays in editing, with the tool still selected |
| Any | Esc | Quits capture immediately |
| Region chosen | `Mod+T` (⌘T) | Pins the region and quits capture |

## 1.4 Selection

The selection is a rectangle on the frozen image. State machine:

```
no selection ──drag / click a detected window or element──▶ selection (adjustable)
selection ──select any annotation tool──▶ editing (mouse drag now draws annotations; the selection can still be adjusted with keys)
selection ──right click──▶ no selection
no selection ──right click / Esc──▶ quit
```

### Creating the selection

- Press and drag with the left button: a free rectangle.
- While the mouse moves, the window or UI element under the pointer is highlighted automatically (see 1.5); a click takes it. On macOS a click without dragging while a window is highlighted takes the highlighted window as the region. [observed macOS 2.11.3]
- Hold Shift while dragging: square selection. [changelog]
- Press Space while something is auto-highlighted: take the highlighted area. [changelog]
- `Mod+A`: full screen. Pressing it again toggles between "current screen" and "all screens". [changelog] The macOS key tips describe it as "select the active screen or the full screen". [observed macOS 2.11.3]
- `R`: the area of the last successful capture. The app remembers several previous areas; pressing `R` / `Shift+R` repeatedly steps backward / forward through them. The maximum count and whether it loops are configurable. [changelog] On macOS the default maximum is 8 (range 1–100) and loop is off. [observed macOS 2.11.3]
- Named preset areas: the current size can be saved as a preset and later picked from a menu. [changelog]
- During a drag, without releasing the mouse, hold Space: switch to moving the whole selection; release Space to go back to resizing. [docs]

### Adjusting the selection

- Drag one of the 8 anchors or an edge to resize; drag the inside to move.
- Anchors hide automatically when the selection's width or height is below a threshold. Default threshold 80 × DPI scale factor; 0 means always show. [docs]
- Pixel-level keyboard control (outside the editing state):

| Key | Effect |
|---|---|
| ↑ ← ↓ → | Move the whole selection by 1 pixel |
| `Mod` + arrow key | Move that edge outward by 1 pixel |
| Shift + arrow key | Move that edge inward by 1 pixel |
| W A S D | Move the mouse pointer by 1 pixel |
| Hold left button + W A S D | Move, grow or shrink relative to the edge being dragged (the method the reference product's docs recommend) |

- Option: swap the functions of WASD and the arrow keys; combinations with modifiers are not affected. [docs]
- Arrow keys and WASD accelerate when held down. [changelog]
- Shrinking cannot take the selection to a negative size. [changelog]
- Hold Shift while moving the selection: movement is constrained to horizontal or vertical. [changelog]
- The keys above still adjust the selection after entering the editing state. [changelog]
- Right click outside the selection while annotating: frame the selection again. [changelog] Exact meaning [to verify]. On macOS, right click *inside* the region with a tool selected keeps editing with the tool still selected (see 1.3). [observed macOS 2.11.3]
- `V`: copy the selection size as text. [changelog]
- The selection border width is configurable; whether anchors are shown is configurable. [changelog] macOS defaults: 2 px border, anchors shown. [observed macOS 2.11.3]
- The capture screen shows key tips; they can be turned off. [changelog] Default on (macOS). [observed macOS 2.11.3]

### Look of the capture screen on macOS

All of this is [observed macOS 2.11.3].

Entry:

- All content freezes. One borderless window covers the screen, including the menu bar and the Dock.
- Before a region is chosen, the window under the pointer is detected and shown as the candidate region: it is drawn at full brightness, and everything outside it is dimmed by a dark translucent mask.

Selection:

- Border: 2 pt, in the theme color (a medium blue).
- Eight circular anchors, about 8 pt across, blue with a white outline, at the corners and edge midpoints.
- Size label: a dark rounded rectangle with white monospaced text reading `W × H pt`, placed just above the top-left corner of the selection. When the selection touches the top of the screen, the label moves inside the selection at the top-left. Behavior at the other screen edges [to verify].
- The unit on macOS is points, not pixels. Both end points are included: a drag from (300, 300) to (800, 600) gives `501 × 301 pt`.

Key tips panel:

- Bottom-left of the screen, dark and translucent, one row per hint with key caps on the left. Its contents change with the state.
- Before a region is chosen: W A S D move the pointer by 1 pixel; Tab toggles between window detection and element detection; ⌘A selects the active screen or the full screen; R / ⇧R reuse previous capture areas; `,` / `.` replay capture history; `` ` `` / `!` show or hide the captured pointer.
- After a region is chosen: a row for the arrow keys (move the region by 1 pixel) appears, and the Tab and R rows go away.

### Size and shape (Pro)

- The size label next to the selection is shown in the free edition too (see above) [observed macOS 2.11.3]; clicking it to type a width and height directly is Pro.
- The size unit can be switched between px and dip.
- Fixed aspect ratio.
- Rounded-rectangle capture.
- Output with a shadow or border.

## 1.5 Window and UI element detection

- While the mouse moves, the top-level window under the pointer is framed automatically. With "auto detect UI elements" on, controls inside the window are framed as well. macOS defaults: window detection on, UI element detection off. [observed macOS 2.11.3]
- Tab: toggle between "detect windows" and "detect UI elements". [observed macOS 2.11.3]
- Mouse wheel: step between parent and child elements. [docs] Pro (not supported in the Linux version)
- The highlight frame animates when moving between targets; this can be turned off (default on). [docs]
- On macOS, UI element detection is off by default and needs the Accessibility permission; moving the pointer with WASD also depends on that permission. [docs] [observed macOS 2.11.3] (default off)
- Page elements inside browsers: on Windows, Chrome / Edge need the browser's accessibility support turned on to reach page elements (newer versions detect the web page area without it); Firefox works by default. When the scale factor is not 100% the bounds reported by the browser can be wrong. [docs] [changelog]
- Windows only: some windows can be excluded from detection by process name; for chosen processes a more conservative detection method can be used (detects slightly fewer elements, but does not bring the target down). [docs]

Detection rules revealed by the changelog: [changelog]

- Even with "auto detect UI elements" off, Tab still enters element detection temporarily; entering it with the wheel is Pro. The macOS hover help for the option confirms that Tab toggles it temporarily during capture. [observed macOS 2.11.3]
- Ignore transparent windows that cannot be clicked.
- The bounds of a full-screen window include the taskbar area but do not go beyond its screen.
- Window bounds must fit the visible edges and not be "one size larger" than the window (the window rectangle reported by the system often includes invisible borders and shadow).
- No element detection on windows that are not responding. Element detection interacts with the target program and can slow it down or even crash it, so it needs timeouts and isolation.
- The app's own pins (including their shadow area and thumbnail border) are also detectable targets.

Quick annotation of UI elements: with rectangle, ellipse, or the rectangle-fill mode of marker / mosaic / blur / eraser selected, a right click draws that shape around the UI element under the pointer. Requires "auto detect UI elements" to be on. [docs]

## 1.6 Magnifier and color picking

- The magnifier appears and hides automatically "at sensible times"; Alt shows it at any time. [docs] On macOS it is visible before a region is chosen and while the pointer is on an anchor. [observed macOS 2.11.3]
- The magnifier shows the enlarged pixels around the pointer, a center cross, the current coordinates and the color value of the current pixel. Layout on macOS: [observed macOS 2.11.3]
  - A panel that follows the pointer, offset about +8, +20 pt (below and to the right), about 177 × 222 pt in total.
  - Top part, about 177 × 120 pt: the enlarged pixels around the pointer, with a translucent blue cross through the center and a small square marking the center pixel.
  - Bottom part, dark background, white centered text: (1) the pointer position as `(x , y)`; (2) a color swatch followed by the color value, e.g. `255, 255, 255`; (3) two hint lines: press C to copy the color, press Shift to switch between RGB and HEX.
  - Zoom factor and which side it flips to near a screen edge [to verify].
- While the magnifier is visible:
  - `C`: copy the color value of the current pixel.
  - Shift: switch the color format (RGB / HEX). The exact cycle when more formats are configured [to verify].
- HEX can be uppercase. [docs] Default off on macOS. [observed macOS 2.11.3]
- The copied color value is text. It can be pasted into other programs, or pinned with "pin" as a color card (see 03). [docs]
- Pro: show a grid, change the zoom factor, turn the magnifier off completely.

Standalone color picking command (does not enter the full capture flow; picks one pixel's color and copies it). [docs] Pro

Additions from the changelog: [changelog]

- The zoom factor adjusts to the current screen's scale factor.
- The magnifier itself never appears in the captured image.
- The magnifier's usage tips, border and mask can each be turned on or off; tips are on by default. macOS defaults: usage tips on; magnifier shows the mask on; shows the selection border on; shows anchors off. [observed macOS 2.11.3]
- Besides RGB / HEX there are HSV, HSL and HSI color formats (showing them in the color picker is Pro). S, V, L and I range 0–100; the hue of gray is 0. On macOS the list of color value formats defaults to RGB only, with add / remove buttons. [observed macOS 2.11.3]
- Option: "copy HEX without #". Default off on macOS. [observed macOS 2.11.3]
- When picking a color from a pin succeeds, the magnifier flashes once as feedback; coordinates shown over a pin are local to the pin.
- `Alt+C` in the editing state: pick a color from the screen and make it the current pen color.
- macOS: the color space for picking is selectable, default sRGB. Choices: Native / P3 / sRGB / Generic RGB / Adobe RGB. [observed macOS 2.11.3]
- Auxiliary lines: a single press of Alt toggles full-screen cross lines (earlier it was hold-to-show). They can be disabled in settings, or set to show by default. macOS defaults: "show full-screen cross lines on start" off, "never show auxiliary lines" off. [observed macOS 2.11.3]

## 1.7 Capturing the mouse pointer

- When the screen is frozen, the pointer image and position are recorded too, as a separate layer.
- `` ` `` or `!`: show / hide the pointer layer. [observed macOS 2.11.3]
- Whether it is shown by default is set in settings. Default off on macOS. [observed macOS 2.11.3]
- Pointer capture can be disabled completely, for a faster capture response. [changelog] Default off (pointer capture not disabled) on macOS. [observed macOS 2.11.3]

## 1.8 Capture history

- In capture, `,` / `.` step backward and forward through earlier captures. [docs] [observed macOS 2.11.3] The docs do not say whether the selection and annotations are restored with it, or whether they can be edited further. [to verify]
- Only successful captures enter history (Pro can keep all).
- The maximum number of records is configurable. [docs] Default 20 on macOS, stored under the history folder. [observed macOS 2.11.3]
- F5: grab the current screen again, keeping the selection and existing annotations; hold to refresh continuously, release to freeze. [docs] [changelog] Pro
- At startup, files in the history folder that are no longer referenced are cleaned up. [changelog] [observed]
- Writing history files must be atomic (a crash halfway through must not leave a damaged record). [changelog]
- History is stored on disk and can be replayed after a restart. [observed] (stored under `snip/` in the history folder, one numbered file per capture)

## 1.9 Whiteboard mode

- Whiteboard: fill the screen with a solid color instead of the frozen image and go straight into annotation. A single Esc does not quit; a double Esc does. The toolbar is hidden by default and Space shows it; all other extra UI is hidden. [docs] [changelog]
- Pro: choose the fill color; enable only on the screen under the pointer; transparent whiteboard (the screen does not freeze; annotate over the live image).

## 1.10 Text recognition and barcodes (Pro)

- Run text recognition on the selection and copy the result.
- Recognize QR codes / barcodes on the screen or in a given image and copy the result; clear the clipboard when recognition fails.

## 1.11 Output

See [05-settings-output.md](05-settings-output.md). Points that matter at capture time:

- Output targets can be combined (Pro): given file → save dialog → print → quick save → clipboard → pin → only mark as successful → run an external command. They always run in this order, whatever order they are written in.
- Two modes: "output as soon as the selection is set" and "wait until the user finishes annotating". The latter ends only when the user clicks the copy button.
- On success, play a sound and show a notification; both can be silenced. [observed] (the app ships two sounds, one for capture and one for pin) macOS defaults: sound on copy to clipboard off; sound on quick save off; quick save notification on. The sound file can be replaced with another `.wav`. [observed macOS 2.11.3]
- The quick save notification shows the saved path; clicking it reveals the file in the file manager. [changelog]
- If the save path does not exist, fall back to its parent folder. [changelog]
- Auto save and quick save run on a background thread and do not block the UI. [changelog]
- Hold `Mod` while clicking the toolbar's copy / pin / save button: output the image with a shadow. [changelog] Pro

## 1.12 System interaction during capture

- While capture is in progress, the app's other global hotkeys do not respond. [changelog] Exact scope [to verify].
- During text input, Esc only ends text input and does not quit capture; while the save dialog is open, Esc only cancels the save. [changelog]
- The actions of Enter, left double-click inside the selection and middle click can be customized. [changelog] Defaults on macOS are in 1.2. [observed macOS 2.11.3]
- Clicking the tray icon while the capture screen is shown forces capture to end, as an escape hatch when the UI hangs. [changelog] ScreenShotX must keep a way out that does not depend on the capture window itself. [decision]
- The capture screen must sit above the system taskbar. When the target is a full-screen program (such as a running slide show) it must still get input focus. On macOS, capture must work when both the menu bar and the Dock are set to auto-hide. [changelog] The capture screen must also cover the macOS menu bar and the Dock. [decision] The reference product does this on macOS. [observed macOS 2.11.3]
- When the target is a full-screen web video, pressing Esc after capturing must not take the video out of full screen. [changelog]
- Capture can also be done with a finger on a touch screen. [changelog]

## 1.13 ScreenShotX choices on Windows

- [decision] Sizes (anchor size, magnifier cells and zoom) follow what was observed of the reference product on Windows 2.11.3, multiplied by the scale factor of the screen. The theme color is our own: on Windows it is the system's accent color (the one Windows shows on the taskbar and in its own windows), and the capture chrome (toolbar, labels, hints, magnifier) follows the system's light or dark mode and high-contrast setting, changing while the app runs when the system's does. The border of the selection is as wide as the setting `selectionBorderWidth` says, in logical units (default 2; it was fixed at 3 before the setting was honored), and `showAnchors` off leaves the handles out; the edges and corners can still be dragged.
- [decision] Key hints (1.4), shown unless `showKeyTips` is off: a panel on the screen the pointer is on, one row per hint with the keys on the left and what they do on the right. It lists the few keys that are most useful at the moment: before a region is chosen, with a region, while annotating, and while annotating a pin. `H` shows the full list for that moment instead, and the short list again; with `showKeyTips` off it shows and hides the full list. The action listed for Enter is the one set by `enterAction`. It sits in the bottom-left corner of that screen; when it would cover the size label, the toolbar or the pointer (with the magnifier, when that is up) it goes to the bottom-right, then the top-right, then the top-left corner. It is hidden while the selection or an annotation is being dragged and on the whiteboard, and it is never part of the picture.
- [decision] UI element detection (1.5): as on macOS (1.14), Tab switches between windows and elements before a region is chosen, and a short notice says which is on; `detectElements` only decides which of the two a capture starts with. In element mode the highlight is the smallest element under the pointer inside the window that was there when the screen was frozen, never larger than that window; where there is no element the window is offered, as in window mode. Element queries run apart from the capture screen with a time limit, so a slow program delays only the highlight, which follows as soon as the answer is in. A window that is not responding is not asked. Windows needs no permission for this. Quick annotation by right click is not implemented. The reference product's "conservative method" is left out on purpose: programs that make trouble can be excluded.
- [decision] Auxiliary cross lines (1.6): a horizontal and a vertical line through the pointer across all screens, to line things up by; never part of the picture. Pressing and releasing Alt on its own within 0.4 s switches them on or off; holding Alt longer, or pressing another key or a mouse button meanwhile, does not. `crossLinesOnStart` (default off) shows them when a capture starts. Not shown on the whiteboard. macOS does not have them yet.
- [decision] Named region presets (1.4, "Size and shape"): a click on the size label (while no annotation tool is selected), or `P`, opens a menu with the saved presets (name and size), "save the current size as a preset" and a submenu that removes one. Choosing a preset gives the selection that size: an existing selection keeps its top-left corner, without one the region is centred on the pointer; it is moved, and if need be shrunk, to stay on the screens. Saving asks for a name in a one-line box at the size label, suggesting `W × H`; Enter saves, Esc gives up, and a name that exists is replaced. Presets are stored in the settings (`regionPresets`, 05 section 5.5), on Windows in physical pixels. The pointer is a hand over the size label. macOS does not have presets yet.
- [decision] Space, as on macOS (1.14): held while the selection is being drawn or resized, the pointer carries the whole selection along, and on release drawing or resizing goes on from where it now is. Otherwise Space takes the highlighted window or element when there is no selection yet, and with a selection it hides and shows the toolbar.
- [decision] F5 (1.8) grabs the screen again as it is now and keeps the selection and the annotations; the capture windows are hidden for the moment of the grab. A replay ends with it: what was drawn before the replay comes back, and when nothing was, the selection and annotations of the replayed capture stay, on the new picture. When the screen cannot be frozen again, the capture goes on as it was and says so. Holding F5 repeats that at the keyboard's repeat rate, with the capture windows going away and coming back each time; a continuous refresh without that flicker is not implemented. F5 does nothing on the whiteboard and while a pin is annotated. macOS does not have F5 yet.
- [decision] Custom capture (1.1), Windows: a small window asks for the region, a delay and, unless the region is still to be chosen on the screen, whether to copy at once without the capture screen. It asks for a position and a size only when the region needs them, and remembers its answers while the app runs. A number that cannot be used is not replaced by another one: nothing is captured, and the window says which numbers are possible.
- [decision] Whiteboard (1.9), as on macOS (1.14): every screen is filled with white, the pencil is selected and the toolbar is hidden until Space is pressed. The first Esc shows a notice and a second Esc within 0.7 s leaves. Holding Esc down counts as one press, here and everywhere in a capture; so does Enter. A right click does not leave; it only finishes the shape being drawn or lets go of the one picked up. There is no border, size label, key hints, magnifier or cross lines, and the area cannot be changed. All outputs work and take the whole whiteboard. It is not a capture: no history record and no remembered region. It is opened with the `whiteboard` command (04 section 4.7). The transparent whiteboard is not implemented.
- [decision] `R` / `Shift+R`: regions that are not entirely on the current screens are skipped, stepping wraps around, and the list survives a restart. Its length is `maxHistoryAreas`.
- [decision] `V` copies the selection size as `width × height` in physical pixels (for example `301 × 201`) and the capture goes on. The reference product's text format, and whether it ends the capture, [to verify].
- [decision] The magnifier is shown for as long as Alt is held, also with a selection and while annotating; releasing Alt returns to the automatic rules. A short tap of Alt toggles the cross lines instead (below), so the two share the key: held, it is the magnifier; tapped, the lines.
- [decision] While the pointer layer is shown it is part of the picture: the output, the magnifier, color picking and mosaic all see it. If no pointer was visible when the screen was frozen, the keys do nothing.
- [decision] History replay: `,` goes to older records, `.` to newer ones, and past the newest back to the screen as it is now, with the selection and the annotations it had. The same holds for the replayed captures: during one capture, what was changed on each of them is still there on coming back to it. With nothing to go to, the keys change nothing. A record comes back as the whole frozen screen of that capture with its selection; the selection can be changed, annotations drawn and the result output again. As on macOS (1.14), a record also holds the annotations the capture was output with, in the shared format of 02 section 2.8, so a replayed record shows them where they were and they can be changed, removed and added to; and outputting a replayed capture adds a record of its own. The picture in the record is the screen without the annotations. Records made with a different arrangement of screens are skipped. Captures that show no UI (preset region plus output) are not recorded.
- [decision] Handing the picture over (1.11): copy, save, quick save, print, pin and text recognition end the capture only once the picture is made and handed over. When that fails, the capture stays open with its selection and annotations and says so. A picture whose annotations cannot be drawn is never handed over, because it would show what a mosaic was to hide. When the picture was to go to targets given with the command and one of them fails, the message offers to save it elsewhere.
- [decision] What ends a drag: letting the button go, but also a second mouse button or losing the mouse to another program. The right and the middle button do nothing else then; what was being drawn or moved stays as far as it got, and a drag of the selection is taken back. Esc, and another program taking the mouse, take back every drag. A click on the selection or on its edge without moving changes nothing.
- [decision] Keys held down (1.4): the arrow keys and W A S D move by 1 pixel, by 2 after 10 repeats, by 4 after 20 and by 8 after 40.
- [decision] Screens that change during a capture: a message of the system about the screens does nothing when they are the same as before. When they did change, the capture ends, and if something was drawn a message offers to save the picture.
- [decision] A dialog (save, print, color, font) belongs to the capture it was opened from. When that capture ends, the dialog closes with it and its answer is not used; no other capture starts while it is open.
- [decision] The on-disk format of the capture history and of the region list is each platform's own; they are not exchanged between platforms.
- [decision] Text recognition (1.10), as on macOS (1.14): the toolbar has a button for it, and `ocr` is an output target (04 section 4.7). The capture ends at once; the text in the picture is recognized in the background by the recognizer that is part of Windows, on the device, and copied as plain text, one line of text per line, with the spaces taken out that the recognizer puts between Chinese, Japanese and Korean characters. A message near the pointer says that recognition is running, then how many characters were copied; when no text is found it says so and the clipboard is left alone. The recognizer uses the languages of the user's profile, or else any recognition language that is installed; when Windows has none installed, the message says so. The picture is read enlarged one and a half times, which reads small screen text better, and a large one in parts; a line of text that lies across two parts is read whole, and once. A picture wider than the recognizer takes is made to fit. After a minute reading is given up. When a strip cannot be read the text of the others is copied and the message says that part of it is missing. When another recognition is started before one has ended, only the newer one counts. When `ocr` and `clipboard` are both asked for, the text replaces the picture on the clipboard. QR codes in the picture are read too, also when Windows has no recognition language: what they say follows the recognized text, one code per line from top to bottom, except what is in the text already. A code that names an encoding nobody knows is left out; one that names none, or claims UTF-8 or ASCII and is not, is taken for UTF-8, or else for what its bytes look like. When a code is all there is, the message says that a QR code's content was copied. The content is only copied; an address in it is never opened. Other kinds of codes (barcodes, Micro QR, Data Matrix) are not read on Windows: macOS only.
- [decision] Printing: `Mod+P` during a capture, and the output target `print`, open the system's print dialog. Cancelling it returns to the capture, like the save dialog (with the output target, the other targets still get the picture). The picture goes on one page at its natural size (96 logical units to the inch, so a capture from a 200 % screen prints as large as it looked), made smaller when the printable area cannot hold it, never larger, in the middle of the page. Printing counts as a successful capture. There is no toolbar button for it.
- [decision] Wheel before a region is chosen (1.5): up goes from the element under the pointer to the element that contains it, and on up to the window; down goes back towards the smallest element. Elements that cover exactly what their parent covers are skipped. What the wheel chose stays highlighted until the pointer leaves it. With only windows being offered, the first notch switches element detection on (as Tab does). macOS does not have this yet.
- [decision] Programs left out of detection (1.5): windows of the programs listed in the setting `detectExcludeProcesses` are never offered as a region; what is behind them is. The list holds file names such as `app.exe`, compared without regard to case, the `.exe` optional. Annotating an element with a right click (1.5) is not implemented.
- [decision] Size and shape (1.4): the menu behind the size label and `P` also has "type a size", which opens a one-line box for `width × height` in physical pixels (`×`, `x`, `*`, a comma or a space between the two numbers; Enter applies, Esc gives up, anything else is turned down with a notice), applied like a preset; and a submenu with fixed proportions: free, 1 : 1, 4 : 3, 3 : 2, 16 : 9, 3 : 4, 9 : 16 and "keep the current proportions". With proportions fixed, an existing selection is reshaped at once from its top-left corner, and drawing and resizing keep them (dragging an edge, or moving it with the arrow keys, moves the other side along); moving the selection, presets and detected windows are not affected. The choice lasts for that capture. Independently, Shift held while a new selection is drawn makes it a square.
- [decision] Whiteboard (1.9): the command takes `--color RRGGBB` for a fill color other than white and `--screen` to cover only the screen the pointer is on, leaving the other screens usable. A transparent whiteboard over the live screen is not implemented.
- [decision] Color formats (1.6): Shift goes through the formats listed in the setting `colorFormats`, in that order, starting with the first; `C` copies what is shown. Known formats: `rgb` (`51, 102, 153`), `hex` (`#336699`, following `uppercaseHex` and `omitHexHash`), `hsv`, `hsl` and `hsi` (`hsl(210, 50, 40)`: the hue in whole degrees, the other two from 0 to 100). Unknown names are skipped; with none left, RGB is shown. The reference product's exact text for the last three [to verify].
- [decision] Leaving (1.3): with the setting `confirmOnEscape` on, Esc in a capture that has annotations only shows a notice, and a second Esc within 0.7 s leaves; without annotations one Esc is enough. The whiteboard always asks twice.
- [decision] Pointer shapes, as on macOS (1.14) where Windows has the shape: a cross for choosing and drawing, resize arrows over edges and corners, an I-beam with the text tool inside the selection, an arrow over the toolbar, a hand over the size label. Inside the selection without a tool, and over an annotation that a press would pick up, Windows shows the four-way move arrow where macOS shows a hand.
## 1.14 ScreenShotX choices on macOS

Each of these is a [decision] and describes the macOS app. Where it differs from 1.13 the difference is deliberate for now and named here; the two lists should be brought together as both apps settle.

Pointer shape on the capture screen:

- A crosshair while a drag would choose a region or draw an annotation.
- The ordinary arrow inside a chosen region (a drag there moves it), over the toolbar, and outside the region while annotating.
- Resize arrows on the eight handles, a closed hand while the region is being moved, an I-beam inside the region with the text tool.

Capture history (1.8):

- As in 1.13, with two differences on macOS: a record also holds the annotations (in the macOS app's own format, since history is not exchanged between platforms), so a replayed record shows them and they can be changed; and outputting a replayed capture adds a record of its own.
- A record made with a different display arrangement (number, position, size or scale of displays) is skipped during replay.
- Layout on disk: one folder per record named with an eight-digit sequence number, containing `record.json` (version, date, displays with frame, scale and image file name, region, annotation document) and one PNG per display. A record is written under a temporary name and renamed when complete. Setting the maximum number of records to 0 turns history off.
- "Clear capture history" deletes the records and the remembered regions.

Captured pointer (1.7): the pointer is never part of the frozen frame. Its image and position are recorded when the screen freezes and drawn as a layer when shown, so `` ` `` can switch it on and off during the capture; when shown it is part of the output.

UI element detection (1.5): Tab switches between windows and elements before a region is chosen. Without the Accessibility permission on macOS, Tab ends the capture and explains the permission. Element queries have a timeout and never block the capture screen. Stepping between parent and child elements with the wheel, and quick annotation of an element by right click, are not implemented.

Whiteboard (1.9): every display is filled with white; the pencil is selected and the toolbar hidden until Space is pressed. The first Esc shows a hint and a second Esc within 0.7 s leaves. Right click does not leave. The whiteboard needs no screen recording permission and does not enter capture history.

Text recognition (1.10): available as an output target and as a toolbar button. It recognizes text and the payload of QR codes and barcodes in the region, on the device, and copies the result as text; when nothing is found the clipboard is left alone and a short message says so.

Other keys:

- `V` copies the region size as `W × H` in points and stays in capture.
- Space held during a drag moves the region; otherwise, with a region, Space hides and shows the toolbar.
- `T`, `B`, `E` select text, pencil and eraser once a region exists.
- Shift + click on the save button is a quick save.

Not implemented: confirmation on Esc, named preset areas, auxiliary cross lines, swapping WASD and the arrow keys, modifier-drag capture, F5 refresh, customizing the actions of Enter / double-click / middle click.

## 1.15 Scrolling capture

[decision] ScreenShotX's own feature. Implemented on Windows; the behavior is meant for both platforms, macOS does not have it yet.

A scrolling capture makes one tall picture out of content that is longer than the screen: the user chooses a region, scrolls what is in it, and the parts that come into view are joined. Vertical scrolling downwards only.

Starting:

- The toolbar button "Scrolling capture" (beside text recognition) or `L`, once a region exists.
- The command `capture --scroll` (04 section 4.7), the global hotkey `scrollCapture` (unset by default) and the tray menu: the capture screen opens as usual, and the scrolling capture starts as soon as a region is chosen.
- A region chosen by key instead of by dragging or clicking (`R`, `Mod+A`, a preset) can still be adjusted; Enter or a double-click then starts the scrolling capture. With a preset region on the command line (`capture --scroll --area …`) it starts at once, without the frozen screen.
- The region must be at least 64 pixels wide and high. A smaller one is refused with a message, since movement cannot be recognized in it.
- Annotations cannot be carried over, because the picture is not finished yet. With annotations in the capture the button does nothing except say so. Not available on the whiteboard and while a pin is annotated.

While it runs:

- The frozen picture goes away and the live screen is back. A thin frame in the theme color marks the region from the outside. The program under the region keeps the keyboard and the mouse, so it can be scrolled any way it allows: wheel, keys, scroll bar, touch.
- A small panel beside the region shows the end of the picture made so far, its size, a line that says what to do, and the buttons: scroll automatically, cancel, pin, save, copy. It goes to the right of the region, else to the left, else inside the region at the right. It can be dragged elsewhere by any part that is not a button. Neither the frame, the panel nor the mouse pointer is ever part of the picture, wherever they are.
- The region is looked at about fifteen times a second. When its content has moved, what is new is added to the picture. Scrolling back up changes nothing and loses nothing; going down again continues where the picture ends.
- When the content moved further than the region is tall between two looks, or changed altogether, the two do not fit together any more. Nothing is added then, the frame turns orange and the panel asks to scroll back up a little; as soon as the end of the picture is in view again the capture goes on. A gap or a wrong joint must never get into the picture unnoticed.
- Bars that stay in place while the rest scrolls (a page header, a footer, a floating button) appear once, where they are at the start and at the end, and not again at every joint. A column that stays in place beside the scrolling content (a navigation pane) cannot be told from content and repeats; the user can leave it out of the region.
- Scroll automatically: turns the wheel over the region, one step at a time, each when the last one has come to rest. It stops by itself at the end of the content (when not even the first steps moved anything, the panel says so instead: the program may not take the wheel), when the pointer is moved out of the region, when the button or `Esc` is pressed, and when steps cannot be joined even after making them smaller. When the pointer is outside the region it is first moved to its middle.
- The picture stops growing at 60 000 rows or 100 million pixels, whichever comes first; the panel says so.
- A wallpaper that stays in place behind the content (a chat) is no obstacle: the content is joined, each part with the piece of wallpaper it was seen on.
- Content whose parts look alike (the entries of a list, the lines of a log) is joined by what tells them apart, if that is only the time in front of each line. The highlight that a program shows under the pointer does not disturb that; it stays in the picture where it was last seen. A picture that loads while the page is being scrolled is no obstacle either; what is in the end is how it looked when it was last near the middle of the region.
- A moment in which the program shows nothing yet (a blank region) never replaces what is in the picture. A page that darkens at once behind a message does not either; the panel then asks to scroll back until the message is closed.
- Some programs scroll a little past the end of their content and spring back. The blank strip that shows meanwhile is not left at the end of the picture. Only a strip in the one color of the background is taken for that, so a colored band or stripes at the end of a page stay.

Ending:

- `Enter` does what Enter does in a capture (`enterAction`; with `none` it copies). The buttons copy, save (Shift + click: quick save) and pin. When the capture was started with output targets, Enter and the copy button deliver to these instead.
- `Esc` or the cancel button leaves without a picture. When something was already added to the first view, the first `Esc` only says so and a second one within 2 seconds leaves; the cancel button leaves at once.
- `Enter` and `Esc` work as global keys for as long as the scrolling capture runs, because the program being scrolled has the keyboard. If another program holds one of them, the buttons still work.
- Cancelling the save or print dialog returns to the scrolling capture. So does a failure to copy (another program is holding the clipboard, memory is short) and a file that cannot be written: a message says so and the picture is still there for another try. If saving, printing or pinning fails only after that, a click on the message saves the picture elsewhere.
- Another program coming to the front does not end it, whatever `cancelOnDeactivate` says for a capture: it is meant to have one there. A click on the tray icon ends it without a picture, as for any capture; so does a change of the screens. Other commands and global hotkeys do nothing meanwhile.
- It counts as a successful capture: automatic saving applies and the region is remembered for `R`. It leaves no record in the capture history, whose records are frozen screens.
- When nothing was scrolled the result is simply the region.
- A pin has no side longer than 32 000 pixels on the screen, on Windows: a longer picture is pinned at the zoom at which it fits that, and no pin can be zoomed beyond it. Copying and saving give the whole picture in full size.

# 04 Hotkeys, commands and tray

## 4.1 Design principle

Every feature is first defined as a **command**. Global hotkeys, tray actions, hot corners and the command line are four entry points that call the same set of commands. That way "bind a hotkey to any feature" needs no extra implementation. [decision] (this is how the reference product's Pro edition does it)

## 4.2 Global hotkeys

| Command | Default | Source |
|---|---|---|
| Capture | F1 | [docs] [observed macOS 2.11.3] |
| Capture and copy | `Mod+F1`: Windows Ctrl+F1, macOS ⌘F1 | [changelog] [observed macOS 2.11.3] |
| Custom capture | macOS ⇧F1; Windows [to verify] | [observed macOS 2.11.3] |
| Pin | F3 | [docs] [observed macOS 2.11.3] |
| Hide / show all pins | Shift+F3 | [docs] [observed macOS 2.11.3] |
| Switch to another pin group | macOS ⌘F3; Windows [to verify] | [changelog] [observed macOS 2.11.3] |
| Toggle mouse click-through | Unset | [docs] [observed macOS 2.11.3] |
| Scrolling capture | Unset (Windows; not on macOS yet) | [decision] |

On macOS these seven rows are the complete list on the Control / Global Hotkeys page of the free edition. Each row is a "press shortcut" field with a status icon beside it. [observed macOS 2.11.3]

Rules:

- By default these "simple keys" are not allowed as global hotkeys unless a switch is turned on explicitly: single letters, digits, punctuation, arrow keys, Esc, Enter and other common keys, and Shift + letter / digit / punctuation. Shift + arrow key, Shift + Esc and similar are not restricted. [docs]
- On Windows many combinations with the Win key are taken by the system; PrintScreen may be taken by OneDrive or the built-in screenshot tool, and the user should be guided to turn those off. [docs]
- "Double-press a key" is supported as a trigger; the double-press interval defaults to 400 ms and can be changed. [docs]
- Registration fails when it conflicts with the system or another program, and the reason for the failure must be shown clearly. [docs] [changelog]
- [decision] Windows: two commands cannot have the same hotkey. The command that comes first in the list keeps the key; the preferences window says so beside the other one, and a notification names both.
- Settings UI: the hotkey field being recorded has a highlighted border; Backspace clears that hotkey. [changelog]
- On Windows PrintScreen can be set as a hotkey. [changelog]
- Built-in keys respond to physical key positions, so WASD, `Mod+C` and others still work under non-English keyboard layouts (such as French AZERTY). [changelog]
- Preferences has a "built-in shortcut list" window with a copy button. [changelog] On macOS it opens from the "Key Bindings" button on the Control / In-App Shortcuts page. That page also has a row for "Send to printer" (⌘P), which cannot be edited in the free edition. [observed macOS 2.11.3]
- The tray menu has "Disable hotkeys". [changelog] [observed macOS 2.11.3]
- Pro: each hotkey can have an "ignored programs list"; it does not fire when the foreground program matches, with fuzzy path matching. Global hotkeys can be disabled / enabled as a whole.

Platform notes:

- macOS: F1–F12 are media keys by default; whether Fn is needed depends on system settings. [observed] (the user on this machine changed capture to ⇧⌘A)
- Windows: a hotkey containing Alt closes any open menu, so capturing a menu needs a key without Alt or a delayed capture. When the app is not elevated and the foreground window is elevated, hotkeys do not respond. [docs]

## 4.3 Built-in keys

`Mod` is ⌘ on macOS and Ctrl on Windows.

### Capture only

| Key | Command |
|---|---|
| Tab | Toggle detect windows / detect UI elements |
| `` ` `` or `!` | Show / hide the captured mouse pointer |
| `Mod+A` | Set the selection to full screen (macOS key tips: active screen or full screen [observed macOS 2.11.3]) |
| R | Set the selection to the area of the last successful capture (`Shift+R` steps the other way) |
| `,` / `.` | Previous / next capture history record |
| F5 | Refresh the capture (Pro) |
| `Mod` + arrow key | Grow that edge by 1 pixel |
| Shift + arrow key | Shrink that edge by 1 pixel |
| `Mod+T` | Pin to screen (and quit capture [observed macOS 2.11.3]) |
| L | Scrolling capture of the selection (01 section 1.15; Windows) [decision] |
| H | Show / hide the list of all keys (Windows) [decision] |
| Enter | Copy and quit |
| Esc | Abort |
| Right click | Choose the selection again / abort (full state table in 01, 1.3) |

### Pin only

| Key | Command |
|---|---|
| 1 / 2 | Rotate 90° clockwise / counterclockwise |
| 3 / 4 | Flip horizontally / vertically |
| 5 / 6 | Grayscale / invert (Pro) |
| Esc | Hide the annotation toolbar, or close the pin |
| Shift+Esc | Destroy the pin |
| `Mod+W` | Close the pin |
| `Mod+A` | Select all visible pins (Pro) |
| `Mod+Shift+C` | Copy the plain text (when the pin was made from text); on macOS also Shift + right click [observed macOS 2.11.3] |
| `Mod+V` | Replace the pin with the clipboard content |
| `Mod+Shift+P` (macOS `⌘,`) | Open preferences |

### Common

| Key | Command |
|---|---|
| Alt | Show the magnifier |
| Shift | Switch color format while the magnifier is visible |
| C | Copy the color value while the magnifier is visible |
| W A S D | Move the mouse pointer by 1 pixel |
| Arrow keys | Outside the editing state, move the selection or pin by 1 pixel |
| Space | Show / hide the annotation toolbar |
| `Mod+Z` | Undo |
| Windows `Ctrl+Y`; macOS `⌘⇧Z` | Redo |
| Windows `Ctrl+Shift+Z`; macOS [to verify] | Clear all annotations (cannot be undone) |
| `Mod+C` (Windows also Ctrl+Insert) | Copy image |
| `Mod+Alt+C` | Copy image as a file (Pro) |
| V | During capture, copy the selection size as text |
| Alt+C | In the editing state, pick a color from the screen as the pen color |
| T / B / E | Text / pencil / eraser |
| `Mod+1` `2` `3` | Switch annotation shape |
| Tab | While annotating, toggle between the two shapes under the same button |
| `Mod+S` | Save to file |
| `Mod+Shift+S` | Quick save |
| `Mod+P` | Print |
| Right click | Finish editing the current annotation |
| Wheel / `1` `2` / `[` `]` | In the editing state, adjust stroke size |

The same key means different things in different states. Implement it as a layered lookup "current state → key table", not as one flat table:

- `1` `2`: rotate on a pin that is not in annotation; stroke size once annotation is entered.
- Tab: before the selection is set, toggles window / element detection; while annotating, toggles the shape.
- Space: confirms the area while auto-highlighting; moves the selection while dragging it; otherwise shows / hides the toolbar.
- Alt: a single press toggles auxiliary lines, and it is also the key that shows the magnifier. How the two coexist [to verify].
- [decision] Windows: Alt held shows the magnifier; Alt pressed and released on its own within 0.4 s toggles the auxiliary lines (01 section 1.13). `P` opens the region presets, `E` selects the eraser, F5 refreshes, Delete removes the annotation picked up, and the arrow keys move it instead of the selection.
- [decision] Windows: `Mod+P` prints the selection; the wheel before a region is chosen steps between an element and its parents; Shift held while drawing a selection makes it square; with Ctrl held a press picks up any annotation; Shift + wheel resizes the annotation picked up; `Alt+C` gives the selected tool the color under the pointer; Shift + click on the save button is a quick save (01 section 1.13, 02 section 2.7).

## 4.4 Command-line interface

The app runs as a single instance. A second launch hands its parameters to the running instance to execute, and then the new process exits. [observed] (in the log, the second instance's parameters were forwarded)

General rule: except for the one startup parameter "config file path", all commands only work while the app is already running. [docs]

The reference product's free edition opens only the basic commands; Pro opens all of them. In the tables below, color picking, barcodes, whiteboard color, transparent whiteboard, calling external programs, hotkey and hot corner switches, clearing history, opening preferences, quit, combined output, silent mode, shadow and so on are Pro. Active-window capture is also listed as Pro in the feature comparison table. [docs]

ScreenShotX defines its own command names. The tables list, by meaning, the capabilities that must be covered.

### Capture

| Capability | Parameter meaning |
|---|---|
| Start capture | No parameters |
| Preset selection | Given rectangle; given size (aspect ratio can be locked); full screen; last area; active window; screen under the pointer |
| Custom capture dialog | — |
| Delay | Seconds, may be fractional |
| Shadow | With / without (Pro) |
| Output target | Pin; clipboard; copy after text recognition (Pro); given file (variables supported); quick save; save dialog; print; do not trigger auto save (Pro); silent, no notification (Pro); only mark as successful; run an external command after success |
| Combined output | Several targets at once, fixed execution order (Pro) |
| Wait for annotation | When an output target is given, output happens as soon as the selection is set by default; with this option, output waits until the user finishes annotating and clicks copy. The changelog marks it as Pro, the command-line docs do not; its tier [to verify] |

A command that gives both a preset selection and an output target can complete silently without any UI, for example "capture full screen and copy".

### Pin

| Capability | Parameter meaning |
|---|---|
| Pin the clipboard content | No parameters |
| Pin given plain text / HTML | The text content |
| Pin image files | One or more files; a folder can be given first, then relative paths |
| Given position | Screen coordinates of the pin's top-left corner |

### Other

Show / hide / toggle all pins; create a group, switch group, switch to the previous group, show the group list, clear the current group, open the group manager; turn click-through off for all, toggle click-through; pop up the tray menu at the pointer; whiteboard (color can be given, current screen only), transparent whiteboard; call an external program; color picking; recognize barcodes on the screen or in an image; enable / disable / toggle global hotkeys and hot corners; clear capture history; open preferences; open help; quit.

Startup parameter: config file path (the only parameter that means anything when the app is not running).

Blocking option: any command can take a "wait" parameter, so the calling process waits until the UI for that command ends (or a given number of seconds) before exiting, which makes scripting easy.

## 4.5 Tray icon

- On macOS it is a menu-bar status item, and the app does not show in the Dock. [observed]
- The tooltip shows: version and edition, the current capture and pin hotkeys, and the pin count and name of the current group (as "Images: N [group name]"). [observed] [observed macOS 2.11.3]
- Left click: capture. Middle click: pin. Right click: menu. All three can be customized (Pro). [docs] Left click and right click confirmed on macOS. [observed macOS 2.11.3]
- The tray icon can be hidden; after hiding it, open preferences from any pin with the hotkey. [docs]
- Known menu items: capture, pin, show / hide all pins, pin group list (click to switch, right click to close or rename), restore off-screen pins, disable hotkeys, preferences, help, restart, quit. [changelog]
- Menu on macOS, free edition, in order: [observed macOS 2.11.3]
  1. Capture
  2. Capture and copy
  3. Custom capture
  4. Pin (from clipboard)
  5. Hide/show all pins
  6. Switch to another pin group
  7. Clear capture history
  8. — separator —
  9. Disable hotkeys
  10. — separator —
  11. Images ▸ (list of groups with a check mark on the current one, separator, "Create new group…")
  12. — separator —
  13. Preferences…
  14. Help
  15. Check for updates…
  16. Unlock PRO…
  17. — separator —
  18. Quit

  Items 2, 3, 6, 7 and 9 belong to the "enhanced tray menu" option, which is on by default. "Restore off-screen pins" and "restart" from the changelog were not in this menu.
- Advanced menu: holding Alt (macOS) or Shift (Windows) while opening the menu shows more items. [changelog] On macOS, holding Option showed the same list in the free edition. [observed macOS 2.11.3]
- The icon can be colored or monochrome, and updates automatically with the system light / dark mode and scale factor. [changelog] On macOS the tray icon setting offers Auto / default / custom color. [observed macOS 2.11.3]
- [decision] Windows: the menu is, in order: Capture, Capture and copy, Scrolling capture, Custom capture…, Pin, Hide / show all pins, the "Pin groups" submenu, Restore off-screen pins (only while there are any), Clear capture history, separator, Disable hotkeys, separator, Preferences…, Help, Check for updates…, separator, Quit. Each of the first six shows its global hotkey when one is registered. When a check has found a newer release, "Install version N…" sits above "Check for updates…" ("Download version N…" when this copy cannot install it in place, see 06 §6.7); it asks before anything is downloaded. There is no switch for a shorter menu. "Help" opens the project's page in the browser.
- [decision] Windows: a tray notification can be clicked. After a quick save the click shows the saved file in its folder; after the daily update check found a newer release it asks whether to install it (06 §6.7); after a capture could not be saved, copied or printed it offers another place for it. Notifications are shown one after the other, each until it has gone, so that a click always does what the notification on the screen says. While there is no taskbar to show the icon on (Explorer is starting, for example) they wait, and the icon is added as soon as there is one.
- On macOS the icon is not visible when the menu bar is hidden (full-screen apps, auto-hidden menu bar), so every feature must still be reachable by hotkey. [observed] (the status item could not be reached under a full-screen app)

## 4.6 Hot corners (Pro)

When the mouse rests in one of the four screen corners, run the bound command; each corner is configured separately. Typical use: rest in a corner to show / hide all pins. Can be enabled / disabled as a whole.

## 4.7 ScreenShotX command names

[decision] The command line is the same on both platforms. The names below are implemented on macOS; a command that a platform has not implemented yet must fail with a clear message and a non-zero exit code, not be silently ignored.

```
screenshotx <command> [options]

capture                         Start a capture
  --area X Y W H                Preset region
  --size W H                    Fixed size centered on the pointer
  --full                        All displays
  --screen                      The display under the pointer
  --last                        Region of the last successful capture
  --window                      The front window of the active application
  --scroll                      Once a region is chosen, join what scrolls through it (Windows)
  --delay SECONDS               Wait before freezing the screen (0–3600, may be fractional)
  -o, --output TARGETS          clipboard | pin | quick-save | file-dialog | file:PATH
                                | ocr | print. Several targets joined with ';'
custom-capture                  Ask for a region and a delay, then capture
whiteboard                      A blank screen to draw on
pin                             Pin the clipboard content
  --text TEXT                   Pin this text instead
  --file PATH [PATH...]         Pin these image files instead
  --pos X Y                     Top-left corner of the pin
show-pins | hide-pins | toggle-pins
restore-pins                    Move pins that are off every display back into view
click-through                   Toggle click-through on the pin under the pointer,
                                or turn it off on all pins when there is none
group new NAME                  Create a group and switch to it
group switch NAME | group next | group previous
group close NAME                Close a group and destroy its pins
group rename OLD NEW
clear-group                     Destroy every pin in the current group
clear-history                   Delete the capture history
enable-hotkeys | disable-hotkeys | toggle-hotkeys
preferences                     Open the settings
check-updates                   Look for a newer release
quit
--help, --version
```

Rules:

- At most one region option per capture. Giving two is an error.
- Coordinates and sizes are in the platform's logical units (points on macOS), with the origin at the top-left corner of the primary display and y growing downward. Displays to the left of or above the primary one have negative coordinates.
- Output targets run in this order whatever order they are written in: `file:`, `file-dialog`, `print`, `quick-save`, `clipboard`, `ocr`, `pin`. A target named twice runs once. `ocr` comes after `clipboard`, so with both the recognized text is what stays on the clipboard.
- A capture with a preset region and at least one output target completes without showing any UI.
- [decision] `--scroll` starts a scrolling capture (01 section 1.15) as soon as there is a region: at once with a preset region, else when the user has chosen one. It always shows its frame and panel, also with a preset region and output targets; the targets are delivered when the user finishes. Windows only so far; macOS refuses it as an unknown option.
- `--text` always pins the text as text, even when it looks like a color value. Color detection applies to clipboard content only.
- Exit codes: 0 when the command was accepted, 2 for a usage error. When the app is not running, the invocation starts it and then performs the command; `quit` with nothing running exits 0.
- [decision] Windows measures in physical pixels of the virtual screen instead of logical units: with screens at different scale factors there is no single logical coordinate space. Whole numbers only.
- [decision] `click-through`: with a pin under the pointer, toggle click-through on that pin; otherwise turn click-through off on every pin. Implemented on both. macOS also accepts `click-through off`, which turns it off on every pin whatever is under the pointer.
- [decision] `capture --window` presets the region to the active window (both platforms). Windows: `--config PATH` before the command, on the invocation that starts the app, names the config file to use; the pins, history and other data live next to it.
- [decision] Only a preset region: the capture screen opens with that region selected. Only output targets: the capture screen opens and the output runs as soon as a selection is confirmed.
- [decision] Windows: a command given on a command line, or with a delay, is never dropped, except one that is still waiting for its delay when the app exits. When a capture is open at that moment it is performed as soon as that capture has closed; `quit` ends the capture, performs what was asked for before it, and exits. An instance that is on its way out takes no more commands: the invocation waits until it has gone, starts the app anew and performs its command there, so `quit` followed at once by another command works. An invocation without a command does the same, so the app runs afterwards in any case.
- [decision] Windows: exit code 1 when an instance is running but the command could not be handed to it (it does not answer, for example). `--config` given while an instance is already running is ignored, with a note on the console.
- [decision] Relative paths in `file:PATH` and `--file` are taken from the caller's working directory, not the running app's.
- [decision] `restore-pins` and the `group` commands work on both platforms. `group new` with a name that is empty or taken, and `group switch`, `close` or `rename` with a name that does not exist (or `close` of the last group), change nothing; Windows writes the reason to the log and the exit code stays 0, since the command was delivered. `group close` from the command line does not ask. `clear-group` destroys the pins of the current group only, closed ones included.
- [decision] Windows: the `switchGroup` hotkey (`Mod+F3`) does what `group next` does; with a single group it only shows a hint.
- [decision] Windows: `group previous` switches to the group that was current before the last switch; it takes no further words (03, 3.9). Not implemented on macOS.
- [decision] Windows: an instance that runs as administrator takes commands only from callers that are elevated too; from an ordinary process the invocation exits with code 1 and a message. Otherwise any program could have an administrator's process write files where it may not itself.
- [decision] `custom-capture` opens a small dialog (one at most; asking again brings it to the front) and, when it is confirmed, runs a `capture` with what was entered: the kind of region (position and size, a size at the pointer, the display under the pointer, all displays, the active window, or "choose on screen"; Windows also offers the region of the last capture), the numbers that kind needs, a delay in seconds, and "copy at once", which adds the clipboard as output target so that no capture screen is shown. Position and size start with the region of the last successful capture. The dialog steps aside before the screen is frozen and gives the focus back to the window that had it, so "the active window" is the one the user was working in. A value that cannot be used is pointed out and the dialog stays open. Windows: the numbers are whole physical pixels, as on the command line; the delay accepts `.` or `,` as decimal mark.
- Every command in the list is implemented on both platforms, the output targets `ocr` and `print` included. [decision] Windows: `whiteboard` takes `--color RRGGBB` and `--screen` (01 section 1.13).
- Not implemented yet on either platform: run an external command, wait for annotation, "only mark as successful", color picking as a command, barcodes from an image file, a blocking option, popping up the tray menu.

Hotkey actions and their setting keys: `capture` (F1), `captureAndCopy` (`Mod+F1`), `customCapture` (Shift+F1), `pin` (F3), `togglePins` (Shift+F3), `switchGroup` (`Mod+F3`), `toggleClickThrough` (unset). [decision] Both platforms register all of them. [decision] Windows also has `scrollCapture` (unset).

Hot corners: the setting `hotCorners` maps `topLeft`, `topRight`, `bottomLeft` and `bottomRight` to a command line as written above without the program name, for example `"topLeft": "toggle-pins"`. The command runs when the pointer has rested in the corner for about half a second with no mouse button down, once per visit. `hotCornersEnabled` turns all of them off. [decision] Implemented on both platforms. Windows: corners do not fire while a capture is open, and the visit that opened a capture is used up, so the command does not run again when the capture ends with the pointer still in the corner. [decision]

- Every display has four corners, also where two displays meet. The pointer is in a corner when it is within 2 units of both edges (points on macOS, physical pixels on Windows).
- A corner whose text is empty does nothing. A text that is not a valid command line is noted in the log and the corner does nothing.
- [decision] Windows: a corner never fires while a capture is open. A visit during which a mouse button was down at any moment does not fire at all, also after the button is released: that is a drag that ends in the corner (a window being snapped, for example). The pointer has to leave and come back.
- [decision] Windows: the words of the text are separated by spaces, and double quotes keep a text with spaces together (`pin --text "two words"`). Relative paths start from the user's home folder. `--help`, `--version` and `--config` are not commands a corner can run. A corner text that cannot be used is reported with a notification when the settings are loaded. The preferences window offers the usual commands in a list; a text written into the settings file by hand is one more entry of that list.

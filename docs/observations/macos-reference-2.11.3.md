# Observation log: reference product 2.11.3 (free edition) on macOS

Recorded 2026-12-03 on macOS 27.3, Apple silicon, built-in display 1470×956 pt at 2x.
Method: ordinary use of the running application, reading its windows through the
system accessibility API, passive screen captures, and its own log and settings
files in the user's home directory. No analysis of its executable.

Everything here is a description in our own words. Option names are paraphrased
except where the exact wording matters for understanding the behaviour.

## 1. Application shell

- Menu-bar status item only; no Dock icon.
- Status item tooltip: version and edition, the capture and pin hotkeys, and
  "Images: N [group name]".
- Left click on the status item starts a capture. Right click opens the menu.
- Single instance. A second launch forwards its arguments to the running one.
- Startup log shows: settings import, history clean-up of unreferenced files,
  pin restore, silent update check.

### Status item menu (in order)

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
11. Images ▸ (list of groups with a check mark on the current one, separator,
    "Create new group…")
12. — separator —
13. Preferences…
14. Help
15. Check for updates…
16. Unlock PRO…
17. — separator —
18. Quit

Items 2, 3, 6, 7, 9 belong to the "enhanced tray menu", which is on by default.
Holding Option while opening the menu showed the same list in this edition.

## 2. Preferences

Window title carries the edition. Eight top-level pages: General, Interface,
Snip, Paste, Output, Control, Update, About. Several pages have sub-pages. Every
page has a "Restore Defaults" button that resets that page only. Most options
have hover help.

### General

| Option | Default | Notes |
|---|---|---|
| Language | system | 24 languages listed |
| Run on system startup | off | |
| Auto backup | on | Backs up the capture state and the pins so they can be recovered at next launch |
| Enhanced tray menu | on | Adds more commands to the status menu |
| Log level | Normal | Off / Trace / Debug / Normal; button opens the log file |
| Configuration storage | `~/.snipaste/config.ini` | Buttons: open containing folder, open file in text editor, change location |

### Interface / General

| Option | Default |
|---|---|
| Interface font | system font, 13 |
| Theme colour | (colour picker) |
| Tray icon | Auto / default / custom colour |

### Interface / Magnifier

| Option | Default | Notes |
|---|---|---|
| Colour value formats | RGB | A list with add / remove buttons; more formats can be added |
| No '#' | off | |
| HEX in uppercase | off | |
| Colour space | sRGB | Native / P3 / sRGB / Generic RGB / Adobe RGB |
| Show usage tips | on | |

### Snip / Display

| Option | Default |
|---|---|
| Selection border width | 2 px |
| Mask colour | (colour picker) |
| Show anchors | on |
| Anchor border colour | (colour picker) |
| Magnifier shows mask | on |
| Magnifier shows selection border | on |
| Magnifier shows anchors | off |
| Show full-screen cross lines on start | off |
| Never show auxiliary lines | off |
| Show key binding tips | on |

### Snip / Behavior

| Option | Default | Notes |
|---|---|---|
| Auto detect windows | on | |
| Hide 1×1 | on | Hides the 1×1 region indicator before a region is chosen |
| Auto detect UI elements | off | Tab toggles it temporarily during capture |
| Capture the cursor | off | `` ` `` or `!` toggles the captured cursor during capture |
| Disable cursor capture completely | off | Faster entry into capture |
| Max number of history areas | 8 | Range 1–100 |
| Loop through history areas | off | |
| Max number of history records | 20 | Stored under the history folder |
| Sound effect file | bundled sound | Can pick another `.wav` |
| Play sound on copy to clipboard | off | |
| Play sound on quick save | off | |

### Snip / Keys

| Option | Default |
|---|---|
| Disable mouse scrolling | off |
| Ask for confirmation when Esc is pressed | off |
| Ignore simulated "copy" commands from other programs | on |
| Double-click action | Copy to clipboard, then quit capture |
| Middle-click action | Pin to screen, then quit capture |
| Enter key action | Copy to clipboard, then quit capture |

Each of the three actions is a choice of action plus a separate "then quit
capture" checkbox, so an action can also be performed while staying in capture.

### Paste / Display

| Option | Default | Range |
|---|---|---|
| Window shadow | on | Also per pin, in its context menu |
| Default opacity | 100 % | 10–100 |
| Fast thumbnail size | 50 × 50 | 1–500 each |
| Max window size | 12000 | 100–100000 |

### Paste / Behavior

| Option | Default | Notes |
|---|---|---|
| Use capture position | on | A pin made from a capture appears where it was captured; otherwise at the centre of the primary screen |
| Zoom at mouse position | on | Otherwise zooms towards the top-left corner |
| Smooth scaling | on | Also per pin |
| Pin on all virtual desktops | on | |
| Reset on thumbnail | on | |
| Translucent when flashing | on | |
| Flash after switching to another group | on | |
| Hide all pins if you pin while any pin is flashing | off | |
| Preserve the original window for drag-and-drop | off | Otherwise the original is hidden |
| Confirm on closing multiple pins | on | |
| Confirm on destroying multiple pins | on | |
| New pin: flash border | on | |
| New pin: activate (take keyboard focus) | on | |
| Max recoverable closed pins | 1 | When the limit is reached the oldest closed pin is destroyed |

### Paste / Conversion

| Option | Default | Notes |
|---|---|---|
| Text to image | on | |
| Always ignore HTML formats | off | |
| Never pin file paths | **on** | Hover help: with it off, copying an image file pins the image first and the path on the second pin; copying a non-image file pins the path |
| Page margin | 10 px | |
| Max width | 600 px | |
| Font | system font, 13 | |
| Background and text colours | (colour pickers) | With a live preview |

### Output

| Option | Default | Notes |
|---|---|---|
| Image quality | −1 | 0–100 or −1; 0 small files, 100 large uncompressed, −1 automatic |
| Manual save file name | `<Product>_$yyyy-MM-dd_HH-mm-ss$.png` | Date pattern between `$…$`; live preview |
| Remember last used image extension | on | |
| Quick save: show notification | on | |
| Quick save path | Desktop, same name template | Open folder / change folder |
| Auto save | off | Default path would be Pictures, same template |
| Naming rules | (button) | Opens the list of variables |

### Control / Global Hotkeys

| Command | Default on macOS |
|---|---|
| Capture | F1 (this machine had it changed to ⇧⌘A) |
| Capture and copy | ⌘F1 |
| Custom capture | ⇧F1 |
| Pin | F3 |
| Hide/show all pins | ⇧F3 |
| Switch to another pin group | ⌘F3 |
| Toggle mouse click-through | unset |

Each row is a "press shortcut" field with a status icon beside it.

### Control / In-App Shortcuts

A "Key Bindings" button (opens the built-in key list) and a row for
"Send to printer" (⌘P) which is not editable in this edition.

### Control / Mouse (pin operations)

| Operation | Default binding |
|---|---|
| Zoom | wheel scroll, or `+` / `-` |
| Adjust opacity | ⌘ + wheel scroll, or ⌘ `+` / `-` |
| Close pin | left double-click |
| Reset pin | middle click |
| Fast thumbnail | ⇧ + left double-click |
| Copy text | ⇧ + right click (same as ⌘⇧C) |
| Selection thumbnail | right-click drag |

Each binding is one or two modifier choices plus a mouse action. A note says that
when bindings conflict, the one higher in the list wins.

### Update

| Option | Default |
|---|---|
| Check for updates on startup | on |
| Check every N hours | on, 24 (range 1–100) |
| Proxy type | System proxy (or none); manual server, port, optional user name and password |

## 3. Capture screen

### Entry

- All content freezes; one borderless window covers the screen including the
  menu bar and the Dock.
- Before a region is chosen, the window under the pointer is detected and shown
  as the candidate region: it is drawn at full brightness, everything outside it
  is dimmed by a dark translucent mask.
- Timing from this machine's log, 1032 captures: ready in 96 ms median, 181 ms at
  the 90th percentile.

### Selection look

- Border: 2 pt, theme colour (a medium blue).
- Eight circular anchors, about 8 pt across, blue with a white outline, at the
  corners and edge midpoints.
- Size label: dark rounded rectangle with white monospaced text reading
  `W × H pt`, placed just above the top-left corner of the selection; when the
  selection starts at the top of the screen the label stays on screen, at the
  selection's top-left corner.
- The unit on macOS is points, not pixels: a drag from (300, 300) to (800, 600)
  gave `501 × 301 pt`. Both end points are included.

### Magnifier

- A panel that follows the pointer, offset about +8, +20 pt (below and to the
  right), about 177 × 222 pt in total.
- Top part, about 177 × 120 pt: the enlarged pixels around the pointer, with a
  translucent blue cross through the centre and a small square marking the centre
  pixel.
- Bottom part, dark background, white text, centred:
  1. the pointer position as `(x , y)`
  2. a colour swatch followed by the colour value, e.g. `255, 255, 255`
  3. two hint lines: press C to copy the colour; press Shift to switch between
     RGB and HEX
- Visible before a region is chosen and while the pointer is on an anchor.

### Key tips panel

Bottom-left of the screen, dark translucent, one row per hint with key caps on
the left. Its contents change with the state.

Before a region is chosen: W A S D move the pointer by 1 pixel; Tab toggles
between window detection and element detection; ⌘A selects the active screen or
the full screen; R / ⇧R reuse previous capture areas; `,` / `.` replay capture
history; `` ` `` / `!` show or hide the captured pointer.

After a region is chosen, the arrow keys row (move the region by 1 pixel)
appears and the Tab and R rows go away.

### Toolbar

- Appears below the selection, right-aligned with its right edge, about 8 pt
  below it. A light rounded bar, about 32 pt high, with icon buttons about 32 pt
  apart.
- Buttons, left to right: shape (rectangle / ellipse), line (polyline / arrow),
  pencil, marker, mosaic / blur, text, eraser, separator, undo, redo, separator,
  close, pin, save, copy.
- A small red dot on a button's corner marks a control with a further choice
  behind it.
- The selected tool gets the theme colour as background with a white icon.
- Selecting a tool opens a second bar directly below, left-aligned with the
  toolbar. Its contents per tool:

| Tool | Second bar, left to right |
|---|---|
| Shape | stroke size dot · filled mode · separator · rectangle · ellipse · separator · colour |
| Line | stroke size dot · separator · line style drop-down · arrow on/off · separator · colour |
| Mosaic / blur | brush mode · rectangle mode · separator · effect type · strength slider with value (default 12) |
| Text | bold · italic · outline · separator · font drop-down · size drop-down · separator · colour |
| Eraser | brush mode · rectangle mode |

- Colour control: one large swatch showing the current colour, with a small
  multi-colour triangle in its corner (opens the full colour dialog), followed by
  a 2 × 10 grid of preset swatches.
  - Row 1: black, grey, dark red, red, orange, yellow, green, sky blue, blue,
    purple.
  - Row 2: white, light grey, brown, pink, gold, cream, lime, pale blue, slate
    blue, lavender.
- Default colour: red.

### Leaving the capture screen

Verified with "confirm on Esc" off:

| State | Input | Result |
|---|---|---|
| No region | right click | leaves capture |
| Region chosen, no tool selected | right click | region is discarded, back to "no region" |
| Tool selected | right click inside region | stays in editing with the tool still selected |
| Any | Esc | leaves capture immediately |
| Region chosen | ⌘T | pins the region and leaves capture |

Clicking without dragging while a window is highlighted takes the highlighted
window as the region.

## 4. Pins

- A pin made from a capture appears exactly where the region was.
- A pin made from clipboard content (text or a colour value) appears centred on
  the primary screen, regardless of where the pointer is. Text pin look: white
  background, system font 13, about 10 pt padding, a thin theme-colour border and
  a soft shadow.
- A pin made from a colour value is a small card: a strip of the colour on top
  and a table of values underneath, one per row — RGB (0–255), RGB (0–1), HSV,
  HSL, HSI, HEX — in a monospaced font.
- The active pin has a theme-colour glow; inactive pins have a neutral shadow.
- ⇧Esc on the active pin destroys it.
- A command that empties the current group removes all its pins at once.

### Pin context menu (free edition, in order)

1. Copy image
2. Save image as…
3. — separator —
4. Show toolbar
5. Shadow (checkable)
6. — separator —
7. Zoom ▸
8. Image processing ▸
9. — separator —
10. Paste
11. Replace by file…
12. Move to group ▸
13. View in folder
14. — separator —
15. Close
16. Destroy
17. — separator —
18. `W × H` ▸ (the pin's current size; submenu not inspected)

## 5. Not observed

Stopped early because another program was using the screen. Still open:

- Annotation rendering details: default stroke widths, arrow head proportions,
  mosaic block size, text box handles.
- Magnifier zoom factor and the exact colour-format cycle.
- Selection across two displays with different scale factors.
- Pin interaction feel: zoom step, opacity step, edge snapping, thumbnail mode.
- Submenus of the pin context menu (Zoom, Image processing, size).
- History replay: whether annotations are restored and editable.
- First-run flow and behaviour without screen-recording permission.
- Memory and CPU use.
- The shortcut for "clear all annotations" on macOS.

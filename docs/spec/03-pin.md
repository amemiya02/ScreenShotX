# 03 Pin

A pin turns a piece of content into an image and floats it on the screen as a small borderless, always-on-top window. This is the core feature that sets this kind of tool apart from ordinary screenshot software, and it is why the app has to stay resident in the background.

## 3.1 Triggers

| Method | Description | Source |
|---|---|---|
| Global hotkey | Default F3; pins the clipboard content | [docs] [observed] |
| Middle click on the tray icon | Same as above | [docs] |
| Tray menu "Pin (from clipboard)" | Same as above | [observed macOS 2.11.3] |
| Choosing "pin to screen" during capture | The pin appears at the selection's original position | [docs] [observed macOS 2.11.3] |
| Command line | `paste` and its parameters, position can be given, see 04 | [docs] |
| Drag and drop | Drag an image onto an existing pin | [changelog] |

## 3.2 How clipboard content becomes a pin

The docs list the kinds of content below but do not say which one wins when several formats are present at once; the order below is a first-draft assumption. [docs] Order [to verify].

1. **Image**: pinned as is.
2. **Color value**: pinned as a color card. Two notations are recognized:
   - RGB: 3 integers 0–255, or 3 decimals 0–1.
   - HEX: a valid color value starting with `#`.
3. **HTML text**: rendered as rich text into an image (whether syntax-highlighted code keeps its highlighting depends on whether the source program copies it as HTML). Optional forced wrapping to respect the "maximum image width" setting.
4. **Plain text**: rendered into an image.
5. **File path** (a file was copied):
   - An image file: pin the image; GIF is supported. Pinning the same content again pins the path as text.
   - Not an image: pin the path as text; this conversion can be turned off in settings.
   - On macOS the option "Never pin file paths" is **on** by default, so the file-path conversion above is off by default there. Its hover help says that with the option off, copying an image file pins the image first and the path on the second pin, and copying a non-image file pins the path. [observed macOS 2.11.3] What happens to a copied image file with the default (option on) [to verify].

Additional rules: [changelog]

- When turning text into an image, leading and trailing whitespace is trimmed, but the kept "original text" is unchanged.
- Text-to-image can be turned off as a whole; the page margin is configurable; there is an option "always ignore HTML formats". macOS defaults: text to image on, always ignore HTML formats off, page margin 10 px, max width 600 px, font: system font 13. [observed macOS 2.11.3]
- Color recognition must be strict: ordinary text must not be mistaken for a color value.
- Image formats: besides the common ones, GIF, APNG animation and WebP are supported. Copying a paused animation still copies the animation.
- If one action would create too many pins, ask for confirmation first. Windows asks before pinning more than 10 files at once, whether pasted, dropped on a pin or named on the command line, and reads none of them before the answer. [decision]
- When pinning straight from capture, the pin appears at the captured position (can be turned off); after pinning, it becomes the active pin automatically (can be turned off). macOS defaults: both on. [observed macOS 2.11.3]
- Duplicate check: if the clipboard content is the same as a pin already shown, it is not pinned again. Exact rule [to verify].
- Option: if a pin is flashing when the pin key is pressed, hide all pins instead. Default off on macOS. [observed macOS 2.11.3]

Placement and look on macOS: [observed macOS 2.11.3]

- A pin made from a capture appears exactly where the region was.
- A pin made from clipboard content (text or a color value) appears centered on the primary screen, regardless of where the pointer is. With "use capture position" off, pins from a capture also appear at the center of the primary screen. How several pins pinned in a row are offset [to verify].
- Text pin look: white background, system font 13, about 10 pt padding, a thin theme-color border and a soft shadow.
- Color card: a strip of the color on top and a table of values underneath, one per row — RGB (0–255), RGB (0–1), HSV, HSL, HSI, HEX — in a monospaced font.

[decision] Windows: a picture made of text or of HTML is at most 16 000 pixels tall, margins apart. Of longer text it shows the beginning, and a one-line hint says so; the source text kept with the pin is complete.

Pro: copy an image in a web browser and pin it, or drag a web image straight onto an existing pin (needs a network download; default size limit 20 MB).

## 3.3 Operations on a single pin

| Operation | How | Tier |
|---|---|---|
| Move | Drag; arrow keys move 1 pixel per press | Free |
| Zoom | Wheel; `+` / `-`; drag the window edge (edge resizing can be disabled) | Free |
| Opacity | `Mod` + wheel; `Mod` + `+` / `-` | Free |
| Rotate | `1` 90° clockwise, `2` 90° counterclockwise | Free |
| Flip | `3` horizontal, `4` vertical | Free |
| Grayscale / invert | `5` / `6` | Pro |
| Reset | Middle click: back to 100% size and 100% opacity (action can be customized) | Free |
| Thumbnail mode | Shift + left double-click: shrink to a small image of fixed size; the same action restores it (action can be customized) | Free |
| Free thumbnail / crop | Right-click drag to frame the area to keep; can be cropped further | Pro |
| Annotate | Space opens the toolbar; rules as in 02 | Free |
| Copy image | `Mod+C` | Free |
| Copy original text | `Mod+Shift+C` (only when the pin was made from text); on macOS also Shift + right click | Free |
| Replace content | `Mod+V`: replace this pin with the clipboard content | Free |
| Save / quick save / print | `Mod+S` / `Mod+Shift+S` / `Mod+P` | Free |
| Magnifier and color picking | Hold Alt for the magnifier, `C` copies the color, as in capture | Free |
| Smooth scaling switch | When off, enlarged text looks sharper | Free |
| Shadow switch | Turn the window shadow on or off for one pin, from its context menu [observed macOS 2.11.3] | Free |
| Always-on-top switch | Turn always-on-top off or on for one pin | Pro |
| Enter size / zoom ratio | Type the value directly | Pro |
| Edit a color card | Change the card's color value | Pro |

Default mouse bindings on macOS (Preferences, Control / Mouse): [observed macOS 2.11.3]

| Operation | Default binding |
|---|---|
| Zoom | Wheel, or `+` / `-` |
| Adjust opacity | ⌘ + wheel, or ⌘ `+` / `-` |
| Close pin | Left double-click |
| Reset pin | Middle click |
| Fast thumbnail | ⇧ + left double-click |
| Copy text | ⇧ + right click (same as ⌘⇧C) |
| Selection thumbnail | Right-click drag |

- Each binding is one or two modifier choices plus a mouse action. When bindings conflict, the one higher in the list wins.
- The free edition lists "selection thumbnail" (right-click drag) among its bindings. Whether it works in the free edition, given that free thumbnail / crop is Pro above, [to verify].

Details: [changelog]

- The wheel / key bindings for zoom and opacity can be customized or disabled.
- Option "zoom at the mouse pointer". Default on on macOS; when off, zoom goes towards the top-left corner. [observed macOS 2.11.3]
- Pressing reset twice in a row: back to the zoom level before the reset. Option to make reset also apply to thumbnails. Default on on macOS. [observed macOS 2.11.3]
- There are two options, "maximum pin size" and "default opacity". macOS defaults: max window size 12000 (range 100–100000); default opacity 100% (range 10–100). [observed macOS 2.11.3]
- Thumbnail size on macOS: 50 × 50 by default, each side 1–500. [observed macOS 2.11.3]
- Very narrow or very short pins must still be easy to drag (the drag area must not be taken up entirely by the edge-resize area); edge resizing does not trigger while the mouse is inside the pin.
- Hold left button + W A S D: move the pin pixel by pixel.
- The shadow of the current active pin uses the theme color, to set it apart. On macOS the active pin has a theme-color glow and inactive pins have a neutral shadow; window shadow is on by default. [observed macOS 2.11.3]
- Toggling click-through shows a one-line text hint.
- Dropping an image onto a pin replaces it by default; holding Shift keeps the original pin and opens another one (the default can be reversed in settings). The macOS option "preserve the original window for drag-and-drop" defaults to off; when off, the original is hidden. [observed macOS 2.11.3]
- A zoomed pin can be copied at its original size; saving at original size is Pro.
- macOS: trackpad gestures work — pinch to zoom, two-finger rotate, two-finger swipe, two-finger double-tap. Gesture sensitivity must be low to avoid accidental triggers, and gestures follow the "pin operations" settings.

Known context menu items: copy, copy image at original size, copy text, save, show in folder, zoom (with presets such as 33.3%), image processing (rotate / mirror / grayscale / invert), show / hide annotations, annotate, thumbnail, hide temporarily, move to group, close, destroy. Mnemonics can optionally be shown. [changelog]

Context menu on macOS, free edition, in order: [observed macOS 2.11.3]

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
18. `W × H` ▸ (the pin's current size)

The contents of the Zoom, Image processing and size submenus, and the shortcut labels shown in the menu, [to verify].

Multi-display changes: when a change in screen configuration leaves some pins outside the visible area, they are not moved back automatically, so the layout is unchanged once the configuration comes back; the tray menu offers "restore off-screen pins". [changelog]

### Snapping

Hold Shift while dragging a pin; near the edges of other pins or other programs' windows it snaps into alignment. Snap distance defaults to 20 × DPI scale factor and can be changed. [docs]

### Click-through

- A global hotkey for "toggle click-through" must be set first; it is unset by default. [docs] [observed macOS 2.11.3]
- When pressed: if there is a pin under the pointer, toggle click-through for that pin; if there is none, turn click-through off for all pins. [docs]
- A click-through pin ignores all mouse input. It is usually combined with lower opacity, as a reference image or watermark.

### Background mode (Pro)

For pins with an alpha channel, one of four; a default can be set, and each pin can be changed:

- Transparent: transparent parts are not drawn and cannot be clicked.
- Pseudo-transparent: looks transparent but can be clicked, which makes dragging easy.
- Dark checkerboard / light checkerboard: fill transparent areas with a checkerboard.

## 3.4 Close, hide, destroy

These are three different behaviors and the spec keeps them strictly apart: [docs]

| | Close | Hide all | Destroy |
|---|---|---|---|
| Trigger | Esc / left double-click (customizable) / `Mod+W` | Global hotkey, default Shift+F3; press again to show all | Shift+Esc / context menu "Destroy" |
| Can it come back | Yes. Press the pin key once or more to restore | It is always there, just not shown | No |
| Count limit | "Max recoverable closed pins", default 1. When the limit is reached, the oldest closed pin is destroyed [observed macOS 2.11.3] (from the option's own description) | None | — |
| On app quit | Pins still closed are destroyed | Kept; still there at next launch | — |

On macOS: the hide-all default Shift+F3 (⇧F3), double-click close and ⇧Esc destroy on the active pin are confirmed. [observed macOS 2.11.3]

Additional: [changelog]

- The first time a pin is closed by double-click, show a one-time explanation so the user does not think the pin is lost.
- Ask for confirmation before closing or destroying several pins at once. On macOS both confirmations are on by default. [observed macOS 2.11.3]
- The actions of Esc and Shift+Esc can be customized. Pro
- "Show all pins" does not change the current window focus.
- After showing again, the stacking order between pins is unchanged.

Usage advice: if you only want them out of sight for a while, use "hide all" or move them to another group, not close. [docs]

The full logic of the pin key is presumably: if there is a closed, recoverable pin, restore the most recently closed one; otherwise pin the clipboard content as a new pin. The restore order, and which takes priority over new clipboard content, are not in the docs. [to verify] After destroying, pressing the pin key may still pin the same content, because it is still on the clipboard; it is then treated as new content.

## 3.5 Groups

- Every pin belongs to a pin group, and only the current group is shown at any time. There is one group by default. [observed] (the tray tooltip shows the current group name and pin count)
- Operations: create a group (with a given name, or ask for one in a dialog), switch to a given group, switch to the next group, show the group list, clear the current group, move a pin to another group.
- On macOS the tray menu has "Switch to another pin group" and an "Images ▸" submenu listing the groups, with a check mark on the current one, a separator and "Create new group…"; the pin context menu has "Move to group ▸". [observed macOS 2.11.3]
- Closing a group destroys all its pins; the entry is a right click on the group name in the tray menu. [docs]
- A command that empties the current group removes all its pins at once. [observed macOS 2.11.3]
- Pro: group manager window (add, delete, rename, reorder); switch to the previously active group.
- In the tray menu, clicking a group name switches to it; right-clicking it can close or rename it. [changelog]
- When switching groups, that group's pins flash once as a hint (can be turned off). [changelog] Default on on macOS; pins are translucent while flashing (also default on). [observed macOS 2.11.3]
- Stacking after moving a pin to another group: the changelog says "above all pins of the original group", which is unclear. [to verify]
- With "auto backup" off, the group switch hotkey stops working too. [changelog] Auto backup is on by default on macOS. [observed macOS 2.11.3]

## 3.6 Multi-select and Solo (Pro)

- Hold `Mod` and click pins to multi-select; `Mod+A` selects all visible pins. Following move, opacity and similar operations apply to all selected pins.
- Option: include the currently active pin when multi-selecting (default no). [decision] Windows: no such option; it is not included.
- Solo: temporarily show only one pin or the selected ones; the rest are hidden but not lost.

## 3.7 Backup and restore

- All pins are saved to disk automatically and restored after the app restarts, keeping size and stacking order. [changelog] [observed] (the startup log has a pin-restore step; the history folder has one subfolder per group) The macOS option "Auto backup" (General page, default on) backs up the capture state and the pins so they can be recovered at the next launch. [observed macOS 2.11.3] Whether opacity, rotation, annotations and other state are restored too [to verify]; ScreenShotX restores all of them. [decision]
- If restore fails, the backup files are not cleaned up; they are left for the next attempt or for manual handling. [changelog]
- [decision] Windows: restoring does not hold up the start: the tray icon, the hotkeys and the groups are ready first, and the pins appear one after another as their images have been read. Their stacking order is the saved one from the start, and what is pinned in the meantime is on top. One pin that cannot be restored holds up neither the others nor the program.
- [decision] Windows: a change to the pins is saved shortly after the last of several in a row, at most a few seconds after the first, and always at exit. If saving fails it is tried again; if it keeps failing, one notification says so. A notification also says when the list of pins is damaged (3.10), or stays locked by another program: it is then read as soon as it is free, and nothing is written over it before.
- The storage location can be changed and supports environment variables and relative paths; if the given folder does not exist, the default location is used. [docs]

## 3.8 Other

- Virtual desktops: on macOS pins show on all desktops by default, with an option "pin on all virtual desktops" (default on [observed macOS 2.11.3]); on Windows pins can be fixed to a given desktop or to all virtual desktops (Pro). [changelog] Relation to full-screen app spaces on macOS [to verify].
- Windows: pin windows do not appear in the Alt-Tab list. [changelog] On macOS they likewise stay out of the app switcher and Mission Control's window list. [decision] The reference product's behavior [to verify].
- Pro: save selected pins in bulk; set shadow and always-on-top in bulk; custom pin background color, kept when copying / saving. [changelog]
- Windows only: turn clipboard text into an image and paste it straight into the current program; turn HTML content into unformatted plain text and paste it. [docs] Pro [decision] Windows: not offered.

## 3.9 ScreenShotX choices

- [decision] Pins are persisted as a public JSON manifest plus standard image files, with the same format on both platforms, for easy migration and backup; no private container format. The format is in 3.10.
- [decision] Windows: content pinned from the clipboard, from given text or from image files has no "original position"; the pin is centered on the screen the pointer is on. Several files pinned at once are offset from each other by 24 × scale factor down and to the right. The reference product's default position on Windows [to verify].
- [decision] Windows: a pin keeps the alpha channel of its image (an image file, a PNG on the clipboard, dropped image data), and the four background modes of 3.3 are available without tiers. The default for new pins is the setting `pinBackgroundMode` (default `pseudoTransparent`); each pin can be changed from "Transparent areas" in its context menu, which only a pin with transparency has, and the choice is kept with the pin (`backgroundMode`, 3.10). In the two transparent modes the frame around the pin is only drawn while the pin is active or selected. The pin's opacity applies on top. Copying such a pin puts both a bitmap over white and a PNG with the alpha channel on the clipboard; "Save as" and quick save keep the alpha channel in a PNG and save over white in the other formats; annotating works on the image over white, so a pin that has been annotated, or turned to grayscale after that, no longer has transparency. Rotating, flipping, grayscale and invert keep it.
- [decision] Windows: grayscale (`5`) and invert (`6`) are available without tiers. Like rotating and flipping, they change the pin's image itself, so copying or saving afterwards gives the processed image.
- [decision] Windows: in thumbnail mode the pin shrinks to a square that shows the part of the image around the double-clicked point, and that part does not move on screen; leaving thumbnail mode puts the window back. Zooming or replacing the image leaves thumbnail mode first.
- [decision] Windows: a dragged pin snaps to other pins, to other programs' windows and to screen edges, separately in each direction, to the nearest edge within reach.
- [decision] Click-through can be toggled by the global hotkey (not set by default), by the command `click-through` (4.7) and from the pin's context menu.
- [decision] Windows: when the clipboard holds several formats, the order is image (a PNG, with its alpha channel, before a bitmap) → text that is a color value, as a color card → HTML, rendered as rich text → other text, rendered plainly → files. The setting `pinIgnoreHtml` (default false) skips the HTML step.
- [decision] Windows: `textToImage` and `neverPinFilePaths` decide what the paste key may pin, as on macOS. A picture and a text that is a color value are always pinned. HTML and other text are pinned only while `textToImage` is on (default on); with it off, pressing the paste key over copied text does nothing. Of copied files, image files are always pinned as images. The path of a file that is not an image is pinned as text only while `textToImage` is on and `neverPinFilePaths` is off; with the defaults (`neverPinFilePaths` on) such a file is not pinned. With `neverPinFilePaths` off, pasting one copied image file whose picture is already on screen (the duplicate check, below) pins its path as text instead, and a third paste points at the existing pins. Text given on the command line (`pin --text`) and files named there (`pin --file`, where a file that is not an image is pinned as its path) are not affected by either setting.
- [decision] Windows: `pinUseCapturePosition` (default on): a pin made from a capture appears where the region was captured; with it off it is centered on the screen the pointer is on, like a pin from the clipboard.
- [decision] Windows: shadow: a pin has either a soft shadow or a thin frame around it. The shadow is 8 logical units wide, neutral, darkest at the picture's edge and gone at its own, and a little deeper below the picture than above it; around the active pin a ring of the active color, and around selected pins one of the selection color, as wide as the thin frame, lies along the picture's edge inside the shadow, where the frame would have that color. The active color is the system's accent color (01, 1.13). The setting `pinShadow` (default on) is what a new pin gets; "Shadow" in the pin's context menu switches it for that pin (for every selected pin), and the choice is kept with the pin (`shadow`, 3.10). The picture does not move when the shadow is switched. The band for resizing by the edge is the shadow or frame plus the part of the picture's edge described below. Around a picture shown cut out (the two transparent background modes) the shadow, like the frame, is drawn only while the pin is active or selected. Bulk shadow as a separate command is not needed: the menu entry acts on the selection.
- [decision] Both platforms: annotations made on a pin become part of the pin's image when they are confirmed; the pin stores no separate annotation data and they cannot be edited again later. The manifest (3.10) therefore has no annotation field.
- [decision] Windows: animated images: a GIF with more than one frame, pinned from a copied or dropped file, with `pin --file` or with "Replace by file…", plays in the pin, looping forever, each frame for the time the file gives it (a time under 20 ms is taken as 100 ms, as browsers do). A pin that is hidden pauses. Zoom, opacity, thumbnail, click-through, shadow, rotating and flipping keep it playing. Copy, save, quick save and print take the frame that is showing. Grayscale, invert, annotating and replacing the content make the pin a still picture of the frame that was showing. The file is kept with the pin and the animation plays again after a restart (3.10). A GIF whose decoded frames would take more than 256 MB, with more than 2000 frames, or larger than 64 MB as a file is pinned as a still picture of its first frame. A GIF pasted as image data (not as a file) is a still picture, since the clipboard carries one frame. Not implemented: APNG and animated WebP play only their first frame; there is no pause command.
- [decision] Windows: Solo: "Show only this pin" in the pin's context menu ("Show only the N selected" with a selection) hides the other pins of the current group without closing them; a one-line hint says how many. While it lasts, the pin menu and the tray menu offer "Show all pins". It also ends with "show all" / "hide all", with switching groups, and when the last pin shown alone is closed, destroyed or moved to another group. A pin created or brought back meanwhile is shown. Solo is not kept across a restart: all pins of the group are shown again. Available without tiers.
- [decision] Windows: printing: `Mod+P` on a pin, or "Print…" in its context menu, opens the system's print dialog and prints the pin's image as it is (at 100 %, without the pin's zoom or opacity; the image over white where it has transparency) on one page. On paper it has the size it has on a screen at 100 %: 96 pixels to the inch times the scale factor of the screen it is on. An image larger than the printable area is made smaller in proportion to fit; it is never enlarged. It sits in the middle of the page, as a printed capture does (01, 1.13). Printing applies to the one pin, not to a selection. Available without tiers.
- [decision] Windows: "Replace by file…" in the pin's context menu asks for an image file and puts it into the pin as a dropped file would be when it replaces; a file that cannot be read as an image leaves the pin as it is and a one-line hint says so. "View in folder" shows the pin's image file selected in the pins folder. Both are in the macOS pin menu as well.
- [decision] Windows: virtual desktops: a pin shows on every virtual desktop unless it is fixed to one. "Only on this virtual desktop" in the pin's context menu (for every selected pin) fixes it to the desktop in view and takes the fixing away again; the setting `pinOnAllSpaces` (default on), when off, fixes every new pin to the desktop it is made on. A fixed pin is an ordinary window to the system: it can be moved to another desktop in the task view, and unlike other pins it is listed in the taskbar and by Alt+Tab, because the system keeps no window on a single desktop that it does not list there. The desktop is kept with the pin (`desktop`, 3.10); after a restart the pin is put back on it, and if that desktop no longer exists it stays on the desktop in view. Not verified: the test machine has a single virtual desktop, so only fixing, the system's record of the desktop and the restart on the same desktop were tried; moving between desktops and a desktop that has gone were not.
- [decision] Windows: HTML is not shown by a browser engine; a fixed subset is laid out as styled text. Read: the fragment the clipboard format marks; block elements and `<br>` as line breaks, paragraphs and headings with a blank line between them; `<ul>` / `<ol>` / `<li>` as indented lines with a bullet or a number; table rows as lines with a tab between cells; `<pre>` and `white-space: pre` keeping spaces and line breaks; bold, italic, underline and strike-through from `<b> <strong> <i> <em> <u> <ins> <s> <strike> <del>` and from `font-weight`, `font-style`, `text-decoration`; `<code> <tt> <kbd> <samp> <pre>` in a monospace font; headings `<h1>`–`<h6>`, `<small>`, `<big>`; `color`, `background` / `background-color`, `font-size` (px, pt, em, rem, %), `font-family` from `style` attributes and from `<font color face>`; colors as `#rgb`, `#rrggbb`, `rgb()`, `rgba()` and the basic color names; character entities. The background of the outermost element that wraps all the text becomes the pin's background, as with code copied from an editor. Ignored: style sheets and classes, scripts, images, links' targets, borders, alignment, margins, column layout of tables, hidden elements (dropped). Font size, margin and maximum width start from the text pin settings (`textPinFontSize`, `textPinMargin`, `textPinMaxWidth`). The source text kept with the pin is the plain text the program copied along with the HTML, or the text of the HTML if there was none. HTML with no text gives no pin.
- [decision] Windows: duplicate check: pasting clipboard content that is exactly what a visible pin of the current group was made from (same image pixels and size, or same text) does not make a new pin; the existing pin is raised, flashes once, and a one-line hint says so. A pin whose image was changed since (rotated, annotated, replaced) no longer counts, and neither does a paste right after copying a pin with `Mod+C`, which is how a second copy of a pin is made. It applies to the paste key only, not to `pin --text` or `pin --file`.
- [decision] Windows: resizing by the edge: dragging a band 6 logical units wide along the pin's edge (never more than a quarter of the pin's shorter side, so a small pin can still be dragged) zooms the pin, keeping its shape and the opposite edge or corner in place; the pointer shows a resize arrow there. Not available in thumbnail mode.
- [decision] Windows: several pins: `Mod` + click adds a pin to the selection or takes it out; `Mod+A` on a pin selects every visible pin; a plain click on a pin outside the selection ends it, and so does switching groups. Selected pins have an orange frame. Done on one selected pin, these apply to all of them: dragging, the arrow keys, wheel zoom and `Mod` + wheel opacity, reset (middle click), rotate, flip, grayscale, invert, zoom presets, smooth scaling, click-through, background mode, move to group, close and destroy. Copy, save, replace, annotate and thumbnail stay with the one pin. Destroying more than one pin asks first. Closing asks only when more pins would be closed than can be brought back, since the others can be undone with the paste key. Available without tiers. Also applied to all of them: shadow and fixing to one virtual desktop. Solo is described above.
- [decision] Windows: no side of a pin gets longer than 32 000 pixels on the screen, because positions in a longer window cannot be told from the mouse, and a pin covers no more than 100 million pixels, because the memory for a larger one may not be there; zooming in stops at the first of the two, and a larger picture (a scrolling capture, 01 section 1.15) is pinned at the zoom at which it fits.
- [decision] Windows: closing a pin's window through the system (Alt+F4, or the taskbar button of a pin fixed to one virtual desktop) closes the pin as Esc does, so it can be brought back.
- [decision] Windows: held down, a key goes on moving or scaling the pin, or changing its opacity; every other key acts once per press, so that a held Esc does not close one pin after another.
- [decision] Windows: a pin moved to a screen with another scale factor keeps its picture's size in pixels; its frame, its shadow and the size of a thumbnail follow that screen.
- [decision] Windows: a second reset (middle click) right after a reset, with no other change of the zoom between them, brings back the zoom the first one replaced. Zooming with the wheel keeps the point under the pointer in place when `pinZoomAtPointer` is on, otherwise the top-left corner. "Smooth scaling" in the zoom submenu switches between smoothed and blocky scaling for that pin.
- [decision] Windows: a color card is a block of the color with two lines of text below it, the HEX and the RGB form. The source text kept with the pin is the text the user copied.
- [decision] Windows: annotating a pin (Space) reuses the capture screen. The pin is shown at 100 % size and fully opaque where it is (or in the middle of the pointer's screen if it does not fit there), the rest of the screen is frozen and dimmed, and the toolbar is the capture toolbar. The area cannot be moved or resized. Enter or the toolbar's pin button writes the annotated image back into the pin, which keeps its position, zoom and opacity; Esc or a right click drops the annotations. A pin whose image is larger than the whole desktop cannot be annotated. How the reference product annotates a pin in place on Windows [to verify].
- [decision] macOS: Pins are persisted as a public JSON manifest plus standard image files, with the same format on both platforms, for easy migration and backup; no private container format.
- [decision] macOS: thumbnail mode: Shift + double-click shrinks the pin to a square of the configured size showing the part of the pin around the click; the same action, or "Thumbnail" in the context menu, restores it. A thumbnail keeps its zoom and cannot be annotated. Dragging a thumbnail moves the pin, so it reappears where the thumbnail was.
- [decision] Both platforms: the point a thumbnail is centered on is written to the manifest as `thumbnailAnchor` (3.10), so the thumbnail comes back on the same part of the image.
- [decision] Both platforms: Stacking order: the pin that last took the keyboard is in front. The order is the order of the pins in the manifest (last on top) and is restored on launch, after "show all" and after switching groups.
- [decision] Both platforms: Groups: the manifest lists the group names and the current group; each pin names its group. Only pins of the current group are shown. Switching to a group also ends "hide all". A pin moved to another group goes on top of that group. The last group cannot be closed; closing the current group makes the following one current. A group name is trimmed of surrounding spaces, cannot be empty and cannot repeat an existing name. A closed pin whose group no longer exists comes back in the current group; one whose group exists comes back in it, and that group becomes current. Closing a group also destroys its closed pins. On switching, the group's pins flash once: translucent (35 % of their opacity) for 0.35 s, unless `pinFlashOnGroupSwitch` is off.
- [decision] Windows: Groups in the UI: the tray menu has "Pin groups ▸" listing the groups in their order with their pin counts and a check mark on the current one; a click switches to it, and the group the switch hotkey leads to shows that key. Below the groups, "New group…", and for the current group "Rename…", "Clear…" and "Close…"; clearing and closing a group that holds pins ask first. A name that another group has cannot be confirmed, and the window says why while it is typed. The pin context menu has "Move to group ▸" with the groups and "New group…", which creates a group without switching to it and moves the pin there. The group hotkey and "next group" show a one-line hint with the group's name and pin count. The tray tooltip names the current group once there is more than one. `clear-group` and "Clear…" destroy the current group's pins, closed ones included, and leave other groups alone.
- [decision] Windows: the previous group: `group previous` (4.7) goes back to the group that was current before the last switch, so used repeatedly they alternate between two groups. The previous group is followed through a rename, forgotten when it is closed, and not kept across a restart; with none, a one-line hint says so.
- [decision] Windows: there is no group manager window (3.5): the tray menu does what it did, except changing the order of the groups, which stays the order in which they were made.
- [decision] macOS: Click-through: the hint is a one-line message near the pointer. A click-through pin can only be reached again with the hotkey, the `click-through off` command, or the tray menu item that appears while any pin is click-through.
- [decision] Windows: Click-through: the hint is the same one-line message near the pointer. The hotkey with no pin under the pointer, `click-through off`, or the tray menu item "Turn off click-through for all pins", which appears while any pin is click-through, makes every pin clickable again.
- [decision] macOS: Snapping uses the edges of the other visible pins and of the displays, not of other programs' windows.
- [decision] Both platforms: Dropping an image file or image data on a pin replaces its content (or opens a second pin, per the setting `pinKeepOriginalOnDrop`; Shift reverses the setting for that drop). A replaced pin keeps its place, zoom and opacity and becomes an image pin without source text; a second pin opens 24 logical units down and to the right. Windows: of several dropped files the first is handled this way and each further image becomes a pin of its own, offset the same way; files that are not images are ignored, and a drop with no image in it is refused, with a line that says so. The files are read before the drop ends, so one that was only unpacked for it arrives too; from more than ten files on, the question of 3.2 comes first. A dropped animated image plays (see animated images above). Windows: dropped text is accepted while `textToImage` is on and is treated as copied text is: a color value becomes a color card, HTML is laid out as rich text (unless `pinIgnoreHtml`), other text is rendered plainly; the pin it replaces becomes a text pin with that source text. With `textToImage` off a drop of text is refused. macOS: text and HTML are not accepted by drop.
- [decision] Windows: a pin cannot be dragged out into another program as a file or image: the spec does not describe such a gesture, and a plain drag moves the pin.
- [decision] Both platforms: "Restore off-screen pins" (tray menu, on Windows only while there is such a pin, and the command `restore-pins`) moves every pin, of any group, that has less than a square of 24 logical units on any display to the middle of the primary display. Windows shows a one-line hint with the number moved.
- [decision] macOS: Not implemented: resizing by dragging the edge, the magnifier on a pin, grayscale and invert, animated images, the duplicate check, the first-close explanation, background modes, multi-select.

## 3.10 Pin manifest format

[decision] One format for both platforms. The pins folder holds `manifest.json` and one PNG per pin. The manifest is rewritten after every change of state (create, move, zoom, close, destroy …), atomically; changes that follow each other closely may be written together.

```json
{
  "version": 1,
  "currentGroup": "Default",
  "groups": ["Default"],
  "allHidden": false,
  "pins": [
    {
      "id": "6F9619FF-8B86-D011-B42D-00C04FC964FF",
      "kind": "image",
      "imageFile": "6F9619FF-8B86-D011-B42D-00C04FC964FF.png",
      "origin": [660, 340],
      "baseSize": [400, 300],
      "zoom": 1,
      "opacity": 100,
      "quarterTurns": 0,
      "flippedHorizontally": false,
      "flippedVertically": false,
      "shadow": true,
      "smoothScaling": true,
      "clickThrough": false,
      "thumbnail": false,
      "sourceText": "only for pins made from text",
      "group": "Default"
    }
  ]
}
```

- `pins` is ordered back to front; the last one is on top.
- Required per pin: `id`, `imageFile`, `origin`, `baseSize`. Everything else has the default shown above (`sourceText` has none). An entry that cannot be read is skipped without failing the whole manifest. Unknown keys are ignored when reading.
- `id` is a UUID in its usual text form. `imageFile` is a file name inside the pins folder; a reader must not follow a path out of that folder. Windows: an `id` that is not a UUID, or that an earlier entry has already, is replaced by a new one when the manifest is read; the pin stays. [decision]
- `kind` is `image`, `text` or `color`.
- `origin` is `[x, y]` of the pin's top-left corner and `baseSize` is `[width, height]` at 100 % zoom before rotation, both in the writing platform's screen units: points on macOS, physical pixels on Windows. The manifest does not promise the same place on another machine or platform; a reader moves a pin that would be off screen back onto a screen.
- `zoom` is a factor (1 is 100 %). `opacity` is a percentage, 10–100.
- `quarterTurns` (clockwise, 0–3), `flippedHorizontally` and `flippedVertically` are applied to the image file when the pin is shown. A platform may instead apply an operation to the image file itself and write 0 / false; Windows does, except for a pin with `animationFile`, whose files stay as they came and whose orientation is in these fields (Windows writes it as `quarterTurns` and `flippedHorizontally` only; a flip top to bottom is a flip left to right plus two turns). A reader must honor these fields either way. The image is turned first and flipped after.
- `thumbnail` says the pin is in thumbnail mode. `thumbnailAnchor`, optional and only written with `thumbnail` true, is `[x, y]` of the point the thumbnail is centered on, from the pin's top-left corner at its current zoom, in the same units as `origin`. Without it the thumbnail shows the middle of the image.
- `backgroundMode`, optional: how the transparent parts of an image with an alpha channel are shown, one of `transparent`, `pseudoTransparent`, `darkCheckerboard`, `lightCheckerboard` (3.3). Written only for a pin whose image has transparency; a reader that does not have background modes ignores it, and without it the reader's default applies. [decision] Added by Windows.
- `shadow`: the pin has a shadow (3.9); false gives it a thin frame instead. A reader without that choice ignores it.
- `animationFile`, optional: the file name, inside the pins folder and under the same rule as `imageFile`, of an animated image the pin plays (a GIF, with a name that starts with the pin's `id` and ends in `.gif`). `imageFile` is then the first frame as the animation's file has it, and `baseSize` its size, so a reader that does not play animations ignores the key and shows a still picture. A reader that plays it applies `quarterTurns` and the flips to every frame. If the file is missing or cannot be read the pin is the still picture. Destroying the pin, or turning it into a still picture, deletes this file too. A platform that does not know the key drops it when it rewrites the manifest; the animated file is then left behind in the folder and the pin stays a still picture. [decision] Added by Windows.
- `desktop`, optional: written only for a pin fixed to one virtual desktop (3.9): the system's identifier of that desktop as a UUID in its usual text form, or all zeros when the pin is fixed but the desktop is not known. The identifier means something only on the machine that wrote it; a reader that does not know the desktop, or the key, shows the pin as usual. [decision] Added by Windows.
- The image file may have an alpha channel.
- `groups` lists the group names in their order and `currentGroup` is one of them; a pin's `group` is one of them too. A reader repairs a manifest where that does not hold: a group named by a pin or by `currentGroup` but missing from `groups` is added.
- Closed pins are not in the manifest and so do not survive quitting. Destroying a pin deletes its image file.
- An entry whose image is missing or damaged stays in the manifest and no file is deleted. A manifest that cannot be parsed is kept aside, not overwritten.
- [decision] Windows: the folder is whole at every moment, also when the program or the computer stops in the middle of saving: images are written first, then the manifest that names them, and a file is deleted only after a manifest without it was written. A pin's image file is therefore never changed; when the picture changes it is written under a new name, the pin's `id` followed by `-` and eight hexadecimal digits.
- [decision] Windows: a manifest with entries that cannot be read is kept aside as well, as a copy named `manifest.unreadable-<date>-<time>.json`, before it is rewritten without them. A manifest that is there but cannot be opened is not damaged: it is tried again, and never overwritten before it was read. One that was not there at the start and turns up later, because its drive was away, is kept aside in the same way before the pins made since are written, and a notification says that the earlier pins were not brought back.
- [decision] Windows: after reading a sound manifest, files in the folder that carry the name of a pin image or animation (starting with a UUID) and belong to no entry are deleted, and so is what an interrupted write left behind. Files with other names are never touched, and nothing is swept while a manifest kept aside is still in the folder.

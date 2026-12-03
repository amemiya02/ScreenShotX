# Observation checklist

Items marked `[to verify]` in the spec, plus details the docs do not cover and that can only be settled hands-on. The subject is the reference product 2.11.3 free edition on macOS; Pro features and Windows-only behavior can only follow the docs.

Results of the first interactive session (2026-12-03) are recorded in [observations/macos-reference-2.11.3.md](observations/macos-reference-2.11.3.md) and folded into the spec as `[observed macOS 2.11.3]`. Ticked items below are answered there. Unticked items with a "Partly answered" note have part of the answer recorded; the rest is still open.

## Method and preconditions

- User-level actions only: pressing keys, clicking, looking at the UI, reading the config and logs it writes in the user's home folder. No analysis of its executable.
- The capture screen takes over the whole screen, keyboard and mouse, so this Mac cannot do anything else during observation. Agree an idle period first, and do not be inside a full-screen app (the menu-bar icon cannot be reached in full screen).
- Whatever is on the screen will end up in the observation screenshots; close windows you do not want captured before starting.
- For each observation, record: the steps, the result seen, and the screenshot or recording file name. Write it back into the matching spec item and change `[to verify]` to `[observed]` with platform and version, e.g. `[observed macOS 2.11.3]`.

## A. Capture screen

- [ ] How the frozen image appears: fade-in animation or not, color and opacity of the mask. Partly answered: dark translucent mask outside the candidate window; animation and exact values not recorded.
- [x] Color and width of the selection border; shape and size of the 8 anchors. Answer: 2 pt theme blue border; circular anchors about 8 pt, blue with white outline.
- [ ] Position and format of the size label (`W × H`? with coordinates?), and how it avoids screen edges. Partly answered: `W × H pt`, no coordinates, above the top-left corner, moves inside when touching the top edge; other edges not observed.
- [ ] Style of the window / element highlight frame, duration of the transition animation when the target changes. Partly answered: the candidate window is shown at full brightness with the rest dimmed; animation not observed.
- [ ] Magnifier: size, zoom factor, number and content of rows, cross style, which side it flips to near a screen edge. Partly answered: about 177 × 222 pt at +8, +20 pt; position, color value and two hint rows; translucent blue cross with center square. Zoom factor and edge flip still open.
- [x] Exact conditions under which the magnifier appears and hides automatically. Answer: visible before a region is chosen and while the pointer is on an anchor.
- [ ] How the two roles of Alt (show magnifier, toggle auxiliary lines) coexist
- [ ] Order of color formats when pressing Shift, and how each format is written. Partly answered: RGB written as `255, 255, 255`; hint says Shift switches RGB / HEX; full cycle still open.
- [x] Content and position of the key tips. Answer: bottom-left panel, one row per key; rows change once a region is chosen (spec 01, 1.4).
- [ ] Result of right click outside the selection, inside the selection, and with no selection. Partly answered: no region → quits; region without tool → region discarded; tool selected, inside → stays in editing. Inside vs outside without a tool not distinguished.
- [ ] Exact meaning of right click outside the selection while annotating
- [ ] Dragging a selection across two screens: whether it can span screens, pixel size of the output with mixed scale factors
- [ ] Whether the app's other global hotkeys (such as the pin key) react during capture
- [ ] The macOS shortcut for "clear all annotations"
- [ ] Whether mouse pointer capture is on by default, and how the pointer layer looks. Partly answered: off by default; look not observed.
- [ ] When replaying capture history, whether the selection and annotations are restored, and whether old annotations can still be edited
- [x] Default maximum number of capture history records. Answer: 20.
- [x] Default maximum number of history areas. Answer: 8 (range 1–100), loop off.

## B. Annotation toolbar

- [x] Toolbar button order, icon meanings, how they are separated. Answer: shape, line, pencil, marker, mosaic / blur, text, eraser | undo, redo | close, pin, save, copy.
- [ ] Which property controls appear in the second row for each tool. Partly answered: shape, line, mosaic / blur, text and eraser recorded (spec 02, 2.6); pencil and marker still open.
- [x] Number of preset swatches and the default color. Answer: 20 (2 × 10 grid); default red.
- [ ] Whether the color dialog is the system one or custom drawn
- [ ] Default position of the toolbar relative to the selection, and where it goes when the selection touches the bottom, touches the right, or fills the screen. Partly answered: below the selection, right-aligned, about 8 pt gap; edge cases still open.
- [ ] Default stroke size of each tool, minimum and maximum, wheel step per notch
- [ ] Relation between mosaic block size and stroke size; range of the blur radius. Partly answered: strength slider defaults to 12; block size not observed.
- [ ] Text tool: default font size, font entry point, text box border and handle style, wrapping rules. Partly answered: font and size drop-downs in the second bar; the rest still open.
- [ ] Default arrow style and head proportions
- [ ] Whether finished shapes can be clicked to select again in the free edition

## C. Pins

- [ ] Pin window look: shadow size, difference between active and inactive, border. Partly answered: active pin has a theme-color glow, inactive a neutral shadow; text pins have a thin theme-color border; shadow size not recorded.
- [ ] Where a new pin appears (where a clipboard pin goes, how several pins in a row are offset). Partly answered: from capture at the captured position; from clipboard centered on the primary screen; offset of consecutive pins still open.
- [ ] Whether pinning and closing are animated
- [ ] Wheel zoom step per notch, minimum and maximum scale, the scale hint shown while zooming
- [ ] Opacity step per notch and lower limit
- [ ] Default thumbnail size, and which part of the image the thumbnail shows. Partly answered: 50 × 50 by default; shown part not observed.
- [ ] Full context menu: items, order, grouping, shortcut labels. Partly answered: items, order and grouping recorded (spec 03, 3.3); submenus and shortcut labels still open.
- [x] Default font, font size, background color, page margin and maximum width of text pins. Answer: system font 13, white background, 10 px margin, 600 px max width.
- [x] Layout and text of the color card. Answer: color strip on top, then rows RGB (0–255), RGB (0–1), HSV, HSL, HSI, HEX in a monospaced font.
- [ ] Duplicate rule: result of pressing the pin key twice with the same content
- [ ] Order of restoring after close, and what happens beyond the recoverable count. Partly answered: when the limit is reached the oldest closed pin is destroyed (option description); restore order still open.
- [ ] Feel of snapping: which edges it snaps to, whether guide lines are shown
- [ ] Pins and full-screen app spaces, Mission Control, multiple desktops
- [ ] Pin positions after the screen configuration changes (connecting or disconnecting an external display)
- [ ] How trackpad gestures actually behave

## D. Tray and preferences

- [x] Full items and order of the tray menu, and the extra items when holding Alt. Answer: 18 entries recorded (spec 04, 4.5); holding Option shows the same list in the free edition.
- [x] All options on every preferences page, their defaults, and the main points of the hover help. Answer: eight pages recorded in the observations file, section 2.
- [x] Complete list of configurable global hotkeys and their defaults. Answer: seven commands (spec 04, 4.2).
- [ ] Format list of the save dialog, default file name template, available variables. Partly answered: default template `<Product>_$yyyy-MM-dd_HH-mm-ss$.png`; format list and variables still open.
- [x] Default folders for quick save and auto save. Answer: quick save on the Desktop; auto save in Pictures (auto save off by default).
- [ ] How Pro features are presented in the free edition (grayed out, marked, a message on click)

## E. Permissions and first launch

- [ ] First-launch onboarding flow
- [ ] Behavior when pressing the capture key without the screen recording permission
- [ ] Behavior when turning on element detection without the accessibility permission
- [ ] Whether a restart is needed after granting

## F. Resource use

- [ ] Memory and CPU when idle
- [ ] Memory after pinning 10 full-screen captures
- [ ] Peak memory while the capture screen is open

## Completed observations

| Content | Result | Written into |
|---|---|---|
| App metadata | 2.11.3, minimum system macOS 10.13, no Dock icon | 04, 06 |
| Tray tooltip | Shows version, capture and pin hotkeys, pin count and name of the current group | 04 |
| Data layout in the home folder | Config, log, history folder (one subfolder per group, capture history in its own folder) | 05, 06 |
| How the config file is written | Only values that differ from the defaults | 05 |
| Capture screen ready time | 1032 captures: median 96 ms, 90th percentile 181 ms | 06 |
| Cold start time | 23 launches: median 578 ms | 06 |
| Capture resolution | Captured in physical pixels; secondary screens offset by system arrangement | 06 |
| Single instance and command forwarding | The second instance hands its parameters to the first | 04, 06 |
| Cancel on focus loss | The log shows the capture screen quits when it loses focus | 01 |
| Menu-bar icon under full-screen apps | Not reachable; only hotkeys work | 04 |
| Tray menu (interactive, 2026-12-03) | 18 entries in order; enhanced tray menu on by default; Option adds nothing in the free edition | 04 |
| Preferences (interactive) | Eight pages, every option with its default | 05, also 01, 03 |
| Global hotkeys (interactive) | F1, ⌘F1, ⇧F1, F3, ⇧F3, ⌘F3, click-through unset | 04 |
| Capture screen look (interactive) | Mask, 2 pt border, round anchors, `W × H pt` label (points, end points inclusive), key tips panel | 01, 06 |
| Magnifier (interactive) | Size, offset, layout, when it is visible | 01 |
| Right click / Esc (interactive) | State table | 01 |
| Annotation toolbar (interactive) | Button order, second bars, 2 × 10 palette, default red | 02 |
| Pins (interactive) | Placement from capture and clipboard, text pin and color card look, context menu, mouse bindings | 03 |

Full record: [observations/macos-reference-2.11.3.md](observations/macos-reference-2.11.3.md).

# 05 Settings and output

## 5.1 Settings

On macOS the reference product's preferences window has eight top-level pages: General, Interface, Snip (capture), Paste (pin), Output, Control, Update, About. Several pages have sub-pages. The window title carries the edition. Every page has a "Restore Defaults" button that resets that page only. Most options have hover help. [observed macOS 2.11.3]

The tables below combine what the docs and changelog establish with the defaults observed on macOS. Defaults on Windows have not been observed.

### General

| Option | Description | Source |
|---|---|---|
| Language | Interface language. macOS default: system language; 24 languages listed | [observed] [observed macOS 2.11.3] |
| Run on system startup | Windows can optionally run as administrator. macOS default: off | [docs] [observed macOS 2.11.3] |
| Configuration storage location | Can open the containing folder. On macOS a file in a hidden folder in the home folder by default, with buttons to open the containing folder, open the file in a text editor, and change the location | [docs] [observed macOS 2.11.3] |
| History folder | Where pin backups and capture history are stored | [docs] |
| Auto backup | Backs up the capture state and the pins so they can be recovered at next launch. macOS default: on | [observed macOS 2.11.3] |
| Enhanced tray menu | Adds more commands to the tray menu (see 04, 4.5). macOS default: on | [observed macOS 2.11.3] |
| Hide tray icon | | [docs] |
| Automatic update check | Silent check at startup; a delay after startup, periodic checks and whether to include beta versions can be set. macOS defaults (Update page): check on startup on; check every N hours on, 24 (range 1–100) | [observed] [changelog] [observed macOS 2.11.3] |
| Proxy server | The changelog only mentions that this option exists; presumably used for update checks and web image downloads. macOS (Update page): proxy type system proxy (or none), or a manual server and port with optional user name and password | [changelog] [observed macOS 2.11.3] |
| Restore defaults | One click restores all settings [changelog]. On macOS each page has its own "Restore Defaults" button that resets that page only [observed macOS 2.11.3] | [changelog] [observed macOS 2.11.3] |
| Settings window | Remembers its last position and page; switching language takes effect immediately, no restart needed | [changelog] |
| When the config cannot be written | Show a notification instead of losing settings silently | [changelog] |
| Log | File name, level, flush interval, rotation count (default 1), rotation size (default 2 MB). macOS: log level default Normal (Off / Trace / Debug / Normal); a button opens the log file | [docs] [observed macOS 2.11.3] |

### Interface

| Option | Description | Source |
|---|---|---|
| Theme color | Pro can follow the system theme. macOS: a color picker; the default theme color is a medium blue (used for the selection border and active pin glow) | [docs] [observed macOS 2.11.3] |
| Interface font | macOS default: system font, 13 | Official feature overview [observed macOS 2.11.3] |
| Tray icon style | Colored or monochrome [changelog]. macOS: Auto / default / custom color [observed macOS 2.11.3] | [changelog] [observed macOS 2.11.3] |
| Magnifier style | Grid, zoom factor, hide completely (Pro) | [docs] |
| Magnifier: color value formats | macOS default: RGB; a list with add / remove buttons, more formats can be added | [observed macOS 2.11.3] |
| Magnifier: no `#` | macOS default: off | [observed macOS 2.11.3] |
| Magnifier: HEX in uppercase | macOS default: off | [observed macOS 2.11.3] |
| Magnifier: color space | macOS default: sRGB. Choices: Native / P3 / sRGB / Generic RGB / Adobe RGB | [observed macOS 2.11.3] |
| Magnifier: show usage tips | macOS default: on | [observed macOS 2.11.3] |
| Palette | Customize and share (Pro) | [docs] |

### Capture

| Option | Default | Source |
|---|---|---|
| Auto detect windows | On (macOS) | [changelog] [observed macOS 2.11.3] |
| Auto detect UI elements | Off on macOS; Tab toggles it temporarily during capture | [docs] [observed macOS 2.11.3] |
| Detection frame transition animation | On | [docs] |
| Cancel capture when another window is activated | On | [docs] |
| Confirm before quitting with Esc | Off (macOS) | [observed] [observed macOS 2.11.3] |
| Capture the mouse pointer | Off (macOS); `` ` `` or `!` toggles the captured pointer during capture | [docs] [observed macOS 2.11.3] |
| Max number of history records | 20 (macOS); stored under the history folder | [docs] [observed macOS 2.11.3] |
| Keep all capture history (including unsuccessful ones) | Off (Pro) | [docs] |
| Anchor auto-hide threshold | 80 × DPI scale factor | [docs] |
| Auto-select a new annotation | On | [docs] |
| Swap WASD and arrow keys | Off | [docs] |
| Modifier for modifier-drag capture | — (Pro) | [docs] |
| Disable cursor capture completely | Off (macOS); faster entry into capture | [changelog] [observed macOS 2.11.3] |
| Selection border width, show anchors | 2 px; on (macOS) | [changelog] [observed macOS 2.11.3] |
| Mask color, anchor border color | Color pickers (macOS) | [observed macOS 2.11.3] |
| Magnifier shows mask / selection border / anchors | On / on / off (macOS) | [observed macOS 2.11.3] |
| Hide 1×1 | On (macOS); hides the 1×1 region indicator before a region is chosen | [observed macOS 2.11.3] |
| Show key tips | On | [changelog] [observed macOS 2.11.3] |
| Show full-screen cross lines by default / never show auxiliary lines | Off / off (macOS) | [changelog] [observed macOS 2.11.3] |
| Max number of history areas, loop through them | 8 (range 1–100); off (macOS) | [changelog] [observed macOS 2.11.3] |
| Actions of Enter, left double-click, middle click | Copy, copy, pin. On macOS each is "action + then quit capture", and all three default to quitting capture after the action | [docs] [changelog] [observed macOS 2.11.3] |
| Wheel adjusts stroke size | On | [changelog] |
| Disable mouse scrolling | Off (macOS) | [observed macOS 2.11.3] |
| Ignore simulated "copy" commands from other programs | On | [changelog] [observed macOS 2.11.3] |
| Sound effect file | Bundled sound; another `.wav` can be chosen (macOS) | [observed macOS 2.11.3] |
| Play sound on copy to clipboard / on quick save | Off / off (macOS) | [observed macOS 2.11.3] |
| Default annotation | — (Pro) | [changelog] |
| Block a single Win key press during capture | Windows only | [changelog] |

Whether "Disable mouse scrolling" is the same switch as "Wheel adjusts stroke size" [to verify].

### Pin

| Option | Default | Source |
|---|---|---|
| Max recoverable closed pins | 1. When the limit is reached, the oldest closed pin is destroyed | [docs] [observed macOS 2.11.3] |
| Max width for text-to-pin | 600 px (macOS) | [docs] [observed macOS 2.11.3] |
| HTML forced wrapping | [to verify] | [docs] |
| Turn file paths into pins | On [docs]. On macOS off: the option "Never pin file paths" is on by default [observed macOS 2.11.3] | [docs] [observed macOS 2.11.3] |
| Smooth scaling | On; also per pin | [docs] [observed macOS 2.11.3] |
| Window shadow | On (macOS); also per pin, in its context menu | [observed macOS 2.11.3] |
| Default background mode | — (Pro) | [docs] |
| Snap distance | 20 × DPI scale factor | [docs] |
| Disable edge resizing | Off | [docs] |
| Include the active pin when multi-selecting | Off | [docs] |
| Custom mouse actions | Double-click closes, Shift + double-click thumbnail, middle click resets. Full macOS default list in 03, 3.3 | [docs] [observed macOS 2.11.3] |
| Auto-download limit for web images | 20 MB | [docs] |
| Default opacity | 100% (range 10–100) (macOS) | [changelog] [observed macOS 2.11.3] |
| Max pin size | 12000 (range 100–100000) (macOS) | [changelog] [observed macOS 2.11.3] |
| Thumbnail size | 50 × 50, each side 1–500 (macOS) | [changelog] [observed macOS 2.11.3] |
| Zoom at the mouse pointer | On (macOS); when off, zooms towards the top-left corner | [changelog] [observed macOS 2.11.3] |
| Reset also applies to thumbnails | On (macOS) | [changelog] [observed macOS 2.11.3] |
| Keep the original pin on drag and drop | Off; when off the original is hidden | [changelog] [observed macOS 2.11.3] |
| Flash when switching groups | On (macOS) | [changelog] [observed macOS 2.11.3] |
| Translucent when flashing | On (macOS) | [observed macOS 2.11.3] |
| Hide all pins if you pin while any pin is flashing | Off (macOS) | [changelog] [observed macOS 2.11.3] |
| Show mnemonics in the context menu | [to verify] | [changelog] |
| Always ignore HTML formats | Off | [changelog] [observed macOS 2.11.3] |
| Text to image (switch, page margin) | On; page margin 10 px (macOS) | [changelog] [observed macOS 2.11.3] |
| Text-to-image font, background and text colors | System font 13; colors from color pickers with a live preview; observed text pins have a white background (macOS) | [observed macOS 2.11.3] |
| Pins from a capture use the capture position | On (macOS); when off, at the center of the primary screen | [changelog] [observed macOS 2.11.3] |
| Activate after pinning (take keyboard focus) | On (macOS) | [changelog] [observed macOS 2.11.3] |
| New pin flashes its border | On (macOS) | [observed macOS 2.11.3] |
| Confirm on closing / destroying multiple pins | On / on (macOS) | [changelog] [observed macOS 2.11.3] |
| Pin on all virtual desktops | macOS; default on | [changelog] [observed macOS 2.11.3] |
| Auto backup | On (macOS; on the General page) | [changelog] [observed macOS 2.11.3] |

### Output

| Option | Description | Source |
|---|---|---|
| Auto save | Save a copy of every successful capture into a given folder. macOS default: off; the default path would be Pictures, with the same name template | [docs] [observed macOS 2.11.3] |
| Quick save folder | macOS default: the Desktop, with the same name template; buttons open the folder and change it. "Quick save: show notification" defaults to on | [docs] [observed macOS 2.11.3] |
| File name template | macOS default for manual save: `<Product>_$yyyy-MM-dd_HH-mm-ss$.png` (product name, then a date pattern between `$…$`, then `.png`), with a live preview; a "Naming rules" button opens the list of variables | [changelog] [observed macOS 2.11.3] |
| Remember last used image extension | macOS default: on | [observed macOS 2.11.3] |
| Image quality | −1 automatic, 0 lowest (small files), 100 highest (uncompressed, very large files); affects saved files only, not images copied to the clipboard. macOS default: −1 | [docs] [observed macOS 2.11.3] |
| Send to other programs / system share | Hand the capture to an external program through a custom command; on Windows 10 and later the system share can be used (Pro) | [docs] |
| Remove useless alpha channel automatically | When saving, drop alpha if there are no translucent pixels, to reduce size; default on | [docs] |
| Write software metadata | Default on (Pro can turn it off) | [docs] |
| Also copy as file when copying an image | Put both the image and a file reference on the clipboard, so it can be pasted straight into the file manager (Pro) | [docs] |
| Save with shadow / border | Pro | [docs] |
| Uppercase HEX colors | macOS default off; on macOS this option is on the Interface / Magnifier page | [docs] [observed macOS 2.11.3] |
| Sounds and notifications | macOS defaults: sound on copy off, sound on quick save off, quick save notification on | [observed] [observed macOS 2.11.3] |

### Control

Global hotkey list, tray icon mouse actions, hot corners, allowing simple keys as global hotkeys, double-press interval (default 400 ms). See 04.

On macOS the Control page has three sub-pages: Global Hotkeys (defaults in 04, 4.2), In-App Shortcuts (a "Key Bindings" button and the non-editable "Send to printer" ⌘P row) and Mouse (pin operations, defaults in 03, 3.3). [observed macOS 2.11.3]

### Performance

| Option | Description | Source |
|---|---|---|
| GPU acceleration | Disabled / enabled / auto, default auto; used to draw mosaic, blur, shadows and similar effects. On Windows the reference product crashed with some graphics drivers, so auto mode does not enable it for those cards | [docs] |
| Process priority | Windows only | [docs] |

## 5.2 Config file

- The reference product keeps all settings in one INI file, grouped by feature. Advanced options not exposed in the UI are set by editing it by hand, which must be done while the app is not running. [docs]
- On macOS it is in a dedicated hidden folder in the user's home folder (by default; the location can be changed from the General page). The history folder and the log file are in the same folder. [observed] [observed macOS 2.11.3]
- Only values that differ from the defaults are written. [observed] (a config file where only the language and capture hotkey were changed had just a few lines)

[decision] Setting keys added for the features above, with their defaults: `detectElements` false, `maxHistoryRecords` 20 (0 turns history off), `playSoundOnCopy` false, `playSoundOnQuickSave` false, `quickSaveNotification` true, `thumbnailSize` 50, `pinSnapDistance` 20, `pinFlashOnGroupSwitch` true, `pinKeepOriginalOnDrop` false, `hotCorners` {}, `hotCornersEnabled` true, `checkForUpdates` true. Start at login is kept by the operating system, not in the file.

[decision] Windows: setting keys added for pins, with their defaults: `pinBackgroundMode` `"pseudoTransparent"` (`transparent`, `pseudoTransparent`, `darkCheckerboard`, `lightCheckerboard`; for new pins with transparency), `pinIgnoreHtml` false. Windows also reads `pinSnapDistance` (0–200, in logical units; 0 turns snapping off), `pinFlashOnGroupSwitch` and `pinKeepOriginalOnDrop` with the meaning and defaults above. The other platform ignores keys it does not know and keeps them when it rewrites the file.

[decision] Windows: `pinShadow`, `pinUseCapturePosition`, `textToImage` and `neverPinFilePaths` act as described in 03, 3.9, and have rows on the Pins page of the preferences window. `pinOnAllSpaces` is read on Windows too: on (the default), pins show on every virtual desktop; off, each new pin is fixed to the desktop it is made on (03, 3.9).

[decision] Windows: the sound for `playSoundOnCopy` and `playSoundOnQuickSave` is the system's default sound, as the user has set it up in the system's sound settings (no sound when that is "none"). No sound file is shipped. `playSoundOnCopy` covers a capture copied to the clipboard, not an image copied from a pin. After a quick save (from a capture or a pin) the notification shows the saved path, and clicking it shows the file in its folder; a quick save that fails is always reported, whatever `quickSaveNotification` says.

[decision] Windows: keys of version 0.4.1 and before that are no longer read, because one behavior suits everybody or nobody was found to need the other: `soundFile`, `crossLinesDisabled`, `wheelChangesStrokeWidth`, `blockWinKey`, `detectConservativeProcesses`, `pinEdgeResize`, `pinDuplicateCheck`, `pinMultiSelectIncludesActive`, `pinConfirmCloseMultiple`, `pinConfirmDestroyMultiple`, and the hotkeys `pasteAsImage` and `pasteAsText`. A file that has them keeps them, like any key a build does not know.

[decision] Windows: setting keys added for the capture screen, with their defaults: `detectExcludeProcesses` `[]` (a list of program file names such as `"app.exe"`; 01 section 1.13). `confirmOnEscape`, `showAnchors`, `selectionBorderWidth` and `colorFormats` are honored as 01 section 1.13 describes. In the preferences window a list of texts is one line, its entries separated by commas.

[decision] ScreenShotX uses a versioned JSON config file with the same schema on both platforms. On macOS it lives in `~/Library/Application Support/ScreenShotX/`, on Windows in `%APPDATA%\ScreenShotX\`; a portable mode (config in the program folder) is an option on Windows.

## 5.3 File output

- Formats: PNG, JPEG, WebP. [changelog] Full format list of the save dialog [to verify].
- The file name template supports variables: date and time, active window title, etc.; characters in the title that cannot be used in file names are filtered out. [changelog] Default template on macOS: `<Product>_$yyyy-MM-dd_HH-mm-ss$.png`, with the date pattern between `$…$`. [observed macOS 2.11.3] Full list of variables [to verify].
- The auto save and quick save folders also support variables and can be split into folders by date (Pro); environment variables and relative paths are supported. [changelog] Default folders on macOS: quick save on the Desktop, auto save in Pictures. [observed macOS 2.11.3]
- Manual save also applies the template to the file name, but the extension follows the format chosen at the last manual save. [changelog] On macOS this is the option "remember last used image extension", default on. [observed macOS 2.11.3]
- [decision] A picture that could not be written to its file is always reported, whether it was saved by hand, by quick save, automatically or by a command. A click on the message asks for another place to save it. Implemented on Windows; on macOS not yet for every way of saving, and without the click.
- While the save dialog is open, the capture / pin windows can optionally be hidden. [changelog] Pro
- macOS: saved PNG / WebP colors must match what is seen on screen, with correct handling of display color profiles. [changelog] (mentions a color shift bug)
- The reference product writes metadata into captures for iCloud categorization. [changelog] (platform not stated) On macOS ScreenShotX writes metadata that the system recognizes as "screenshot". [decision] Exact fields to be decided.

## 5.4 Clipboard output

- Copying an image writes a bitmap; when the capture has transparency (such as rounded corners), alpha is kept. [to verify]
- Windows: optionally write the clipboard in the legacy bitmap format, for compatibility with the few programs that do not accept images with an alpha channel, at the cost of transparency; in this format the DPI must be written correctly. [changelog]
- Content the app itself writes to the clipboard must not be mishandled by its own "pin duplicate check" or clipboard monitoring. [decision]
- Copying a color value writes text.
- When a pin was made from text, the original text can be copied back.

## 5.5 Config file format

[decision] This is the one format both platforms read and write. The file is `settings.json`, UTF-8, a single flat JSON object. Both platforms implement it as written here. macOS still reads the form its first builds wrote for hotkeys (an object with a key code) and rewrites it as text on the next save.

Rules:

- `version` is always written; it is 1. A file with a higher number keeps it when it is rewritten. [decision]
- A missing key takes its default. A value of the wrong type or out of range takes its default or is clamped; it never makes the whole file unreadable.
- A writer may leave out values that equal the default.
- Keys a platform does not know or does not implement yet are kept as they are when that platform rewrites the file. A file can then move between platforms and versions without losing settings.
- A file that cannot be parsed is reported and left alone, never replaced with defaults. If the file cannot be written, the user is told.
- Windows: the file may contain comments and trailing commas (a rewrite by the app does not keep the comments), and a change made to it while the app is running takes effect without a restart. [decision]
- [decision] Windows: no setting is lost because somebody else has the file.
  - A file that another program holds, or that is empty or half written, is tried again for a moment. If it still cannot be read, the user is told, at the start of the app as well, and the settings in effect stay (at the start: the defaults). It is not written to until it can be read. One that is only held is tried again every few seconds, without telling the user again.
  - A save first reads the file. What somebody changed in it since the app last read or wrote it is taken over; a setting that both changed takes the app's newer value. When an edited file is read, a change of this run that could not be saved before stays in effect and is part of the next save.
  - Hotkeys and hot corners count one by one in this.
  - Deleting the file while the app is running changes nothing; the next save writes it again.

Keys and defaults:

| Key | Default | Meaning |
|---|---|---|
| `version` | `1` | Format version |
| `detectWindows` | `true` | Highlight the window under the pointer |
| `detectElements` | `false` | Also detect UI elements inside windows |
| `captureCursor` | `false` | Show the captured pointer layer by default |
| `cancelOnDeactivate` | `true` | Cancel the capture when another program is activated |
| `confirmOnEscape` | `false` | Ask before Esc discards annotations |
| `selectionBorderWidth` | `2` | 1–10 |
| `showAnchors` | `true` | |
| `showKeyTips` | `true` | The key hints on the capture screen |
| `maxHistoryRecords` | `20` | 0–1000, capture history |
| `maxHistoryAreas` | `8` | 1–100, regions remembered for `R` |
| `playSoundOnCopy` | `false` | Play a sound when a capture is copied to the clipboard |
| `playSoundOnQuickSave` | `false` | Play a sound after a quick save |
| `crossLinesOnStart` | `false` | Show the auxiliary cross lines when a capture starts (01 section 1.13). [decision] Used on Windows only so far |
| `regionPresets` | `[]` | Named region sizes: a list of `{ "name": "…", "width": W, "height": H }`. Managed from the capture screen (01 section 1.13). [decision] Used on Windows only so far, where the sizes are physical pixels |
| `enterAction` | `"copy"` | What Enter does in capture: `copy`, `pin`, `save`, `quickSave`, `none` |
| `doubleClickAction` | `"copy"` | Left double-click inside the selection, same values |
| `middleClickAction` | `"pin"` | Middle click inside the selection, same values |
| `colorFormats` | `["rgb", "hex"]` | The formats Shift cycles through in the magnifier |
| `uppercaseHex` | `false` | |
| `omitHexHash` | `false` | |
| `pinShadow` | `true` | |
| `pinDefaultOpacity` | `100` | Percent, 10–100 |
| `pinUseCapturePosition` | `true` | |
| `pinZoomAtPointer` | `true` | |
| `pinSmoothScaling` | `true` | |
| `pinOnAllSpaces` | `true` | On Windows: off fixes new pins to one virtual desktop |
| `pinActivateOnCreate` | `true` | |
| `maxRecoverableClosedPins` | `1` | 0–100 |
| `thumbnailSize` | `50` | 1–500, in logical units |
| `textToImage` | `true` | Pin copied text as an image |
| `neverPinFilePaths` | `true` | |
| `textPinMargin` | `10` | 0–200 |
| `textPinMaxWidth` | `600` | 50–10000 |
| `textPinFontSize` | `13` | 6–200 |
| `autoBackup` | `true` | |
| `imageQuality` | `-1` | -1 lets the encoder choose, otherwise 0–100 |
| `fileNameTemplate` | `"ScreenShotX_$yyyy-MM-dd_HH-mm-ss$.png"` | See below |
| `quickSaveFolder` | `"~/Desktop"` | See below |
| `quickSaveNotification` | `true` | Show a notification with the saved path after a quick save |
| `autoSave` | `false` | Save every successful capture as well |
| `autoSaveFolder` | `"~/Pictures"` | |
| `rememberLastExtension` | `true` | |
| `lastExtension` | `"png"` | |
| `hotkeys` | see below | Global hotkeys |
| `hotkeysEnabled` | `true` | |
| `allowSimpleHotkeys` | `false` | Allow plain letters and the like as global hotkeys |
| `hotCorners` | `{}` | Corner name (`topLeft`, `topRight`, `bottomLeft`, `bottomRight`) to a command line, see 04, 4.7 |
| `hotCornersEnabled` | `true` | |
| `checkForUpdates` | `true` | The daily update check, see 06, 6.7 |
| `language` | `"system"` | Interface language: `system`, `en` or `zh-Hans`. See 5.7. [decision] |

Hotkeys:

```json
"hotkeys": {
  "capture": "F1",
  "captureAndCopy": "Mod+F1",
  "customCapture": "Shift+F1",
  "pin": "F3",
  "togglePins": "Shift+F3",
  "toggleClickThrough": ""
}
```

- A hotkey is text: zero or more modifiers and one key, joined with `+`, case-insensitive. An empty string means "not set". An action missing from the object takes its default. The full list of actions is in 04 section 4.7.
- Modifiers: `Mod` (⌘ on macOS, Ctrl on Windows), `Ctrl` (⌃ on macOS; the same key as `Mod` on Windows), `Alt` (⌥ on macOS), `Shift`, `Meta` (the Windows key; the same key as `Mod` on macOS). Writers use `Mod` for the primary modifier, so a file means the same thing on both platforms.
- Keys: `A`–`Z`, `0`–`9`, `F1`–`F24`, `PrintScreen`, `Space`, `Tab`, `Enter`, `Esc`, `Backspace`, `Delete`, `Insert`, `Home`, `End`, `PageUp`, `PageDown`, `Left`, `Right`, `Up`, `Down`, `Pause`, `Plus` (numeric keypad), and the punctuation keys `` , . / ; ' [ ] \ - = ` ``. On macOS a name stands for the physical key that carries it on a US keyboard. On Windows letters and digits stand for the key that carries them in the keyboard layout in use, so `A` on a French keyboard is the key labelled A; the punctuation names stand for the system's key codes, which are named after the US layout, and the key may be labelled differently in another one (`;` is the key labelled Ü on a German keyboard). The preferences window finds the right name when the key is pressed. [decision]
- A hotkey a platform cannot register (a key it does not have) is kept in the file and reported, not removed.

Folders: `~` at the start stands for the user's home folder. On Windows environment variables such as `%USERPROFILE%` are expanded too, and `~/Desktop` and `~/Pictures` (including subdirectories beneath them, such as `~/Desktop/Shots`) follow the system's known-folder locations when Windows or OneDrive has moved them. [decision] A folder that does not exist is created when first used.

File name template:

- Text between two `$` is a date pattern: `yyyy` `yy` year, `MM` `M` month, `dd` `d` day, `HH` `H` hour (24 h), `mm` `m` minute, `ss` `s` second, `SSS` millisecond. Any other character in the pattern stands for itself. A `$` without a partner is ordinary text.
- `%title%` is the title of the window that was active when the capture started, with characters that cannot be used in a file name removed and at most 120 characters kept.
- The template includes the extension, and the extension chooses the format. Without a known extension `.png` is added and the file is written as PNG. Characters that cannot be used in a file name are removed from the whole name, not only from the title.
- When a file of that name exists, ` (2)`, ` (3)` … is added before the extension.

## 5.6 The preferences window on Windows

[decision] Windows only, until it is brought in line with section 5.1.

- A change applies and is saved as it is made: there is no OK and no Cancel. A switch or a list applies at once; a text or number applies when its field is left, on Enter, or when the window closes, and Esc takes back what was typed. Esc outside a field closes the window. (Until version 0.4 the window had OK and Cancel. Nothing in it needs two settings to change together: a shortcut set while shortcuts are off simply waits, and a hot corner's command is chosen from a list and so cannot be wrong.)
- Only the setting that was changed is written, so an edit made to the file while the window is open is not undone; the window shows such an edit as soon as it is read. Whatever is in the file but not in the window is kept.
- Five pages, chosen in a navigation pane with an icon for each: General (language and startup, updates, files), Capture, Pins, Saving, Shortcuts (global shortcuts and hot corners). The pane folds to its icons when the window is narrow. Settings are grouped under headings, one row each, with the control at the right (on a narrow window, under its label). Rows that few people need are folded under "More options" at the end of the page. A setting that is not implemented on Windows does not appear. The window follows the system's light, dark and high-contrast themes.
- Settings that answer one question are one row: "Highlight under the pointer" (windows, their parts, nothing) is `detectWindows` with `detectElements`; "Hex colors" (four examples to choose from) is `uppercaseHex` with `omitHexHash`; "Copied text" (with its formatting, plain, not pinned) is `textToImage` with `pinIgnoreHtml`; "Start with Windows" is off, on, or on as administrator.
- "Restore this page's defaults" sets the settings of the page in view back at once. The message that says so has an "Undo", which works until the page is left. Starting with Windows is not touched by it.
- There is one window at most; the `preferences` command brings an existing one to the front. While the app runs, the window opens where it was last closed and on the page it showed.
- A number outside its range is brought into the range. A number field that does not hold a number goes back to what it held. An emptied folder or file name template means the default. Under the file name template the window shows the name the next file would get.
- `imageQuality` applies to JPEG files written by save, quick save and automatic saving: 0–100 is the encoder's quality, −1 leaves it to the encoder. PNG and BMP lose nothing and ignore it; so do the clipboard and the pin backups. The window offers automatic, 95, 85 and 70, and shows any other value the file holds as a choice of its own.
- With `rememberLastExtension` on, the save dialog starts with the format of the last manual save (`lastExtension`: `png`, `jpg` or `bmp`) instead of the file name template's extension, and a save in another of these formats becomes the new `lastExtension`. Quick save and automatic saving always follow the template.
- `autoBackup` is read when the app starts. Off: pins are neither written to disk nor restored at the next start, and files of pins that are already on disk are left as they are (they come back when the setting is turned on again).
- The General page has buttons that open the config file in a text editor, show it in its folder, and open the log.
- When a change cannot be saved (the file is read-only or its folder needs administrator rights, another program holds it, or what is in it is not valid), a message at the top of the window says so, names the reason, and stays until a save succeeds: the changes hold until the app exits. Nothing is lost silently (section 5.2, and 06, 6.4).
- A shortcut field shows the shortcut as key caps, or "Not set". Its edit button opens a dialog that records the next combination pressed (Ctrl, Alt, Shift and the Windows key with any key the config file can name; Esc, Enter and Tab alone keep their meaning in the dialog), with Save, Clear and Cancel. While the dialog is open the app's own shortcuts are off, so the combination reaches it. A shortcut that two commands share, or that Windows or another program holds, says so beside its field. A value the field cannot show as a shortcut is shown as written.
- Each hot corner has a list of commands to choose from. A command written into the file by hand that the list does not have is shown as an entry of its own and kept.
- "Start with Windows" is not stored in the config file but registered with the system: it belongs to this machine and this copy of the program. The window shows the state the system has.
  - On: the program is listed in the current user's startup entries, and starts with the user's ordinary rights.
  - On, as administrator: the program is started at sign-in by a scheduled task of that user that runs with the highest rights the account has; the startup entry is removed, so the program is not started twice. Without this, global shortcuts do not respond while an elevated window is in front (06, 6.4).
  - Going to or from "as administrator" needs administrator rights itself, so the system asks for confirmation at that moment, and only then. If the user declines, nothing changes and a message says so. An account that is not an administrator cannot use the option and is told so.
  - The task starts the copy of the program that was running when it was set up. A copy that is moved afterwards shows the option as off again. A program that starts with administrator rights should sit in a folder that only administrators can write to; the app does not check this.

## 5.7 Interface language

[decision] Both platforms.

- The interface is available in English and Simplified Chinese. English is the source language; a text that has no translation is shown in English.
- The `language` setting chooses it. `system` (the default) follows the operating system: the first preferred language of the user that ScreenShotX has is used, and English when none is. Simplified Chinese is `zh-Hans`, and also `zh-CN`, `zh-SG` and a bare `zh`; Traditional Chinese (`zh-Hant`, `zh-TW`, `zh-HK`, `zh-MO`) is not Simplified Chinese and falls through to the next preferred language.
- A value the platform does not know (a language added by a newer version, for example) behaves as `system` and is kept in the file as it is.
- The setting is in the General page of the settings window, as a list: "System" (which names the language it resolves to), "English", "简体中文". Each language is named in its own language.
- A change takes effect without a restart, as soon as the setting is applied (at once in the settings window, or when the file is edited while the app runs). Windows that are open, the tray or menu bar menu, toolbars, tooltips, hints and messages all show the new language from then on.
- Not translated: the command line (its help and its messages), the log, the keys and values of the config file, file name templates, and the names of keys (`Esc`, `Tab`, `Space` stay as they are). Dialogs that the operating system provides (file panels, the print panel, permission prompts) follow the operating system's language, not this setting.
- [decision] Windows: what a pin shows is never translated. Generated pin content (a colour card's values, a text pin, annotations) is part of the picture, and has no words of the interface in it.
- [decision] Windows: a menu that is open when the language changes keeps its wording until it closes; it is built anew the next time it opens. The same holds for a message box or question that is up (the update offer, a confirmation, the name of a pin group) and for a notice already on screen (a hint, a notification): the next one is in the new language.
- [decision] Windows: "System" in the list names the language as the system's preferences resolve it when the window opens or the language changes.

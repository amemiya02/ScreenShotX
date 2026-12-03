# macOS manual test pass

The capture screen needs a person at the keyboard: it takes over the display and the input devices, and the app needs the screen recording permission, which only the user can grant. Most of sections 1 to 5 and parts of 8 were run on the development Mac with scripted input and passed; see the status section of [macos.md](macos.md) for what exactly. Section 6 (displays) and the items that need real hardware, a person or a permission have not been run: a trackpad, an input method, a second display, real function keys, the Accessibility permission. Work through the list once by hand and note every item that fails.

## Before you start

1. Stop any automation that is using the screen.
2. Quit any other screenshot tool that uses F1 and F3, so the two apps do not both react.
3. Build and start the app:
   ```
   cd macos
   Scripts/bundle.sh
   open build/ScreenShotX.app
   ```
4. A bracket-shaped icon appears in the menu bar. Hover it: the tooltip lists the hotkeys. If one says "unavailable", another app owns that key; change it under Settings… → Hotkeys.
5. On a Mac keyboard F1 and F3 are media keys unless "Use F1, F2, etc. keys as standard function keys" is on. Either hold Fn, or change the hotkeys.

## 1. Permission

- [ ] Press the capture hotkey. An alert explains the screen recording permission and offers to open System Settings. No capture screen appears.
- [ ] Turn the permission on for ScreenShotX, quit it from the menu, start it again.
- [ ] Press the capture hotkey. The screen freezes and dims, and other apps' windows are visible in the frozen picture (not just the desktop).

## 2. Choosing a region

- [ ] Before clicking, the window under the pointer is shown at full brightness with a border; moving the pointer changes which window.
- [ ] The magnifier follows the pointer and shows the pixels under it, the position and the color. Near the right and bottom edges of the screen it flips to the other side of the pointer.
- [ ] Click without dragging: the highlighted window becomes the region.
- [ ] Right click: the region is discarded. Right click again: the capture screen closes.
- [ ] Drag: a region appears with a size label above its top-left corner. Dragging from (300, 300) to (800, 600) reads `501 × 301 pt`.
- [ ] Hold Shift while dragging: the region is square.
- [ ] Drag a corner and an edge: the region resizes. Drag inside it: it moves and stops at the screen edges.
- [ ] Arrow keys move it by one point; ⌘ + arrow grows that edge; ⇧ + arrow shrinks it, never below one point.
- [ ] W A S D move the pointer by one pixel.
- [ ] ⌘A selects the current screen; ⌘A again selects all screens.
- [ ] After one successful capture, start another and press R: the previous region comes back.
- [ ] Esc closes the capture screen at any point, and the app that was in front is in front again.
- [ ] The pointer is a crosshair before a region is chosen; an arrow inside the chosen region and over the toolbar; resize arrows on the handles; a crosshair again outside the region.
- [ ] While dragging out a region, hold Space: the region moves instead of resizing; release Space and it resizes again.
- [ ] V copies the region's size as text, e.g. `501 × 301`.
- [ ] `` ` `` shows and hides the pointer as it was when the screen froze; with it shown, the copied picture includes the pointer.
- [ ] Tab switches to interface elements: buttons and fields inside the window under the pointer are highlighted instead of the whole window. Without the Accessibility permission, Tab closes the capture and explains how to grant it.

## 3. Output

- [ ] Return, ⌘C, the copy button and a double-click inside the region each copy the region. Paste into Preview (File → New from Clipboard): the picture matches the screen, is sharp, and has the size shown on the label times the display's scale factor.
- [ ] ⌘T, the pin button and a middle click each pin the region exactly where it was.
- [ ] ⌘S opens a save panel with a name from the template. Cancelling the panel returns to the capture screen. Saving writes the file.
- [ ] ⇧⌘S writes a file to the Desktop without asking.
- [ ] With the magnifier visible, C copies the color value; tapping Shift alone switches between RGB and HEX.
- [ ] From Terminal, `…/ScreenShotX capture --full -o clipboard` copies the whole screen without showing anything.
- [ ] `…/ScreenShotX capture --area 100 100 400 300 -o file:/tmp/test.png` writes a 400 × 300 pt image of that area.

## 4. Annotation

For each tool: pick it, draw inside the region, then copy and check the pasted picture shows the same thing as the screen did.

- [ ] Rectangle, ellipse (Shift: square, circle).
- [ ] Line, arrow (Shift: snaps to 45° steps). The arrow head keeps its size on a long arrow.
- [ ] Pencil, marker. The marker is translucent and text stays readable under it.
- [ ] Mosaic, blur. They hide what is underneath, in the right place.
- [ ] Text: click, type, press Return. Esc while typing ends the text but stays in the capture screen. A Chinese or Japanese input method works (Return confirms the composition first) and its candidate window sits next to the text, above the capture screen.
- [ ] The wheel and the keys 1 / 2 change the stroke size; the second bar shows the value.
- [ ] Color presets change the color of the next shape.
- [ ] ⌘Z undoes, ⇧⌘Z redoes; the toolbar arrows dim when there is nothing to undo or redo.
- [ ] Clicking the active tool again puts it away, and the region can be moved with the mouse again.
- [ ] Step number: each click places the next number. Eraser: a stroke over annotations shows the original picture again; undo brings them back.
- [ ] Tab switches rectangle / ellipse, line / arrow, mosaic / blur. T, B and E select text, pencil and eraser.
- [ ] Resting on a toolbar button highlights it and shows its name; the − and + buttons on the second bar change the size.
- [ ] While typing text, ⌘V pastes and ⌘A selects all of the text.
- [ ] ⌥C with a tool selected takes the color under the pointer as the pen color.
- [ ] Space hides the toolbar and shows it again.

## 5. Pins

- [ ] Copy some text anywhere, press the pin hotkey: a text pin appears in the middle of the screen.
- [ ] Copy `#1E90FF`, press the pin hotkey: a color card appears.
- [ ] Copy an image in Preview, press the pin hotkey: the image appears.
- [ ] Drag a pin. Scroll over it: it zooms around the pointer. ⌘ + scroll: opacity changes. Middle click: back to 100 % and opaque.
- [ ] Keys on the active pin: 1 / 2 rotate, 3 / 4 flip. After rotating and flipping, ⌘C and paste into Preview: the pasted picture matches what the pin shows.
- [ ] Right click: the context menu. Every item does what it says.
- [ ] Esc or a double-click closes a pin. Press the pin hotkey: the closed pin comes back. Close two pins: only the last one comes back (the limit is 1 by default).
- [ ] ⇧Esc destroys a pin; the pin hotkey does not bring it back (it pins the clipboard instead).
- [ ] The hide/show hotkey hides and shows all pins, and the app in front keeps the keyboard focus.
- [ ] Quit and restart: the pins that were open are back in the same place, size, rotation and opacity.
- [ ] Pins stay visible over a full-screen app and on every desktop.

- [ ] Space on a pin opens the toolbar below it. Draw, press Esc: the drawing stays on the pin, also after rotating it and after a restart.
- [ ] ⇧ + double-click shrinks the pin to a small square around the click; the same again restores it.
- [ ] Hold ⇧ while dragging a pin next to another pin or a screen edge: the edges line up.
- [ ] Pinch on a trackpad zooms the pin.
- [ ] Drag an image file from Finder onto a pin: the pin shows that image.
- [ ] Set a hotkey for "Toggle click-through", point at a pin and press it: clicks go through the pin to the window below. Press it again over the pin: the pin takes clicks again.
- [ ] Menu → Pin Groups → Create New Group…: the pins disappear and the new group is empty. Switch back: they return, in the same stacking order. "Move to Group" in a pin's menu moves it.

## 6. Displays

- [ ] With a second display at a different scale factor: a capture freezes both; a region can span both; the copied picture is seamless and sharp.
- [ ] Plug or unplug a display while the app is running, then capture: still sharp and correctly placed, without restarting the app.
- [ ] With a full-screen app in front: the hotkey still starts a capture and the keyboard works in it.

## 7. Timing

- [ ] Choose "Open Log" from the menu. Each capture logs `Capture ready [N ms]`. On the built-in display the target is a median at or below 80 ms and a 90th percentile at or below 150 ms (spec 06, 6.1).

## 8. Everything else

- [ ] `,` during a capture shows the previous capture with its region and annotations; `.` goes forward again and finally back to the live screen. "Clear Capture History" in the menu empties it.
- [ ] Menu → Whiteboard: a white screen with the pencil. Space shows the toolbar. One Esc shows a hint; a second Esc closes.
- [ ] The text recognition button on the capture toolbar copies the text in the region; a QR code in the region gives its content.
- [ ] ⇧⌘S during a capture: a notification shows the saved path, and clicking it reveals the file in Finder.
- [ ] ⌘P during a capture or on a pin opens the print panel.
- [ ] Menu → Custom Capture…: enter a position, a size and a delay; the capture starts after the delay with that region.
- [ ] Settings → General → hot corners: choose "Hide / show all pins" for a corner and rest the pointer there; the pins hide. Move away and back; they show.
- [ ] Settings → General → Open at login: the app appears under System Settings → General → Login Items.
- [ ] Menu → Check for Updates… reports that the app is up to date when it is the newest release.
- [ ] With an older copy: Check for Updates… offers "Install and Restart"; choosing it downloads the release, the app quits and comes back as the new version with the pins in place. The menu shows "Install Version …" until then.
- [ ] The app's icon shows in Finder and in the notification.

## 9. Look

Run this on macOS 26 or later, and if possible once on an earlier version as well, where a blurred material takes the place of the glass.

- [ ] The annotation toolbar below a region is a rounded glass bar: what is behind it shows through, blurred. Its icons are sharp at 2x, and the active tool is highlighted in the accent color.
- [ ] With a tool active, the second bar (size, colors) sits right below the first, in the same style, and both stay inside the screen when the region touches the bottom or right edge.
- [ ] Resting on a button shows its name in a small glass tooltip above it; the tooltip is not cut off at the top of the screen.
- [ ] Clicks on the transparent space around the toolbar still reach the region below: a drag there moves or resizes the region.
- [ ] Space on a pin shows the same toolbar below the pin; clicking it does not take the keyboard from the pin.
- [ ] The size label, magnifier and key tips are dark rounded panels; keys in the tips are drawn as key caps.
- [ ] Copy, pin and save toasts fade in and out on a glass or blurred surface and do not take the keyboard.
- [ ] Settings… opens a window with a sidebar (General, Capture, Pins, Output, Hotkeys); each page is a grouped form, and recording a hotkey shows it as key caps.
- [ ] The shortcut list (menu → Shortcuts) can be searched and shows the keys as key caps; copying from it still gives the plain text.
- [ ] In dark and in light appearance, every text in the settings window, the toolbar tooltip and the toasts is readable.

## 10. Interface language

- [ ] With the system language set to Chinese (Simplified) and the setting "Language" at "System", the menu, the settings window, the toolbar tooltips, the toasts, the alerts and the shortcut list are in Chinese. With the system in English they are in English.
- [ ] Settings → General → Language lists "System (…)" naming the language it stands for, "English" and "简体中文".
- [ ] Switch from English to 简体中文 while the settings window is open: the settings window, the menu-bar menu and the status item tooltip change at once, without a restart.
- [ ] Start a capture after switching: the toolbar tooltips, the key tips and the notices are in the new language. Do the same on an open pin's toolbar.
- [ ] Switch back to English: everything changes back, and `settings.json` holds `"language": "en"`.
- [ ] Write `"language": "fr"` into `settings.json` by hand: the app uses the system language, the picker shows the unknown value, and the value is kept when other settings are changed.
- [ ] File names from the template, color values and the command line's output stay the same in either language.

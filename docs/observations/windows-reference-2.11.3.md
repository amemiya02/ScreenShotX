# Reference product 2.11.3 on Windows: observations

First-hand observations of the reference product's free edition 2.11.3, made by running it as an ordinary user. Windows 11, one 1920 × 1080 screen at 100 % scale, default settings. Values were measured from screenshots; the screenshots themselves are not kept in the repository.

Only the state right after the trigger was observed. Everything after a selection has been dragged out (toolbar, magnifier while dragging, anchors hidden on small selections) is still [to verify].

## Capture screen, initial state

- Right after the trigger the top-level window under the pointer is highlighted as a pending selection: the original picture inside the window's area, a dark mask outside. There is no stage where the whole screen is dark.
- The mask is black at about 55 % opacity (pixels drop to about 45 % of their brightness).
- The highlighted area is the window's visible area: a maximized window gives 1920 × 1032, without the taskbar.

## Selection border and anchors

- The border is a solid 3-pixel line, color `#2080F0`, drawn outside the selection so it covers none of its pixels.
- The eight anchors are circles about 9 to 10 pixels across, filled with the border color, with a 1-pixel white ring; their centers sit on the middle of the border line.
- A pending selection from automatic highlighting shows the border and anchors too.

## Size label

- The text is `width × height px`, for example `1920 × 1032 px`.
- When there is no room above the selection (it touches the top of the screen), the label sits below the selection's bottom-left corner. Its place when there is room above was not observed. [to verify]

## Magnifier

- Shown in the initial state without pressing Alt, below and to the right of the pointer; its top-left corner is offset from the pointer by about (9, 21) pixels.
- The upper part is the enlarged picture: 25 × 17 source pixels, each drawn 7 × 7, inside a 1-pixel white frame, 177 × 121 pixels in all.
- Two translucent lines, one horizontal and one vertical, each one enlarged pixel wide, in the border color at about 35 % opacity; the pixel in the middle is boxed.
- The lower part has a near-black translucent background as wide as the picture. From top to bottom: the coordinates as `(1000 , 600)`; a swatch with a white edge and the color value as `108, 108, 108`; two lines of hints (C copies the color, Shift switches between RGB and HEX).
- The coordinates are the pointer's position in physical pixels of the screen.

## Key hints panel

- In the bottom-left corner of the screen, near-black translucent background, 1-pixel gray outline.
- Each row has keys drawn as keycaps on the left and a description on the right. The six rows in the initial state: W A S D move the pointer 1 pixel; Tab switches between window and element detection; `Mod+A` selects the current screen or all screens; R / Shift+R reuse an earlier capture region; `,` / `.` replay the capture history; `` ` `` / `!` show or hide the captured pointer.
- The panel covers the size label when both are in the same place.

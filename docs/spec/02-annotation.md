# 02 Annotation

Annotation is available in two places and behaves the same in both: on the selected image during capture, and on a pin that is already on screen.

## 2.1 Entering and leaving

- Capture: once the selection is set, the toolbar appears near it. Selecting any tool enters the editing state: mouse drag now draws annotations, the selection can still be adjusted with keys, and a right click outside the selection frames it again. [changelog] Whether the mouse can still drag the anchors [to verify]. On macOS the toolbar appears below the selection (see 2.6). [observed macOS 2.11.3]
- Pin: press Space or open the toolbar from the context menu. Esc first hides the toolbar; pressing it again closes the pin. [docs]
- Space: show / hide the toolbar (both places).
- Right click: finish the shape currently being drawn. Applies to every tool, including ending text input. [docs]

## 2.2 Tools

| Tool | Basic behavior | Holding Shift | Tier | Priority |
|---|---|---|---|---|
| Rectangle | Drag to draw a rectangle | Square | Free | P0 |
| Ellipse | Drag to draw an ellipse | Circle | Free | P0 |
| Polyline / arrow | Drag for a single straight line; multiple clicks for a polyline; Tab toggles between line and arrow | Constrain to horizontal / vertical / 45° | Free | P0 |
| Pencil | Freehand curve | Switch to a straight segment mid-stroke | Free | P0 |
| Marker | Translucent thick line; has its own opacity | Horizontal / vertical / 45° | Free | P1 |
| Mosaic | Brush or rectangle-fill mode | As pencil / rectangle | Free | P0 |
| Gaussian blur | Same as mosaic | Same | Free | P1 |
| Text | An input box appears where you click | — | Free | P0 |
| Eraser | Erases annotations to reveal the original image; brush or rectangle mode | As pencil / rectangle | Free | P1 |
| Step number | Click to place increasing numbers | — | Pro | P2 |
| Magnifier annotation | Circle an area and show it enlarged | — | Pro | P2 |
| Rounded rectangle | — | — | Pro | P2 |

Grouping on the toolbar and shortcuts: [changelog]

- Rectangle and ellipse share one button; line, polyline and arrow share one button; Tab toggles between the two shapes under the same button. On macOS, mosaic and blur also share one button. [observed macOS 2.11.3]
- `T` text, `B` pencil, `E` eraser; `Mod+1` / `2` / `3` switch the annotation shape.
- Pro can customize some of the in-app shortcuts.

Tool details: [changelog]

- Pencil: curves are smoothed automatically; the cursor shape reflects the current stroke size.
- Arrow: the arrowhead width does not change with the line length, only with the stroke size; there are several styles, including hollow.
- Mosaic / blur: strength is adjustable on its own; in rectangle-fill mode the wheel adjusts strength. On macOS the strength slider defaults to 12. [observed macOS 2.11.3]
- Mis-click protection: the extra annotation created by an accidental double-click is cancelled automatically.
- `Shift` + wheel: scale the selected rectangle or ellipse.
- Arrow keys: move the selected annotation; after a pin is rotated, arrow key directions still follow the screen.
- Polyline, pencil, mosaic and eraser strokes cannot be dragged as a whole once finished (this used to be supported, but was removed because it was too easy to trigger by accident).
- Pro: while adjusting a shape, hold `Mod` to scale around the center, hold Shift to keep proportions.
- Step number: the starting number can be changed; `+` / `-` adjust the current number; several groups can count independently. Pro

Pro extensions:

- Line styles: solid / dashed / dotted, for rectangle, ellipse, line, polyline, arrow and pencil.
- Marker, mosaic, blur and eraser gain an ellipse / circle fill shape.
- Arrows: double-headed, reversed, more arrow styles.
- Rotation: in the free edition only text can be rotated; in Pro everything except line-type shapes can be rotated.

## 2.3 Stroke size and color

- Stroke size: wheel, or `1` / `2`, or `[` / `]` (in the editing state).
- Pro: save 1–5 brush sizes, each adjustable with the wheel.
- Color: a row of preset swatches on the toolbar, plus a large current-color button that opens the full color dialog. On macOS: one large swatch showing the current color, with a small multi-color triangle in its corner that opens the full color dialog, followed by a 2 × 10 grid of preset swatches. [observed macOS 2.11.3]
  - Row 1: black, gray, dark red, red, orange, yellow, green, sky blue, blue, purple.
  - Row 2: white, light gray, brown, pink, gold, cream, lime, pale blue, slate blue, lavender.
  - Default color: red.
- Opacity: change Alpha (0–255) in the color dialog. The marker keeps its own opacity; all other tools share one. [docs]
- Pro: adjust opacity directly with the wheel over the large color button; drag swatches to reorder; remember the color per tool; custom palettes that can be exported and shared.

## 2.4 Text

- Drag the corners of the text box: change the font size.
- Drag the small dot above the text box: rotate.
- Hold Shift while dragging a corner: return to horizontal.
- Pro: text background fill; custom outline color and width.
- The font defaults to the interface font; no outline by default; italic is supported; the size can be picked from a drop-down or changed with the wheel. [changelog] On macOS the font and size drop-downs sit in the text tool's second bar (see 2.6), next to bold, italic and outline buttons. [observed macOS 2.11.3]
- Outlined text has a shadow; when the color is translucent, no outline shadow is drawn. [changelog]
- During input, Esc only ends the input. During input, middle click pastes. [changelog]
- Double-clicking an empty text box saves the capture directly. [changelog] An empty text box does not create an annotation. [decision]
- Input methods: composed input for Chinese, Japanese, Korean, Vietnamese and others must work, with the candidate window following the cursor. [changelog] (fixed several times there, so this is error-prone)
- When a pin has exactly one text annotation, its context menu can copy that text. [changelog]

## 2.5 Undo and re-editing

- `Mod+Z` undoes; on Windows `Ctrl+Y` redoes. Undo / redo cover changes such as move and rotate, not only additions. [docs] [changelog]
- On Windows `Ctrl+Shift+Z` clears all annotations; this cannot be undone. [docs]
- On macOS redo is `⌘⇧Z`. [changelog] So the docs do not say which key clears all annotations on macOS. [to verify]
- After redo, the tool for that shape is selected automatically and the shape enters editing. [changelog]
- Arrow size and font size are remembered across restarts; a newly created pin inherits the toolbar settings from the capture. [changelog] Whether stroke size and color are remembered too [to verify]; ScreenShotX remembers all of them. [decision]
- The free edition has no direct re-editing: to change a finished shape you can only undo until it disappears and then redo. [docs]
- A newly created shape stays selected by default so it can be adjusted right away (can be turned off). [docs]
- Pro re-editing:
  - With a tool selected, click an existing shape of the same type to keep editing it.
  - "Free select": any type.
  - Delete removes; `Mod+Shift+C` copies and `Mod+Shift+V` pastes shapes; hold `Mod` and drag to clone.

## 2.6 Toolbar

- Two parts: the top row holds tool and action buttons (undo, redo, close, pin, save, copy); when a tool is selected, its properties (stroke size, color, line style, etc.) open below.
- Layout on macOS: [observed macOS 2.11.3]
  - The toolbar appears below the selection, right-aligned with the selection's right edge, about 8 pt below it. A light rounded bar, about 32 pt high, with icon buttons about 32 pt apart.
  - Buttons, left to right: shape (rectangle / ellipse), line (polyline / arrow), pencil, marker, mosaic / blur, text, eraser, separator, undo, redo, separator, close, pin, save, copy.
  - A small red dot on a button's corner marks a control with a further choice behind it.
  - The selected tool gets the theme color as background with a white icon.
  - Selecting a tool opens a second bar directly below, left-aligned with the toolbar:

| Tool | Second bar, left to right |
|---|---|
| Shape | stroke size dot · filled mode · separator · rectangle · ellipse · separator · color |
| Line | stroke size dot · separator · line style drop-down · arrow on/off · separator · color |
| Mosaic / blur | brush mode · rectangle mode · separator · effect type · strength slider with value (default 12) |
| Text | bold · italic · outline · separator · font drop-down · size drop-down · separator · color |
| Eraser | brush mode · rectangle mode |

- Second bar for pencil and marker on macOS [to verify].
- The position follows the selection. When the selection is near a screen edge, the toolbar moves to the other side or inside the selection. [to verify] (the default position on macOS is observed, see above; edge behavior is not)
- Pro: the toolbar has an "output options" pop-up menu, which can be hidden. [docs]
- The toolbar and size label keep the same visual size across screens with different scale factors. [changelog]
- Preset swatches change only the color, not the current opacity. [changelog]
- The number of swatches can be customized. [changelog] Pro
- "Wheel adjusts stroke size" can be disabled. [changelog]
- When annotating a pin with the toolbar hidden, the context menu has "Show toolbar" and "Exit annotation". [changelog] "Show toolbar" is in the macOS free-edition pin context menu. [observed macOS 2.11.3]
- Pins in thumbnail mode can be annotated too. [changelog] Pro

## 2.7 ScreenShotX choices

- [decision] Re-editing is built into the data model from the start (each annotation is an addressable object), rather than relying on "undo then redo". Whether the UI exposes it depends on priority, but the model takes on no debt here.
- [decision] Annotation data is described in platform-independent JSON, with one schema shared by both platforms; capture history replay rebuilds annotations from it. The schema is in 2.8.

Windows, provisional until the reference product's toolbar has been observed there: [decision]

- Buttons, left to right: rectangle, ellipse, line, arrow, pencil, marker, mosaic, blur, text, step number, eraser; undo, redo; text recognition, scrolling capture (01 section 1.15); close, pin, save, copy. A thin line separates the four groups, so that close stands with the other ways to end the capture and not beside the tools. Of all buttons one is filled with the accent color: the one that does what Enter does (`enterAction`: copy, pin or save; pin, shown as a check mark, while a pin is annotated; scrolling capture after a command that asked for one). Its label names Enter as well. The selected tool, and an option that is on, has a neutral background and its icon in the accent color, a tool also a short accent line below it, so that it cannot be mistaken for that button; in high contrast both have the system's highlight colors. As on macOS, the button under the pointer is highlighted and after half a second a label with its name and shortcut appears under the toolbar (above it when there is no room); the cells of the second row have labels too, and the label of the size says what the number is. Shift + click on save is a quick save. Each shape has its own button, as on macOS; Tab switches between the two of a pair (rectangle / ellipse, line / arrow, mosaic / blur). `T`, `B` and `E` select text, pencil and eraser once a region exists.
- Position: below the selection, right-aligned with it; above the selection if there is no room below; inside the selection's bottom-right corner if there is no room above either. It never leaves the screen that holds the selection's bottom-right corner, and it is hidden while the selection is being dragged or resized.
- With a tool selected, dragging inside the selection draws; the selection's edges and anchors can still be dragged. Clicking the selected tool again leaves editing.
- The second row holds, for tools that paint, eight preset swatches and a round cell with the current color that opens the system color dialog for any other color; then the size as a number between − and + (the stroke width, or the font size for text); then, where the tool has them, the line style (solid, dashed, dotted: rectangle, ellipse, line, arrow, pencil), filled (rectangle, ellipse) and rounded corners (rectangle). The size also changes with the wheel, `1` / `2` and `[` / `]`. The color dialog has no opacity, so opacity cannot be chosen; mosaic and blur have no size. After the size, tools that paint have an opacity slider three cells wide (5 % to 100 % in steps of 5; it follows the pointer while the button is held, and the whole drag is one undo step); marker, eraser, mosaic and blur have a cell that switches between brush and rectangle; the text tool has bold, italic, outline and a cell that opens the system font dialog. As on macOS, the size is the strength for mosaic and blur in rectangle mode (2 to 60, default 12; in brush mode it is the width of the brush, and the strength keeps its value). `Alt+C` gives the selected tool the color under the pointer.
- Color, size, opacity, strength, line style, filled, rounded, the brush or rectangle mode and the text style are remembered per tool across restarts, as on macOS, and shared by the capture screen and pins. Sizes are kept in logical units and multiplied by the scale factor of the screen an annotation is drawn on.
- Polyline (2.2): a click without a drag with the line or arrow tool starts one, each further click adds a point, and a double click, a right click, Enter or choosing another tool ends it. An arrow polyline has its head at the last point. Shift constrains each segment to 45° steps. macOS does not have polylines yet.
- Step number and eraser as on macOS (below): a click places the next number, counting from the highest number present; the eraser is a freehand stroke that shows the unannotated picture again and is undone like any other annotation.
- Picking an annotation up again (2.5): rectangles, ellipses, straight lines and arrows, texts and step numbers can be picked up; freehand strokes, polylines, mosaic, blur, and whatever marker and eraser draw are not picked up by a plain press, which is too easy to do by accident while drawing; with Ctrl held, a press takes hold of the topmost annotation under the pointer whatever made it, with any tool selected or none. Strokes and polylines only move; rectangles of mosaic, blur, marker and eraser also have handles. Shift + wheel makes the annotation picked up a tenth larger or smaller per notch about its middle (a text changes its font size, a step number its circle). A shape just drawn stays picked up and shows handles (the corners and edge middles of a rectangle or ellipse, the two ends of a line or arrow); with a tool selected, a press on a handle resizes, a press on the picked-up shape or on another shape made with the selected tool moves it, and anything else draws a new shape. A rectangle or ellipse without a fill is taken hold of by its outline. Each move or resize is one undo step; so are arrow keys, size steps and Shift + wheel when several of the same kind follow each other on the same annotation. While a shape is picked up the arrow keys move it by one pixel instead of the selection (faster when held, 01 section 1.13), Delete removes it, and a change of color, size, line style, filled or rounded applies to it as well, as far as its kind has them. With the text tool, a double click on a text opens it for typing again; emptying it removes it. A right click first ends the shape being drawn, then lets go of the tool. The handles are never part of the picture.
- Double click (2.2, mis-click protection): what its first click drew is removed again and leaves no undo step. On the toolbar, and for drawing on the whiteboard, a double click is two clicks.
- The marker has a style of its own: yellow at 40 % opacity and 16 wide to start with (it was five times the stroke size before per-tool styles). In brush mode Shift keeps it straight; in rectangle mode it tints a box.
- Brush and rectangle modes (2.2): mosaic and blur start in rectangle mode, marker and eraser in brush mode, and each can be switched to the other; what is drawn already keeps its shape. Mosaic blocks are as large as the strength × the scale factor of the screen the mosaic is drawn on, and aligned to the origin of the whole desktop, so the same spot looks the same however it is drawn; the blur radius is half of that. Each annotation keeps the strength it was drawn with. (Before, both had a fixed strength: blocks of 10, radius 6.) macOS has rectangle mode only for mosaic and blur and brush mode only for marker and eraser.
- Freehand strokes (pencil, marker, eraser, brushed mosaic and blur) are drawn as a smooth curve: points closer than 2 pixels to the one before are left out of the drawing, the remaining points are the control points of quadratic curves that meet halfway between them. The data keeps every point as it was recorded. Holding Shift in the middle of a pencil stroke draws a straight piece from where it was pressed to the pointer; the stroke goes on freehand when it is released.
- Text is typed into a native edit box so that input methods work; a click outside it or a right click ends typing. While typing, `Mod+V`, `Mod+C`, `Mod+X`, `Mod+A` and `Mod+Z` act on the text, as on macOS, and the box shows the text in its font, bold and italic, on white or black, whichever its color can be read on. Text styles: bold, italic, an outline (the letters drawn once more all around in black or white, whichever stands out against the text color; no shadow) and any installed font; a text that is picked up follows the cells. Text has no background, shadow or per-character styling.

macOS: [decision]

- Annotation data is described in platform-independent JSON, with one schema shared by both platforms; capture history replay rebuilds annotations from it.
- Tools: rectangle, ellipse, arrow, line, pencil, marker, mosaic, blur, text, step number, eraser. Each has its own toolbar button; Tab switches between the two of a pair (rectangle / ellipse, line / arrow, mosaic / blur). Mosaic and blur work in rectangle mode only; the eraser in brush mode only. Polylines, the magnifier annotation, rounded rectangles, filled shapes, line styles and text styling (bold, italic, outline, font) are not implemented.
- Step number: a click places a filled circle with the next number, starting at 1 and counting from the highest number present. Its size follows the stroke size.
- Eraser: a stroke that shows the unannotated picture again. It is an annotation like any other, so undo brings back what it hid.
- The second bar shows the size value with − and + buttons and, for tools that paint, the color presets. The value is the stroke width, the font size for text, or the strength for mosaic and blur.
- A toolbar button under the pointer is highlighted, and after about half a second a label with its name and shortcut appears.
- Stroke size, color, font size and strength are remembered per tool across restarts and are shared by the capture screen and pins.
- Annotating a pin: Space or "Show toolbar" in the context menu opens the toolbar below the pin. Esc, Space or the toolbar's check mark ends annotation, and what was drawn then becomes part of the pin's image (together with its rotation and flips), so it survives restarts. Undo covers the current annotation session only. A pin in thumbnail mode cannot be annotated.
- While a text annotation is being typed, `Mod+V`, `Mod+C`, `Mod+X`, `Mod+A` and `Mod+Z` act on the text.

## 2.8 Annotation data

[decision] The shared format for a set of annotations, used wherever annotations are stored apart from the picture they belong to (capture history on both platforms). It is the format the macOS app has written since its first version; Windows reads and writes the same. One JSON document:

```json
{
  "version": 1,
  "annotations": [
    {
      "id": "6F1C2A9E-5B7D-4C1E-9A3F-2D8E4B6A0C11",
      "tool": "arrow",
      "style": {
        "color": { "red": 229, "green": 57, "blue": 53 },
        "opacity": 1,
        "lineWidth": 3,
        "fontSize": 18,
        "strength": 12
      },
      "points": [[40, 40], [240, 160]]
    }
  ]
}
```

- `version` is 1. A reader skips a document with a version it does not know.
- `annotations` is in drawing order: later ones are drawn over earlier ones.
- `id`: a UUID in upper case, unique within the document.
- `tool`: one of `rectangle`, `ellipse`, `line`, `arrow`, `pencil`, `marker`, `mosaic`, `blur`, `text`, `eraser`, `number`. A new value needs a new `version`, because a reader cannot draw a tool it does not know.
- `style`: `color` with `red`, `green`, `blue` from 0 to 255; `opacity` from 0 to 1; `lineWidth`; `fontSize` (text); `strength` (the side of a mosaic block, or twice the blur radius, in the document's units). All five are always written, whatever the tool.
- `points`: `[x, y]` pairs measured from the top-left corner of the picture the annotations belong to (the selection), x to the right and y down. Rectangle, ellipse, mosaic, blur: two opposite corners. Line and arrow: start and end, the arrow's head at the end. Pencil, marker, eraser: the points of the stroke. Text: the top-left corner of the text. Number: the centre of the circle.
- `text`: the text of a text annotation, lines separated by `\n`; the number of a step number, as digits. Left out for other tools.
- Units: lengths and coordinates are in the units of the platform that wrote the document: points on macOS, physical pixels on Windows. Documents are not exchanged between machines yet; when they are, a unit or scale field has to be added.
- A step number is drawn as a filled circle with radius max(9, 3 × `lineWidth` + 3) and its number in white, or black on a light color.

Additions made on Windows. Each is optional and left out at its default, so a document without them means the same as before, and a reader that does not know them still draws the shape, only plainer:

- `style.lineStyle`: `"dashed"` or `"dotted"`; solid when left out.
- `style.filled`: `true` for a rectangle or ellipse filled with its color; outlined when left out.
- `style.cornerRadius`: the corner radius of a rectangle when greater than 0.
- `line` and `arrow` with more than two `points` are polylines through all of them, the arrow's head at the last.
- `style.mode`: `"brush"` or `"rectangle"`, for `marker`, `eraser`, `mosaic` and `blur`, written only when it is not the tool's usual shape (brush for marker and eraser, rectangle for mosaic and blur). With `"brush"` the `points` are the whole stroke and `lineWidth` is the width of the brush; with `"rectangle"` they are two opposite corners. A reader that does not know the key takes the points the tool's usual way, which shows such an annotation wrongly (a brushed mosaic as the box between its first two points); a reader that knows it must honor it.
- `style.bold`, `style.italic`, `style.outline`: `true` for a text annotation drawn that way; plain when left out.
- `style.fontName`: the font family of a text annotation; the platform's standard font when left out or not installed.

Reading is lenient: unknown keys are ignored, and an annotation that cannot be used (unknown tool, no points) is skipped without failing the rest. Further additions follow the same rule: optional, with the old meaning when left out, and named here.

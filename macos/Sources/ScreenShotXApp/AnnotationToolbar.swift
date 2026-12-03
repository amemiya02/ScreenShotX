import AppKit
import ScreenShotXCore

/// The annotation toolbar: a row of tool and action buttons, and below it the
/// properties of the selected tool (spec 02, 2.6).
///
/// It draws into whatever view hosts it and reports what a point hits, so the
/// capture screen and pins share one implementation.
final class AnnotationToolbar {
    enum Action: Equatable {
        case tool(AnnotationTool)
        case undo, redo, cancel, done
        case output(CaptureRequest.Output)
        case color(PixelColor)
        case size(Int)
        /// Part of a bar that only swallows clicks.
        case none
    }

    struct Item {
        let symbol: String
        let action: Action
        let help: String
        static let separator = Item(symbol: "", action: .none, help: "")
        var isSeparator: Bool { symbol.isEmpty }
    }

    private static let tools: [Item] = [
        Item(symbol: "rectangle", action: .tool(.rectangle), help: "Rectangle"),
        Item(symbol: "circle", action: .tool(.ellipse), help: "Ellipse"),
        Item(symbol: "arrow.up.right", action: .tool(.arrow), help: "Arrow"),
        Item(symbol: "line.diagonal", action: .tool(.line), help: "Line"),
        Item(symbol: "pencil", action: .tool(.pencil), help: "Pencil (B)"),
        Item(symbol: "highlighter", action: .tool(.marker), help: "Marker"),
        Item(symbol: "checkerboard.rectangle", action: .tool(.mosaic), help: "Mosaic"),
        Item(symbol: "drop", action: .tool(.blur), help: "Blur"),
        Item(symbol: "textformat", action: .tool(.text), help: "Text (T)"),
        Item(symbol: "1.circle", action: .tool(.number), help: "Step number"),
        Item(symbol: "eraser", action: .tool(.eraser), help: "Eraser (E)"),
        .separator,
        Item(symbol: "arrow.uturn.backward", action: .undo, help: "Undo (⌘Z)"),
        Item(symbol: "arrow.uturn.forward", action: .redo, help: "Redo (⇧⌘Z)"),
        .separator,
    ]

    static let captureItems: [Item] =
        tools + [
            Item(symbol: "xmark", action: .cancel, help: "Cancel (Esc)"),
            Item(symbol: "text.viewfinder", action: .output(.ocr), help: "Copy recognized text"),
            Item(symbol: "pin", action: .output(.pin), help: "Pin to screen (⌘T)"),
            Item(symbol: "square.and.arrow.down", action: .output(.fileDialog), help: "Save (⌘S) · ⇧ click: quick save"),
            Item(symbol: "doc.on.doc", action: .output(.clipboard), help: "Copy (↩)"),
        ]

    static let pinItems: [Item] =
        tools + [
            Item(symbol: "square.and.arrow.down", action: .output(.fileDialog), help: "Save (⌘S)"),
            Item(symbol: "doc.on.doc", action: .output(.clipboard), help: "Copy (⌘C)"),
            Item(symbol: "checkmark", action: .done, help: "Done (Esc)"),
        ]

    static let buttonSize: CGFloat = 30
    static let separatorWidth: CGFloat = 9
    static let barHeight: CGFloat = 32
    static let paletteHeight: CGFloat = 28
    static let gap: CGFloat = 4

    let items: [Item]
    /// Asked for when the toolbar wants to be drawn again later (the tooltip
    /// appears after a short rest on a button).
    var needsRedraw: (() -> Void)?
    private var hits: [(rect: CGRect, action: Action, help: String)] = []
    /// The area covered by the bars as last drawn.
    private(set) var frame: CGRect = .null
    private var hoveredHelp = ""
    private var hoveredSince: TimeInterval = 0

    init(items: [Item]) {
        self.items = items
    }

    /// The space both bars need.
    var size: CGSize {
        let width = items.reduce(8) { $0 + ($1.isSeparator ? Self.separatorWidth : Self.buttonSize) }
        return CGSize(width: width, height: Self.barHeight + Self.gap + Self.paletteHeight)
    }

    func action(at point: CGPoint) -> Action? {
        hits.first { $0.rect.contains(point) }?.action
    }

    func contains(_ point: CGPoint) -> Bool { hits.contains { $0.rect.contains(point) } }

    /// Forgets the last drawn layout, for when the toolbar is not shown.
    func clear() {
        hits.removeAll()
        frame = .null
    }

    /// Draws the bars with their top-left corner at `origin`, in a flipped
    /// view. `pointer` is in the same coordinates; `limits` is the area the
    /// tooltip must stay inside.
    func draw(at origin: CGPoint, editor: AnnotationEditor, pointer: CGPoint?, limits: CGRect) {
        hits.removeAll()
        let bar = CGRect(x: origin.x, y: origin.y, width: size.width, height: Self.barHeight)
        frame = bar
        Self.fillBar(bar)
        var x = bar.minX + 4
        var hovered: (rect: CGRect, help: String)?
        for item in items {
            if item.isSeparator {
                NSColor(white: 0, alpha: 0.15).setFill()
                CGRect(x: x + Self.separatorWidth / 2, y: bar.minY + 8, width: 1, height: bar.height - 16).fill()
                x += Self.separatorWidth
                continue
            }
            let rect = CGRect(x: x, y: bar.minY + 1, width: Self.buttonSize, height: Self.barHeight - 2)
            x += Self.buttonSize
            var selected = false
            var enabled = true
            switch item.action {
            case .tool(let tool): selected = editor.tool == tool
            case .undo: enabled = editor.document.canUndo
            case .redo: enabled = editor.document.canRedo
            default: break
            }
            let isHovered = enabled && (pointer.map(rect.contains) ?? false)
            if isHovered { hovered = (rect, item.help) }
            if selected {
                Theme.accent.setFill()
                NSBezierPath(roundedRect: rect.insetBy(dx: 1, dy: 1), xRadius: 5, yRadius: 5).fill()
            } else if isHovered {
                NSColor(white: 0, alpha: 0.12).setFill()
                NSBezierPath(roundedRect: rect.insetBy(dx: 1, dy: 1), xRadius: 5, yRadius: 5).fill()
            }
            hits.append((rect, enabled ? item.action : .none, item.help))
            let configuration = NSImage.SymbolConfiguration(pointSize: 14, weight: isHovered ? .medium : .regular)
                .applying(.init(paletteColors: [selected ? .white : .black]))
            guard
                let symbol = NSImage(systemSymbolName: item.symbol, accessibilityDescription: item.help)?
                    .withSymbolConfiguration(configuration)
            else { continue }
            let symbolSize = symbol.size
            symbol.draw(
                in: CGRect(
                    x: rect.midX - symbolSize.width / 2, y: rect.midY - symbolSize.height / 2,
                    width: symbolSize.width, height: symbolSize.height),
                from: .zero, operation: .sourceOver, fraction: enabled ? (isHovered || selected ? 1 : 0.8) : 0.3,
                respectFlipped: true, hints: nil)
        }
        // The whole bar swallows clicks so they do not start a shape.
        hits.append((bar, .none, ""))
        if editor.tool != nil { drawPalette(below: bar, editor: editor, pointer: pointer) }
        drawTooltip(for: hovered, limits: limits)
    }

    private static func fillBar(_ rect: CGRect) {
        NSColor(white: 0.96, alpha: 0.97).setFill()
        NSBezierPath(roundedRect: rect, xRadius: 6, yRadius: 6).fill()
        NSColor(white: 0, alpha: 0.18).setStroke()
        let outline = NSBezierPath(roundedRect: rect.insetBy(dx: 0.5, dy: 0.5), xRadius: 6, yRadius: 6)
        outline.lineWidth = 1
        outline.stroke()
    }

    /// The second bar: the size of the active tool and the colour presets.
    private func drawPalette(below bar: CGRect, editor: AnnotationEditor, pointer: CGPoint?) {
        guard let tool = editor.tool else { return }
        let style = editor.currentStyle
        let swatch: CGFloat = 18
        let colors = tool.usesColor ? AnnotationPalette.colors : []
        let label: String
        switch tool {
        case .mosaic, .blur: label = "Strength \(Int(style.strength))"
        case .text: label = "Size \(Int(style.fontSize))"
        default: label = "Width \(Int(style.lineWidth))"
        }
        let attributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedDigitSystemFont(ofSize: 11, weight: .regular), .foregroundColor: NSColor.black,
        ]
        let labelWidth = ceil((label as NSString).size(withAttributes: attributes).width)
        let stepper: CGFloat = 20
        let width = 6 + stepper + 4 + labelWidth + 4 + stepper + 8 + CGFloat(colors.count) * (swatch + 4) + 4
        let palette = CGRect(x: bar.minX, y: bar.maxY + Self.gap, width: width, height: Self.paletteHeight)
        frame = frame.union(palette)
        Self.fillBar(palette)

        func stepButton(_ symbol: String, x: CGFloat, steps: Int) {
            let rect = CGRect(x: x, y: palette.minY + 4, width: stepper, height: palette.height - 8)
            if pointer.map(rect.contains) ?? false {
                NSColor(white: 0, alpha: 0.12).setFill()
                NSBezierPath(roundedRect: rect, xRadius: 4, yRadius: 4).fill()
            }
            let glyph = symbol as NSString
            let glyphAttributes: [NSAttributedString.Key: Any] = [
                .font: NSFont.systemFont(ofSize: 13, weight: .medium), .foregroundColor: NSColor.black,
            ]
            let glyphSize = glyph.size(withAttributes: glyphAttributes)
            glyph.draw(
                at: CGPoint(x: rect.midX - glyphSize.width / 2, y: rect.midY - glyphSize.height / 2),
                withAttributes: glyphAttributes)
            hits.insert((rect, .size(steps), ""), at: 0)
        }
        var x = palette.minX + 6
        stepButton("−", x: x, steps: -1)
        x += stepper + 4
        (label as NSString).draw(at: CGPoint(x: x, y: palette.minY + 7), withAttributes: attributes)
        x += labelWidth + 4
        stepButton("+", x: x, steps: 1)
        x += stepper + 8
        for color in colors {
            let rect = CGRect(x: x, y: palette.minY + 5, width: swatch, height: swatch)
            NSColor(
                srgbRed: CGFloat(color.red) / 255, green: CGFloat(color.green) / 255, blue: CGFloat(color.blue) / 255,
                alpha: 1
            ).setFill()
            rect.fill()
            let isCurrent = color == style.color
            let isHovered = pointer.map(rect.insetBy(dx: -2, dy: -2).contains) ?? false
            (isCurrent ? Theme.accent : NSColor(white: 0, alpha: isHovered ? 0.8 : 0.35)).setStroke()
            let outline = NSBezierPath(rect: rect.insetBy(dx: -1, dy: -1))
            outline.lineWidth = isCurrent || isHovered ? 2 : 1
            outline.stroke()
            hits.insert((rect.insetBy(dx: -2, dy: -2), .color(color), ""), at: 0)
            x += swatch + 4
        }
        hits.append((palette, .none, ""))
    }

    /// A small label under the button the pointer rests on.
    private func drawTooltip(for hovered: (rect: CGRect, help: String)?, limits: CGRect) {
        let now = ProcessInfo.processInfo.systemUptime
        guard let hovered, !hovered.help.isEmpty else {
            hoveredHelp = ""
            return
        }
        if hovered.help != hoveredHelp {
            hoveredHelp = hovered.help
            hoveredSince = now
            let redraw = needsRedraw
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { redraw?() }
            return
        }
        guard now - hoveredSince >= 0.45 else { return }
        let attributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor.white,
        ]
        let text = hovered.help as NSString
        let textSize = text.size(withAttributes: attributes)
        let size = CGSize(width: ceil(textSize.width) + 12, height: ceil(textSize.height) + 6)
        var origin = CGPoint(x: hovered.rect.midX - size.width / 2, y: frame.maxY + 5)
        if origin.y + size.height > limits.maxY { origin.y = frame.minY - 5 - size.height }
        origin.x = min(max(origin.x, limits.minX + 2), limits.maxX - size.width - 2)
        let box = CGRect(origin: origin, size: size)
        Theme.panel.setFill()
        NSBezierPath(roundedRect: box, xRadius: 4, yRadius: 4).fill()
        text.draw(at: CGPoint(x: box.minX + 6, y: box.minY + 3), withAttributes: attributes)
    }
}

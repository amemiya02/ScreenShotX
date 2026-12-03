import AppKit
import ScreenShotXCore

/// One borderless window per display showing that display's frozen frame.
///
/// It is a non-activating panel: it takes the keyboard without making this app
/// the active one. macOS does not reliably let a background app activate
/// itself (a capture started from the command line would otherwise appear
/// without keyboard input), and the app in front keeps its state.
final class OverlayWindow: NSPanel {
    let shot: DisplayShot

    init(screen: NSScreen, shot: DisplayShot, session: CaptureSession) {
        self.shot = shot
        super.init(
            contentRect: screen.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        isReleasedWhenClosed = false
        isFloatingPanel = true
        becomesKeyOnlyIfNeeded = false
        hidesOnDeactivate = false
        worksWhenModal = true
        // Above the menu bar and the Dock, so the frozen frame covers them
        // (spec 01, 1.12), but not at the shielding level: input-method
        // candidate windows must be able to appear above it (spec 02, 2.4).
        level = .popUpMenu
        isOpaque = true
        backgroundColor = .black
        hasShadow = false
        animationBehavior = .none
        acceptsMouseMovedEvents = true
        ignoresMouseEvents = false
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        let view = OverlayView(frame: NSRect(origin: .zero, size: screen.frame.size), shot: shot, session: session)
        contentView = view
        setFrame(screen.frame, display: false)
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }

    override func sendEvent(_ event: NSEvent) {
        // Esc while typing an annotation ends the text and nothing else
        // (spec 02, 2.4). The field editor would otherwise swallow the key and
        // merely clear the field, leaving it in editing.
        if event.type == .keyDown, event.keyCode == 53, let view = contentView as? OverlayView, view.isEditingText {
            view.commitText()
            return
        }
        super.sendEvent(event)
    }

    // If the first responder ever falls back to the window itself (it does
    // when a text field is removed while it is ending editing), keys must
    // still reach the capture view rather than be dropped.
    override func keyDown(with event: NSEvent) {
        if firstResponder === self, let view = contentView {
            view.keyDown(with: event)
        } else {
            super.keyDown(with: event)
        }
    }
}

/// Draws one display's part of the capture screen and forwards input to the
/// session in global coordinates.
final class OverlayView: NSView {
    private let shot: DisplayShot
    private unowned let session: CaptureSession
    private var shiftAlone = false
    private var toolbarButtons: [(rect: CGRect, action: ToolbarAction)] = []
    private var scroll = ScrollStepper()
    private var textField: NSTextField?
    private var textOrigin: CGPoint = .zero

    private enum ToolbarAction {
        case tool(AnnotationTool)
        case undo, redo, cancel
        case output(CaptureRequest.Output)
        case color(PixelColor)
        case none
    }

    init(frame: NSRect, shot: DisplayShot, session: CaptureSession) {
        self.shot = shot
        self.session = session
        super.init(frame: frame)
        addTrackingArea(
            NSTrackingArea(
                rect: .zero, options: [.activeAlways, .mouseMoved, .inVisibleRect, .cursorUpdate], owner: self,
                userInfo: nil))
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    private func toLocal(_ rect: CGRect) -> CGRect { rect.offsetBy(dx: -shot.frame.minX, dy: -shot.frame.minY) }
    private func toLocal(_ point: CGPoint) -> CGPoint {
        CGPoint(x: point.x - shot.frame.minX, y: point.y - shot.frame.minY)
    }
    private var globalPointer: CGPoint { Coordinates.pointer }

    // MARK: Drawing

    override func draw(_ dirtyRect: NSRect) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }

        // The frozen frame. The view is flipped, so flip back for CGImage.
        context.saveGState()
        context.translateBy(x: 0, y: bounds.height)
        context.scaleBy(x: 1, y: -1)
        context.interpolationQuality = .none
        context.draw(shot.image, in: bounds)
        context.restoreGState()

        // Dim everything except the active rectangle.
        let active = session.activeRect.map(toLocal)
        context.saveGState()
        context.addRect(bounds)
        if let active { context.addRect(active) }
        context.setFillColor(Theme.mask.cgColor)
        context.fillPath(using: .evenOdd)
        context.restoreGState()

        toolbarButtons.removeAll()
        drawAnnotations(in: context)
        if let active {
            drawBorder(active, in: context)
            if session.selection != nil {
                if session.settings.showAnchors { drawAnchors(active, in: context) }
                drawToolbar()
            }
            // One label, on the display that holds the top-left corner.
            if let global = session.activeRect, session.screenFrame(at: global.origin) == shot.frame {
                drawSizeLabel(for: active)
            }
        }
        if session.magnifierVisible, shot.frame.contains(session.pointer) { drawMagnifier(in: context) }
        if session.settings.showKeyTips, shot.frame.contains(session.pointer) { drawKeyTips() }
    }

    private func drawBorder(_ rect: CGRect, in context: CGContext) {
        let width = CGFloat(session.settings.selectionBorderWidth)
        context.setStrokeColor(Theme.accent.cgColor)
        context.setLineWidth(width)
        context.stroke(rect.insetBy(dx: -width / 2, dy: -width / 2))
    }

    private func drawAnchors(_ rect: CGRect, in context: CGContext) {
        // Anchors would crowd a small selection, so they hide below a
        // threshold (spec 01, 1.4).
        guard rect.width >= 80, rect.height >= 80 else { return }
        for handle in SelectionHandle.allCases {
            let point = SelectionGeometry.point(of: handle, in: rect)
            let circle = CGRect(x: point.x - 4, y: point.y - 4, width: 8, height: 8)
            context.setFillColor(Theme.accent.cgColor)
            context.fillEllipse(in: circle)
            context.setStrokeColor(NSColor.white.cgColor)
            context.setLineWidth(1)
            context.strokeEllipse(in: circle)
        }
    }

    private func drawSizeLabel(for localRect: CGRect) {
        let text = "\(Int(localRect.width.rounded())) × \(Int(localRect.height.rounded())) pt" as NSString
        let attributes: [NSAttributedString.Key: Any] = [.font: Theme.monospaced, .foregroundColor: NSColor.white]
        let textSize = text.size(withAttributes: attributes)
        let labelSize = CGSize(width: ceil(textSize.width) + 14, height: ceil(textSize.height) + 6)
        let origin = SelectionGeometry.sizeLabelOrigin(for: localRect, labelSize: labelSize, gap: 6, within: bounds)
        let frame = CGRect(origin: origin, size: labelSize)
        Theme.panel.setFill()
        NSBezierPath(roundedRect: frame, xRadius: 5, yRadius: 5).fill()
        text.draw(at: CGPoint(x: frame.minX + 7, y: frame.minY + 3), withAttributes: attributes)
    }

    private func drawToolbar() {
        guard let selection = session.selection else { return }
        // The toolbar belongs to the display that holds the selection's
        // bottom-right corner.
        let corner = CGPoint(x: selection.maxX - 1, y: selection.maxY - 1)
        guard session.screenFrame(at: corner) == shot.frame else { return }
        let items: [(symbol: String, action: ToolbarAction, help: String)] = [
            ("rectangle", .tool(.rectangle), "Rectangle"),
            ("circle", .tool(.ellipse), "Ellipse"),
            ("arrow.up.right", .tool(.arrow), "Arrow"),
            ("line.diagonal", .tool(.line), "Line"),
            ("pencil", .tool(.pencil), "Pencil"),
            ("highlighter", .tool(.marker), "Marker"),
            ("checkerboard.rectangle", .tool(.mosaic), "Mosaic"),
            ("drop", .tool(.blur), "Blur"),
            ("textformat", .tool(.text), "Text"),
            ("arrow.uturn.backward", .undo, "Undo"),
            ("arrow.uturn.forward", .redo, "Redo"),
            ("xmark", .cancel, "Cancel"),
            ("pin", .output(.pin), "Pin to screen"),
            ("square.and.arrow.down", .output(.fileDialog), "Save"),
            ("doc.on.doc", .output(.clipboard), "Copy"),
        ]
        let buttonSize: CGFloat = 30
        let size = CGSize(width: buttonSize * CGFloat(items.count) + 8, height: 32)
        // Leave room for the palette row so it never falls off the screen.
        let reserved = CGSize(width: size.width, height: size.height + 34)
        let origin = SelectionGeometry.toolbarOrigin(
            for: toLocal(selection), toolbarSize: reserved, gap: 8, within: bounds)
        let frame = CGRect(origin: origin, size: size)
        NSColor(white: 0.96, alpha: 0.97).setFill()
        NSBezierPath(roundedRect: frame, xRadius: 6, yRadius: 6).fill()
        for (index, item) in items.enumerated() {
            let rect = CGRect(
                x: frame.minX + 4 + buttonSize * CGFloat(index), y: frame.minY + 1, width: buttonSize, height: 30)
            toolbarButtons.append((rect, item.action))
            var selected = false
            var enabled = true
            switch item.action {
            case .tool(let tool): selected = session.tool == tool
            case .undo: enabled = session.document.canUndo
            case .redo: enabled = session.document.canRedo
            default: break
            }
            if selected {
                Theme.accent.setFill()
                NSBezierPath(roundedRect: rect.insetBy(dx: 1, dy: 1), xRadius: 5, yRadius: 5).fill()
            }
            let configuration = NSImage.SymbolConfiguration(pointSize: 14, weight: .regular)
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
                from: .zero, operation: .sourceOver, fraction: enabled ? 0.9 : 0.3, respectFlipped: true, hints: nil)
        }
        if session.tool != nil { drawPalette(below: frame) }
    }

    /// The second bar: the size of the active tool and the colour presets.
    private func drawPalette(below toolbar: CGRect) {
        guard let tool = session.tool else { return }
        let style = session.currentStyle
        let usesColor = tool != .mosaic && tool != .blur
        let swatch: CGFloat = 18
        let colors = usesColor ? AnnotationPalette.colors : []
        let label: String
        switch tool {
        case .mosaic, .blur: label = "Strength \(Int(style.strength))"
        case .text: label = "Size \(Int(style.fontSize))"
        default: label = "Width \(Int(style.lineWidth))"
        }
        let attributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor.black,
        ]
        let labelWidth = ceil((label as NSString).size(withAttributes: attributes).width)
        let width = 10 + labelWidth + 10 + CGFloat(colors.count) * (swatch + 4) + 6
        let frame = CGRect(x: toolbar.minX, y: toolbar.maxY + 4, width: width, height: 28)
        NSColor(white: 0.96, alpha: 0.97).setFill()
        NSBezierPath(roundedRect: frame, xRadius: 6, yRadius: 6).fill()
        (label as NSString).draw(at: CGPoint(x: frame.minX + 10, y: frame.minY + 7), withAttributes: attributes)
        var x = frame.minX + 10 + labelWidth + 10
        for color in colors {
            let rect = CGRect(x: x, y: frame.minY + 5, width: swatch, height: swatch)
            NSColor(
                srgbRed: CGFloat(color.red) / 255, green: CGFloat(color.green) / 255, blue: CGFloat(color.blue) / 255,
                alpha: 1
            ).setFill()
            rect.fill()
            let isCurrent = color == style.color
            (isCurrent ? Theme.accent : NSColor(white: 0, alpha: 0.35)).setStroke()
            let outline = NSBezierPath(rect: rect.insetBy(dx: -1, dy: -1))
            outline.lineWidth = isCurrent ? 2 : 1
            outline.stroke()
            toolbarButtons.append((rect.insetBy(dx: -2, dy: -2), .color(color)))
            x += swatch + 4
        }
        // The whole bar swallows clicks so they do not start a shape.
        toolbarButtons.append((frame, .none))
    }

    private func drawAnnotations(in context: CGContext) {
        guard let selection = session.selection, !session.visibleAnnotations.isEmpty else { return }
        let local = toLocal(selection)
        context.saveGState()
        context.clip(to: local)
        context.translateBy(x: local.minX, y: local.minY)
        AnnotationRenderer.draw(
            session.visibleAnnotations, base: session.baseImage()?.image, baseSize: local.size, in: context)
        context.restoreGState()
    }

    private func drawMagnifier(in context: CGContext) {
        let pointer = toLocal(session.pointer)
        // 23 x 15 source pixels, each drawn as an 8 pt square.
        let columns = 23, rows = 15
        let cell: CGFloat = 8
        let viewSize = CGSize(width: CGFloat(columns) * cell, height: CGFloat(rows) * cell)
        let infoHeight: CGFloat = 96
        let total = CGSize(width: viewSize.width, height: viewSize.height + infoHeight)

        // Below and to the right of the pointer, flipping at the screen edges.
        var origin = CGPoint(x: pointer.x + 8, y: pointer.y + 20)
        if origin.x + total.width > bounds.maxX { origin.x = pointer.x - 8 - total.width }
        if origin.y + total.height > bounds.maxY { origin.y = pointer.y - 20 - total.height }
        origin.x = max(bounds.minX, origin.x)
        origin.y = max(bounds.minY, origin.y)
        let viewRect = CGRect(origin: origin, size: viewSize)

        let px = Int((pointer.x * shot.scale).rounded(.down))
        let py = Int((pointer.y * shot.scale).rounded(.down))
        let source = CGRect(x: px - columns / 2, y: py - rows / 2, width: columns, height: rows)
        context.saveGState()
        context.clip(to: viewRect)
        context.setFillColor(NSColor.black.cgColor)
        context.fill(viewRect)
        let imageBounds = CGRect(x: 0, y: 0, width: shot.image.width, height: shot.image.height)
        let visible = source.intersection(imageBounds)
        if !visible.isNull, let crop = shot.image.cropping(to: visible) {
            let target = CGRect(
                x: viewRect.minX + (visible.minX - source.minX) * cell,
                y: viewRect.minY + (visible.minY - source.minY) * cell,
                width: visible.width * cell, height: visible.height * cell)
            context.saveGState()
            context.translateBy(x: target.minX, y: target.maxY)
            context.scaleBy(x: 1, y: -1)
            context.interpolationQuality = .none
            context.draw(crop, in: CGRect(origin: .zero, size: target.size))
            context.restoreGState()
        }
        // Cross through the centre cell, with the centre pixel outlined.
        let centre = CGRect(
            x: viewRect.minX + CGFloat(columns / 2) * cell, y: viewRect.minY + CGFloat(rows / 2) * cell,
            width: cell, height: cell)
        context.setFillColor(Theme.accent.withAlphaComponent(0.35).cgColor)
        context.fill(CGRect(x: viewRect.minX, y: centre.minY, width: viewRect.width, height: cell))
        context.fill(CGRect(x: centre.minX, y: viewRect.minY, width: cell, height: viewRect.height))
        context.setStrokeColor(NSColor.white.cgColor)
        context.setLineWidth(1)
        context.stroke(centre.insetBy(dx: 0.5, dy: 0.5))
        context.setStrokeColor(NSColor.black.cgColor)
        context.stroke(centre.insetBy(dx: -0.5, dy: -0.5))
        context.restoreGState()
        context.setStrokeColor(NSColor(white: 1, alpha: 0.8).cgColor)
        context.setLineWidth(1)
        context.stroke(viewRect.insetBy(dx: 0.5, dy: 0.5))

        // Information panel.
        let info = CGRect(x: viewRect.minX, y: viewRect.maxY, width: viewRect.width, height: infoHeight)
        Theme.panel.setFill()
        info.fill()
        let attributes: [NSAttributedString.Key: Any] = [.font: Theme.monospaced, .foregroundColor: NSColor.white]
        let hintAttributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor(white: 1, alpha: 0.85),
        ]
        func centred(_ text: String, y: CGFloat, _ attrs: [NSAttributedString.Key: Any]) {
            let string = text as NSString
            let width = string.size(withAttributes: attrs).width
            string.draw(at: CGPoint(x: info.midX - width / 2, y: y), withAttributes: attrs)
        }
        centred("(\(Int(session.pointer.x)), \(Int(session.pointer.y)))", y: info.minY + 6, attributes)
        if let color = ImageComposer.color(at: session.pointer, in: [shot]) {
            let rgb = PixelColor(red: color.red, green: color.green, blue: color.blue)
            let value = rgb.formatted(
                session.currentColorFormat,
                options: ColorFormatOptions(
                    uppercaseHex: session.settings.uppercaseHex, omitHash: session.settings.omitHexHash))
            let string = value as NSString
            let width = string.size(withAttributes: attributes).width
            let startX = info.midX - (width + 18) / 2
            let swatch = CGRect(x: startX, y: info.minY + 28, width: 12, height: 12)
            NSColor(
                srgbRed: CGFloat(color.red) / 255, green: CGFloat(color.green) / 255, blue: CGFloat(color.blue) / 255,
                alpha: 1
            ).setFill()
            swatch.fill()
            NSColor.white.setStroke()
            NSBezierPath(rect: swatch.insetBy(dx: -0.5, dy: -0.5)).stroke()
            string.draw(at: CGPoint(x: startX + 18, y: info.minY + 26), withAttributes: attributes)
        }
        centred("C: copy color", y: info.minY + 52, hintAttributes)
        centred("Shift: switch format", y: info.minY + 70, hintAttributes)
    }

    private func drawKeyTips() {
        var tips: [(String, String)]
        if session.selection == nil {
            tips = [
                ("W A S D", "Move the pointer by 1 pixel"),
                ("Space / click", "Take the highlighted window"),
                ("⌘A", "Select this screen / all screens"),
                ("R  ⇧R", "Reuse a previous region"),
                ("Esc", "Cancel"),
            ]
        } else {
            tips = [
                ("↑ ↓ ← →", "Move the region by 1 point"),
                ("⌘ / ⇧ + arrows", "Grow / shrink one edge"),
                ("↩  ⌘C", "Copy"),
                ("⌘T", "Pin to screen"),
                ("⌘S  ⇧⌘S", "Save / quick save"),
                ("Right click", "Choose again"),
            ]
        }
        let keyAttributes: [NSAttributedString.Key: Any] = [.font: Theme.monospaced, .foregroundColor: NSColor.white]
        let textAttributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor(white: 1, alpha: 0.9),
        ]
        let rowHeight: CGFloat = 22
        let keyWidth = tips.map { ($0.0 as NSString).size(withAttributes: keyAttributes).width }.max() ?? 0
        let textWidth = tips.map { ($0.1 as NSString).size(withAttributes: textAttributes).width }.max() ?? 0
        let size = CGSize(width: keyWidth + textWidth + 40, height: rowHeight * CGFloat(tips.count) + 16)
        var frame = CGRect(x: 14, y: bounds.maxY - size.height - 14, width: size.width, height: size.height)
        // Stay out of the way of the active rectangle's bottom-left corner.
        if let active = session.activeRect.map(toLocal), session.selection != nil, active.intersects(frame),
            active.maxX < bounds.maxX - size.width - 28
        {
            frame.origin.x = bounds.maxX - size.width - 14
        }
        Theme.panel.setFill()
        NSBezierPath(roundedRect: frame, xRadius: 8, yRadius: 8).fill()
        for (index, tip) in tips.enumerated() {
            let y = frame.minY + 8 + rowHeight * CGFloat(index)
            let key = tip.0 as NSString
            let width = key.size(withAttributes: keyAttributes).width
            key.draw(at: CGPoint(x: frame.minX + 12 + keyWidth - width, y: y + 2), withAttributes: keyAttributes)
            (tip.1 as NSString).draw(at: CGPoint(x: frame.minX + 28 + keyWidth, y: y + 2), withAttributes: textAttributes)
        }
    }

    // MARK: Input

    private func toolbarAction(at event: NSEvent) -> ToolbarAction? {
        let local = convert(event.locationInWindow, from: nil)
        return toolbarButtons.first { $0.rect.contains(local) }?.action
    }

    override func mouseMoved(with event: NSEvent) { session.pointerMoved(to: globalPointer) }

    override func mouseDown(with event: NSEvent) {
        shiftAlone = false
        if let action = toolbarAction(at: event) {
            switch action {
            case .tool(let tool): session.selectTool(tool)
            case .undo: session.undo()
            case .redo: session.redo()
            case .cancel: session.cancel()
            case .output(let output): session.toolbarAction(output)
            case .color(let color): session.setColor(color)
            case .none: break
            }
            return
        }
        let point = globalPointer
        if session.state == .editing, session.tool == .text, let selection = session.selection {
            // A click either ends the text being typed or starts a new one.
            if textField != nil {
                commitText()
            } else if selection.contains(point) {
                beginText(at: point)
            }
            return
        }
        session.mouseDown(at: point, clickCount: event.clickCount)
    }

    // MARK: Text entry

    private func beginText(at point: CGPoint) {
        let style = session.currentStyle
        let attributes = AnnotationRenderer.textAttributes(for: style)
        let field = NSTextField(string: "")
        field.isBordered = false
        field.drawsBackground = false
        field.focusRingType = .none
        field.font = attributes[.font] as? NSFont
        field.textColor = attributes[.foregroundColor] as? NSColor
        field.delegate = self
        field.cell?.wraps = false
        field.cell?.isScrollable = true
        let local = toLocal(point)
        // The field's text sits 2 pt inside its frame; offset so the committed
        // text lands exactly where it was typed.
        field.frame = CGRect(x: local.x - 2, y: local.y, width: max(40, bounds.maxX - local.x), height: CGFloat(style.fontSize) * 1.4)
        addSubview(field)
        window?.makeFirstResponder(field)
        textField = field
        textOrigin = point
        session.commitPendingText = { [weak self] in self?.commitText() }
    }

    var isEditingText: Bool { textField != nil }

    func commitText() {
        guard let field = textField else { return }
        textField = nil
        // Read the text from the live editor, then end editing explicitly.
        // Removing a field that is still being edited leaves its field editor
        // behind as first responder, and every later key press goes nowhere.
        let text = field.currentEditor()?.string ?? field.stringValue
        field.abortEditing()
        window?.makeFirstResponder(self)
        field.removeFromSuperview()
        // Again on the next turn: when this runs from inside the field's own
        // command handling, the text system may still adjust the responder.
        DispatchQueue.main.async { [weak self] in
            guard let self, self.textField == nil, self.window?.firstResponder !== self else { return }
            self.window?.makeFirstResponder(self)
        }
        if !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { session.addText(text, at: textOrigin) }
    }

    override func scrollWheel(with event: NSEvent) {
        guard session.state == .editing else { return }
        let steps = scroll.steps(for: event)
        if steps != 0 { session.adjustLineWidth(steps: steps) }
    }

    override func mouseDragged(with event: NSEvent) {
        shiftAlone = false
        session.mouseDragged(to: globalPointer, shift: event.modifierFlags.contains(.shift))
    }

    override func mouseUp(with event: NSEvent) { session.mouseUp(at: globalPointer) }
    override func rightMouseDown(with event: NSEvent) { session.rightClick(at: globalPointer) }

    override func otherMouseUp(with event: NSEvent) {
        if event.buttonNumber == 2 { session.middleClick(at: globalPointer) }
    }

    override func keyDown(with event: NSEvent) {
        shiftAlone = false
        if !session.keyDown(event.keyCode, modifiers: KeyModifiers(event.modifierFlags), isRepeat: event.isARepeat) {
            // Unhandled keys are swallowed: nothing should leak to the app
            // behind the frozen frame.
            return
        }
    }

    override func flagsChanged(with event: NSEvent) {
        // Only the four real modifiers; Caps Lock and Fn must not interfere.
        let flags = event.modifierFlags.intersection([.shift, .control, .option, .command])
        session.flagsChanged(flags)
        // Shift pressed and released on its own switches the colour format.
        if flags == [.shift] {
            shiftAlone = true
        } else {
            if flags.isEmpty && shiftAlone { session.shiftTapped() }
            shiftAlone = false
        }
    }

    override func cursorUpdate(with event: NSEvent) { NSCursor.crosshair.set() }
    override func resetCursorRects() { addCursorRect(bounds, cursor: .crosshair) }
}

extension OverlayView: NSTextFieldDelegate {
    func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
        // Return and Esc both end the text; Esc must not leave the capture
        // screen while typing (spec 02, 2.4).
        if selector == #selector(NSResponder.insertNewline(_:)) || selector == #selector(NSResponder.cancelOperation(_:)) {
            commitText()
            return true
        }
        return false
    }
}

import AppKit
import ScreenShotXCore

/// One borderless window per display showing that display's frozen frame.
///
/// It is a non-activating panel: it takes the keyboard without making this app
/// the active one. macOS does not reliably let a background app activate
/// itself (a capture started from the command line would otherwise appear
/// without keyboard input), and the app in front keeps its state.
final class OverlayWindow: NSPanel {
    /// The display's frame in global top-left-origin points.
    let displayFrame: CGRect

    init(screen: NSScreen, displayID: CGDirectDisplayID, frame: CGRect, session: CaptureSession) {
        displayFrame = frame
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
        let view = OverlayView(
            frame: NSRect(origin: .zero, size: screen.frame.size), displayID: displayID, displayFrame: frame,
            session: session)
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

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        if let view = contentView as? OverlayView, view.textEntry.performKeyEquivalent(event) { return true }
        return super.performKeyEquivalent(with: event)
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
    private let displayID: CGDirectDisplayID
    private let displayFrame: CGRect
    private unowned let session: CaptureSession
    private var shiftAlone = false
    private var scroll = ScrollStepper()
    private let toolbar = AnnotationToolbar(items: AnnotationToolbar.captureItems)
    let textEntry = AnnotationTextEntry()
    private var currentCursor = NSCursor.crosshair

    /// The frame this view shows: the live capture or a history record.
    private var shot: DisplayShot? { session.shot(for: displayID) }

    init(frame: NSRect, displayID: CGDirectDisplayID, displayFrame: CGRect, session: CaptureSession) {
        self.displayID = displayID
        self.displayFrame = displayFrame
        self.session = session
        super.init(frame: frame)
        addTrackingArea(
            NSTrackingArea(
                rect: .zero, options: [.activeAlways, .mouseMoved, .inVisibleRect, .cursorUpdate], owner: self,
                userInfo: nil))
        toolbar.needsRedraw = { [weak self] in self?.needsDisplay = true }
        textEntry.onCommit = { [weak self] text, point in self?.session.addText(text, at: point) }
        // Return, Esc and a click all end typing; none may leave a stale hook.
        textEntry.onEnd = { [weak self] in self?.session.editor.commitPendingText = nil }
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    private func toLocal(_ rect: CGRect) -> CGRect { rect.offsetBy(dx: -displayFrame.minX, dy: -displayFrame.minY) }
    private func toLocal(_ point: CGPoint) -> CGPoint {
        CGPoint(x: point.x - displayFrame.minX, y: point.y - displayFrame.minY)
    }
    private var globalPointer: CGPoint { Coordinates.pointer }

    // MARK: Drawing

    override func draw(_ dirtyRect: NSRect) {
        guard let context = NSGraphicsContext.current?.cgContext, let shot else { return }
        let whiteboard = session.mode == .whiteboard

        // The frozen frame. The view is flipped, so flip back for CGImage.
        context.saveGState()
        context.translateBy(x: 0, y: bounds.height)
        context.scaleBy(x: 1, y: -1)
        context.interpolationQuality = .none
        context.draw(shot.image, in: bounds)
        context.restoreGState()

        // The captured pointer belongs to the picture, so it goes under the mask.
        if session.cursorVisible, let cursor = session.cursorLayer, cursor.frame.intersects(displayFrame) {
            let frame = toLocal(cursor.frame)
            context.saveGState()
            context.translateBy(x: frame.minX, y: frame.maxY)
            context.scaleBy(x: 1, y: -1)
            context.draw(cursor.image, in: CGRect(origin: .zero, size: frame.size))
            context.restoreGState()
        }

        // Dim everything except the active rectangle.
        let active = session.activeRect.map(toLocal)
        context.saveGState()
        context.addRect(bounds)
        if let active { context.addRect(active) }
        context.setFillColor(Theme.mask.cgColor)
        context.fillPath(using: .evenOdd)
        context.restoreGState()

        toolbar.clear()
        drawAnnotations(in: context)
        if let active {
            if !whiteboard { drawBorder(active, in: context) }
            if session.selection != nil {
                if session.settings.showAnchors, session.state == .region { drawAnchors(active, in: context) }
                if session.toolbarVisible { drawToolbar() }
            }
            // One label, on the display that holds the top-left corner.
            if !whiteboard, let global = session.activeRect, session.screenFrame(at: global.origin) == displayFrame {
                drawSizeLabel(for: active)
            }
        }
        let pointerHere = displayFrame.contains(session.pointer)
        if session.magnifierVisible, pointerHere, !toolbar.contains(toLocal(session.pointer)) {
            drawMagnifier(in: context, shot: shot)
        }
        if session.settings.showKeyTips, pointerHere, !whiteboard { drawKeyTips() }
        if let notice = session.notice, pointerHere || whiteboard { drawNotice(notice) }
    }

    /// A short message near the top of the screen.
    private func drawNotice(_ text: String) {
        let attributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 13, weight: .medium), .foregroundColor: NSColor.white,
        ]
        let string = text as NSString
        let textSize = string.size(withAttributes: attributes)
        let frame = CGRect(
            x: bounds.midX - textSize.width / 2 - 14, y: bounds.minY + 48, width: textSize.width + 28,
            height: textSize.height + 14)
        Theme.panel.setFill()
        NSBezierPath(roundedRect: frame, xRadius: 8, yRadius: 8).fill()
        string.draw(at: CGPoint(x: frame.minX + 14, y: frame.minY + 7), withAttributes: attributes)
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
        guard session.screenFrame(at: corner) == displayFrame else { return }
        // Room for the palette row is reserved so it never falls off the screen.
        let origin = SelectionGeometry.toolbarOrigin(
            for: toLocal(selection), toolbarSize: toolbar.size, gap: 8, within: bounds)
        toolbar.draw(at: origin, editor: session.editor, pointer: toLocal(session.pointer), limits: bounds)
    }

    private func drawAnnotations(in context: CGContext) {
        guard let selection = session.selection, !session.editor.visibleAnnotations.isEmpty else { return }
        let local = toLocal(selection)
        context.saveGState()
        context.clip(to: local)
        context.translateBy(x: local.minX, y: local.minY)
        AnnotationRenderer.draw(
            session.editor.visibleAnnotations, base: session.baseImage()?.image, baseSize: selection.size, in: context)
        context.restoreGState()
    }

    private func drawMagnifier(in context: CGContext, shot: DisplayShot) {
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
                ("Space / click", "Take the highlighted \(session.elementMode ? "element" : "window")"),
                ("Tab", "Detect \(session.elementMode ? "windows" : "interface elements")"),
                ("⌘A", "Select this screen / all screens"),
                ("R  ⇧R", "Reuse a previous region"),
                (",  .", "Replay capture history"),
                ("`", "Show / hide the captured pointer"),
                ("Esc", "Cancel"),
            ]
        } else {
            tips = [
                ("↑ ↓ ← →", "Move the region by 1 point"),
                ("⌘ / ⇧ + arrows", "Grow / shrink one edge"),
                ("↩  ⌘C", "Copy"),
                ("⌘T", "Pin to screen"),
                ("⌘S  ⇧⌘S", "Save / quick save"),
                ("T  B  E", "Text / pencil / eraser"),
                ("Space", "Hide / show the toolbar"),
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

    private func localPoint(of event: NSEvent) -> CGPoint { convert(event.locationInWindow, from: nil) }

    override func mouseMoved(with event: NSEvent) {
        session.pointerMoved(to: globalPointer)
        updateCursor()
    }

    override func mouseDown(with event: NSEvent) {
        shiftAlone = false
        if let action = toolbar.action(at: localPoint(of: event)) {
            switch action {
            case .tool(let tool): session.selectTool(tool)
            case .undo: session.undo()
            case .redo: session.redo()
            case .cancel: session.cancel()
            case .output(let output):
                // Shift on the save button saves without asking (spec 01, 1.2).
                let quick = output == .fileDialog && event.modifierFlags.contains(.shift)
                session.toolbarAction(quick ? .quickSave : output)
            case .color(let color): session.setColor(color)
            case .size(let steps): session.adjustLineWidth(steps: steps)
            case .done, .none: break
            }
            return
        }
        let point = globalPointer
        if session.state == .editing, session.tool == .text, let selection = session.selection {
            // A click either ends the text being typed (here or on another
            // display) or starts a new one.
            if textEntry.isEditing {
                textEntry.commit()
            } else if session.editor.commitPendingText != nil {
                session.commitPendingText()
            } else if selection.contains(point) {
                beginText(at: point)
            }
            return
        }
        session.mouseDown(at: point, clickCount: event.clickCount)
        updateCursor()
    }

    // MARK: Text entry

    private func beginText(at point: CGPoint) {
        guard let selection = session.selection else { return }
        textEntry.begin(
            in: self, at: toLocal(point),
            annotationPoint: CGPoint(x: point.x - selection.minX, y: point.y - selection.minY),
            style: session.editor.currentStyle, scale: 1)
        session.editor.commitPendingText = { [weak self] in self?.textEntry.commit() }
    }

    var isEditingText: Bool { textEntry.isEditing }

    func commitText() { textEntry.commit() }

    // MARK: Pointer shape

    /// Sets the pointer for what is under it: an arrow over the toolbar and
    /// inside a chosen region, resize arrows on its handles, a crosshair where
    /// a drag would choose a region or draw.
    func updateCursor() {
        guard displayFrame.contains(session.pointer) || window?.isKeyWindow == true else { return }
        let cursor: NSCursor
        if toolbar.contains(toLocal(session.pointer)) {
            cursor = .arrow
        } else {
            switch session.pointerRole(at: session.pointer) {
            case .choose, .draw: cursor = .crosshair
            case .type: cursor = .iBeam
            case .move, .plain: cursor = .arrow
            case .moving: cursor = .closedHand
            case .resize(let handle): cursor = Self.resizeCursor(for: handle)
            }
        }
        if cursor !== currentCursor {
            currentCursor = cursor
            window?.invalidateCursorRects(for: self)
        }
        cursor.set()
    }

    private static func resizeCursor(for handle: SelectionHandle) -> NSCursor {
        if #available(macOS 15.0, *) {
            switch handle {
            case .topLeft: return .frameResize(position: .topLeft, directions: .all)
            case .top: return .frameResize(position: .top, directions: .all)
            case .topRight: return .frameResize(position: .topRight, directions: .all)
            case .right: return .frameResize(position: .right, directions: .all)
            case .bottomRight: return .frameResize(position: .bottomRight, directions: .all)
            case .bottom: return .frameResize(position: .bottom, directions: .all)
            case .bottomLeft: return .frameResize(position: .bottomLeft, directions: .all)
            case .left: return .frameResize(position: .left, directions: .all)
            }
        }
        switch handle {
        case .left, .right: return .resizeLeftRight
        case .top, .bottom: return .resizeUpDown
        default: return .crosshair
        }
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

    override func mouseUp(with event: NSEvent) {
        session.mouseUp(at: globalPointer)
        updateCursor()
    }

    override func keyUp(with event: NSEvent) { session.keyUp(event.keyCode) }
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

    override func cursorUpdate(with event: NSEvent) { updateCursor() }
    override func resetCursorRects() { addCursorRect(bounds, cursor: currentCursor) }
}

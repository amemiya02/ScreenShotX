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
        toolbar.view.isHidden = true
        addSubview(toolbar.view)
        toolbar.onAction = { [weak self] action, flags in self?.perform(action, modifiers: flags) }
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
        // Not `map(toLocal)`: Xcode 26.3 miscompiles the method reference in
        // release builds, freeing its context before the call.
        let active = session.activeRect.map { toLocal($0) }
        context.saveGState()
        context.addRect(bounds)
        if let active { context.addRect(active) }
        context.setFillColor(Theme.mask.cgColor)
        context.fillPath(using: .evenOdd)
        context.restoreGState()

        drawAnnotations(in: context)
        if let active {
            if !whiteboard { drawBorder(active, in: context) }
            if session.selection != nil, session.settings.showAnchors, session.state == .region {
                drawAnchors(active, in: context)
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
            .font: NSFont.systemFont(ofSize: 13, weight: .medium), .foregroundColor: Theme.panelText,
        ]
        let string = text as NSString
        let textSize = string.size(withAttributes: attributes)
        let height = ceil(textSize.height) + 16
        let frame = CGRect(
            x: bounds.midX - textSize.width / 2 - 18, y: bounds.minY + 48, width: ceil(textSize.width) + 36,
            height: height)
        Theme.fillPanel(frame, radius: height / 2)
        string.draw(at: CGPoint(x: frame.minX + 18, y: frame.minY + 8), withAttributes: attributes)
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
            let circle = CGRect(x: point.x - 4.5, y: point.y - 4.5, width: 9, height: 9)
            context.saveGState()
            context.setShadow(offset: CGSize(width: 0, height: 1), blur: 3, color: NSColor(white: 0, alpha: 0.45).cgColor)
            context.setFillColor(NSColor.white.cgColor)
            context.fillEllipse(in: circle)
            context.restoreGState()
            context.setStrokeColor(Theme.accent.cgColor)
            context.setLineWidth(1.5)
            context.strokeEllipse(in: circle.insetBy(dx: 0.75, dy: 0.75))
        }
    }

    private func drawSizeLabel(for localRect: CGRect) {
        let text = NSMutableAttributedString(
            string: "\(Int(localRect.width.rounded())) × \(Int(localRect.height.rounded()))",
            attributes: [.font: Theme.monospaced, .foregroundColor: Theme.panelText])
        text.append(
            NSAttributedString(
                string: " pt",
                attributes: [.font: Theme.rounded(11, weight: .medium), .foregroundColor: Theme.panelSecondaryText]))
        let textSize = text.size()
        let labelSize = CGSize(width: ceil(textSize.width) + 20, height: ceil(textSize.height) + 8)
        let origin = SelectionGeometry.sizeLabelOrigin(for: localRect, labelSize: labelSize, gap: 8, within: bounds)
        let frame = CGRect(origin: origin, size: labelSize)
        Theme.fillPanel(frame, radius: labelSize.height / 2)
        text.draw(at: CGPoint(x: frame.minX + 10, y: frame.midY - textSize.height / 2))
    }

    override func viewWillDraw() {
        layoutToolbar()
        super.viewWillDraw()
    }

    /// Shows the toolbar next to the selection, or hides it.
    private func layoutToolbar() {
        // The toolbar belongs to the display that holds the selection's
        // bottom-right corner.
        guard shot != nil, session.toolbarVisible, let selection = session.selection,
            session.screenFrame(at: CGPoint(x: selection.maxX - 1, y: selection.maxY - 1)) == displayFrame
        else {
            if !toolbar.view.isHidden { toolbar.view.isHidden = true }
            return
        }
        // Room for the palette row is reserved so it never falls off the screen.
        let origin = SelectionGeometry.toolbarOrigin(
            for: toLocal(selection), toolbarSize: toolbar.barsSize, gap: 10, within: bounds)
        toolbar.update(from: session.editor)
        toolbar.place(barsAt: origin, limits: bounds)
        if toolbar.view.isHidden { toolbar.view.isHidden = false }
    }

    private func perform(_ action: AnnotationToolbar.Action, modifiers: NSEvent.ModifierFlags) {
        shiftAlone = false
        switch action {
        case .tool(let tool): session.selectTool(tool)
        case .undo: session.undo()
        case .redo: session.redo()
        case .cancel: session.cancel()
        case .output(let output):
            // Shift on the save button saves without asking (spec 01, 1.2).
            let quick = output == .fileDialog && modifiers.contains(.shift)
            session.toolbarAction(quick ? .quickSave : output)
        case .color(let color): session.setColor(color)
        case .size(let steps): session.adjustLineWidth(steps: steps)
        case .done, .none: break
        }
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
        let infoHeight: CGFloat = 92
        let total = CGSize(width: viewSize.width, height: viewSize.height + infoHeight)
        let radius: CGFloat = 14

        // Below and to the right of the pointer, flipping at the screen edges.
        var origin = CGPoint(x: pointer.x + 12, y: pointer.y + 22)
        if origin.x + total.width > bounds.maxX { origin.x = pointer.x - 12 - total.width }
        if origin.y + total.height > bounds.maxY { origin.y = pointer.y - 22 - total.height }
        origin.x = max(bounds.minX, origin.x)
        origin.y = max(bounds.minY, origin.y)
        let card = CGRect(origin: origin, size: total)
        let viewRect = CGRect(origin: origin, size: viewSize)
        let cardPath = CGPath(roundedRect: card, cornerWidth: radius, cornerHeight: radius, transform: nil)

        // The card: a soft shadow, then the panel colour under everything.
        context.saveGState()
        context.setShadow(offset: CGSize(width: 0, height: 6), blur: 18, color: NSColor(white: 0, alpha: 0.45).cgColor)
        context.addPath(cardPath)
        context.setFillColor(Theme.panel.cgColor)
        context.fillPath()
        context.restoreGState()

        let px = Int((pointer.x * shot.scale).rounded(.down))
        let py = Int((pointer.y * shot.scale).rounded(.down))
        let source = CGRect(x: px - columns / 2, y: py - rows / 2, width: columns, height: rows)
        context.saveGState()
        context.addPath(cardPath)
        context.clip()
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
        // A faint pixel grid.
        context.setStrokeColor(NSColor(white: 1, alpha: 0.07).cgColor)
        context.setLineWidth(0.5)
        for column in 1..<columns {
            let x = viewRect.minX + CGFloat(column) * cell
            context.move(to: CGPoint(x: x, y: viewRect.minY))
            context.addLine(to: CGPoint(x: x, y: viewRect.maxY))
        }
        for row in 1..<rows {
            let y = viewRect.minY + CGFloat(row) * cell
            context.move(to: CGPoint(x: viewRect.minX, y: y))
            context.addLine(to: CGPoint(x: viewRect.maxX, y: y))
        }
        context.strokePath()
        // Cross through the centre cell, with the centre pixel outlined.
        let centre = CGRect(
            x: viewRect.minX + CGFloat(columns / 2) * cell, y: viewRect.minY + CGFloat(rows / 2) * cell,
            width: cell, height: cell)
        context.setFillColor(Theme.accent.withAlphaComponent(0.30).cgColor)
        context.fill(CGRect(x: viewRect.minX, y: centre.minY, width: viewRect.width, height: cell))
        context.fill(CGRect(x: centre.minX, y: viewRect.minY, width: cell, height: viewRect.height))
        context.setStrokeColor(NSColor.white.cgColor)
        context.setLineWidth(1)
        context.stroke(centre.insetBy(dx: 0.5, dy: 0.5))
        context.setStrokeColor(NSColor.black.cgColor)
        context.stroke(centre.insetBy(dx: -0.5, dy: -0.5))
        context.restoreGState()

        // The outline over both halves.
        context.addPath(
            CGPath(roundedRect: card.insetBy(dx: 0.5, dy: 0.5), cornerWidth: radius - 0.5, cornerHeight: radius - 0.5,
                   transform: nil))
        context.setStrokeColor(Theme.panelStroke.cgColor)
        context.setLineWidth(1)
        context.strokePath()

        // Information panel.
        let info = CGRect(x: viewRect.minX, y: viewRect.maxY, width: viewRect.width, height: infoHeight)
        let attributes: [NSAttributedString.Key: Any] = [.font: Theme.monospaced, .foregroundColor: Theme.panelText]
        let secondary: [NSAttributedString.Key: Any] = [
            .font: Theme.monospaced, .foregroundColor: Theme.panelSecondaryText,
        ]
        func centred(_ text: String, y: CGFloat, _ attrs: [NSAttributedString.Key: Any]) {
            let string = text as NSString
            let width = string.size(withAttributes: attrs).width
            string.draw(at: CGPoint(x: info.midX - width / 2, y: y), withAttributes: attrs)
        }
        centred("\(Int(session.pointer.x)), \(Int(session.pointer.y))", y: info.minY + 9, secondary)
        if let color = ImageComposer.color(at: session.pointer, in: [shot]) {
            let rgb = PixelColor(red: color.red, green: color.green, blue: color.blue)
            let value = rgb.formatted(
                session.currentColorFormat,
                options: ColorFormatOptions(
                    uppercaseHex: session.settings.uppercaseHex, omitHash: session.settings.omitHexHash))
            let string = value as NSString
            let width = string.size(withAttributes: attributes).width
            let startX = info.midX - (width + 20) / 2
            let swatch = CGRect(x: startX, y: info.minY + 30, width: 13, height: 13)
            NSColor(
                srgbRed: CGFloat(color.red) / 255, green: CGFloat(color.green) / 255, blue: CGFloat(color.blue) / 255,
                alpha: 1
            ).setFill()
            let swatchPath = NSBezierPath(roundedRect: swatch, xRadius: 3.5, yRadius: 3.5)
            swatchPath.fill()
            NSColor(white: 1, alpha: 0.5).setStroke()
            swatchPath.lineWidth = 1
            swatchPath.stroke()
            string.draw(at: CGPoint(x: startX + 20, y: info.minY + 28), withAttributes: attributes)
        }
        drawHint([("C", L("Copy color")), ("⇧", L("Format"))], centredIn: info, y: info.minY + 58)
    }

    /// One row of key caps with their meaning, centred on `rect`.
    private func drawHint(_ hints: [(key: String, text: String)], centredIn rect: CGRect, y: CGFloat) {
        let keyAttributes: [NSAttributedString.Key: Any] = [
            .font: Theme.rounded(11, weight: .semibold), .foregroundColor: Theme.panelText,
        ]
        let textAttributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 11), .foregroundColor: Theme.panelSecondaryText,
        ]
        let parts = hints.map { hint -> (CGFloat, CGFloat) in
            let key = (hint.key as NSString).size(withAttributes: keyAttributes).width
            let text = (hint.text as NSString).size(withAttributes: textAttributes).width
            return (max(key + 10, 18), text)
        }
        let spacing: CGFloat = 12
        let total = parts.reduce(0) { $0 + $1.0 + 5 + $1.1 } + spacing * CGFloat(hints.count - 1)
        var x = rect.midX - total / 2
        for (hint, part) in zip(hints, parts) {
            let cap = CGRect(x: x, y: y, width: part.0, height: 18)
            drawKeyCap(hint.key, in: cap, attributes: keyAttributes)
            (hint.text as NSString).draw(at: CGPoint(x: cap.maxX + 5, y: y + 2), withAttributes: textAttributes)
            x = cap.maxX + 5 + part.1 + spacing
        }
    }

    private func drawKeyCap(_ key: String, in rect: CGRect, attributes: [NSAttributedString.Key: Any]) {
        let path = NSBezierPath(roundedRect: rect, xRadius: 5, yRadius: 5)
        Theme.keyCap.setFill()
        path.fill()
        NSColor(white: 1, alpha: 0.10).setStroke()
        path.lineWidth = 1
        path.stroke()
        let size = (key as NSString).size(withAttributes: attributes)
        (key as NSString).draw(
            at: CGPoint(x: rect.midX - size.width / 2, y: rect.midY - size.height / 2), withAttributes: attributes)
    }

    private func drawKeyTips() {
        var tips: [(String, String)]
        if session.selection == nil {
            tips = [
                ("W A S D", L("Move the pointer by 1 pixel")),
                (L("Space / click"), session.elementMode ? L("Take the highlighted element") : L("Take the highlighted window")),
                ("Tab", session.elementMode ? L("Detect windows") : L("Detect interface elements")),
                ("⌘A", L("Select this screen / all screens")),
                ("R  ⇧R", L("Reuse a previous region")),
                (",  .", L("Replay capture history")),
                ("`", L("Show / hide the captured pointer")),
                ("Esc", L("Cancel")),
            ]
        } else {
            tips = [
                ("↑ ↓ ← →", L("Move the region by 1 point")),
                (L("⌘ / ⇧ + arrows"), L("Grow / shrink one edge")),
                ("↩  ⌘C", L("Copy")),
                ("⌘T", L("Pin to screen")),
                ("⌘S  ⇧⌘S", L("Save / quick save")),
                ("T  B  E", L("Text / pencil / eraser")),
                ("Space", L("Hide / show the toolbar")),
                (L("Right click"), L("Choose again")),
            ]
        }
        let keyAttributes: [NSAttributedString.Key: Any] = [
            .font: Theme.rounded(11.5, weight: .semibold), .foregroundColor: Theme.panelText,
        ]
        let textAttributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor(white: 1, alpha: 0.82),
        ]
        // Keys separated by two spaces get a cap each.
        let caps = tips.map { tip in
            tip.0.components(separatedBy: "  ").map { key -> (String, CGFloat) in
                (key, ceil((key as NSString).size(withAttributes: keyAttributes).width) + 12)
            }
        }
        let capSpacing: CGFloat = 4
        let rowHeight: CGFloat = 26
        let keyWidth = caps.map { row in row.reduce(0) { $0 + $1.1 } + capSpacing * CGFloat(row.count - 1) }.max() ?? 0
        let textWidth = tips.map { ($0.1 as NSString).size(withAttributes: textAttributes).width }.max() ?? 0
        let size = CGSize(width: ceil(keyWidth + textWidth) + 44, height: rowHeight * CGFloat(tips.count) + 20)
        var frame = CGRect(x: 16, y: bounds.maxY - size.height - 16, width: size.width, height: size.height)
        // Stay out of the way of the active rectangle's bottom-left corner.
        if let active = session.activeRect.map({ toLocal($0) }), session.selection != nil, active.intersects(frame),
            active.maxX < bounds.maxX - size.width - 32
        {
            frame.origin.x = bounds.maxX - size.width - 16
        }
        Theme.fillPanel(frame, radius: 14)
        for (index, tip) in tips.enumerated() {
            let y = frame.minY + 10 + rowHeight * CGFloat(index)
            // Caps are right-aligned against the text column.
            let rowWidth = caps[index].reduce(0) { $0 + $1.1 } + capSpacing * CGFloat(caps[index].count - 1)
            var x = frame.minX + 14 + keyWidth - rowWidth
            for (key, width) in caps[index] {
                drawKeyCap(key, in: CGRect(x: x, y: y + 3, width: width, height: 20), attributes: keyAttributes)
                x += width + capSpacing
            }
            (tip.1 as NSString).draw(
                at: CGPoint(x: frame.minX + 30 + keyWidth, y: y + 5), withAttributes: textAttributes)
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

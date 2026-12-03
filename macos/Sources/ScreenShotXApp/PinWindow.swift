import AppKit
import ScreenShotXCore

/// A borderless, always-on-top window showing one pinned image (spec 03).
final class PinWindow: NSPanel {
    var record: PinRecord
    private(set) var image: CGImage
    /// Pixels per point of `image` at 100 % zoom.
    private(set) var imageScale: CGFloat
    weak var manager: PinManager?
    private let pinView: PinView

    /// Present while the pin is being annotated (spec 02).
    private(set) var editor: AnnotationEditor?
    /// The pin as shown (rotation and flips applied), which mosaic, blur and
    /// the eraser work from.
    private(set) var annotationBase: OutputImage?
    private var toolbarPanel: PinToolbarPanel?

    init(record: PinRecord, image: CGImage, imageScale: CGFloat, manager: PinManager) {
        self.record = record
        self.image = image
        self.imageScale = imageScale
        self.manager = manager
        pinView = PinView()
        super.init(
            contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        isReleasedWhenClosed = false
        level = .floating
        isOpaque = false
        backgroundColor = .clear
        hidesOnDeactivate = false
        isFloatingPanel = true
        becomesKeyOnlyIfNeeded = false
        animationBehavior = .none
        // Keep pins out of Mission Control's window list and the window cycle.
        isExcludedFromWindowsMenu = true
        pinView.pin = self
        contentView = pinView
        // Without this a pin that was made key programmatically ignores the
        // keyboard until it is clicked.
        initialFirstResponder = pinView
        makeFirstResponder(pinView)
        pinView.registerForDraggedTypes([.fileURL, .png, .tiff])
        apply()
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }

    var thumbnailSide: CGFloat { CGFloat(manager?.settings.thumbnailSize ?? 50) }

    /// The window's frame in global top-left-origin points.
    var pinFrame: CGRect { record.frame(thumbnailSize: thumbnailSide) }

    /// Pushes the record's state to the window.
    func apply() {
        setFrame(Coordinates.toAppKit(pinFrame), display: true)
        alphaValue = CGFloat(record.opacity) / 100
        hasShadow = record.shadow
        ignoresMouseEvents = record.clickThrough
        // `.stationary` keeps pins out of Mission Control's window overview.
        var behavior: NSWindow.CollectionBehavior = [.fullScreenAuxiliary, .ignoresCycle, .stationary]
        if manager?.settings.pinOnAllSpaces ?? true { behavior.insert(.canJoinAllSpaces) }
        collectionBehavior = behavior
        pinView.needsDisplay = true
        invalidateShadow()
        toolbarPanel?.place(below: pinFrame)
    }

    /// Follows a drag without redoing everything `apply` does.
    func moveToRecordOrigin() {
        setFrameOrigin(Coordinates.toAppKit(pinFrame).origin)
        toolbarPanel?.place(below: pinFrame)
    }

    private var transformedImage: CGImage {
        PinRendering.transformed(
            image, quarterTurns: record.quarterTurns, flipH: record.flippedHorizontally,
            flipV: record.flippedVertically)
    }

    /// The image as currently shown (rotation, flips and annotations applied),
    /// at its original resolution.
    var renderedOutput: OutputImage {
        let base = OutputImage(image: transformedImage, scale: imageScale)
        guard let editor, !editor.document.isEmpty else { return base }
        return AnnotationRenderer.compose(base, annotations: editor.document.annotations)
    }

    /// Swaps the bitmap, e.g. after annotations were made part of it. The new
    /// image is taken as upright.
    func replaceImage(_ output: OutputImage) {
        image = output.image
        imageScale = output.scale
        record.quarterTurns = 0
        record.flippedHorizontally = false
        record.flippedVertically = false
        record.baseSize = output.pointSize
        apply()
    }

    // MARK: Annotation

    var isAnnotating: Bool { editor != nil }

    func beginAnnotation() {
        guard editor == nil, !record.thumbnail else { return }
        let editor = AnnotationEditor()
        editor.onChange = { [weak self] in
            self?.pinView.needsDisplay = true
            self?.toolbarPanel?.contentView?.needsDisplay = true
        }
        self.editor = editor
        annotationBase = OutputImage(image: transformedImage, scale: imageScale)
        let panel = PinToolbarPanel(pin: self, editor: editor)
        toolbarPanel = panel
        panel.place(below: pinFrame)
        addChildWindow(panel, ordered: .above)
        makeKeyAndOrderFront(nil)
        pinView.needsDisplay = true
    }

    /// Leaves annotation. What was drawn becomes part of the pin's image.
    func endAnnotation() {
        guard let editor else { return }
        editor.finishPending()
        let annotated = editor.document.isEmpty ? nil : renderedOutput
        self.editor = nil
        annotationBase = nil
        AnnotationRenderer.resetCache()
        if let toolbarPanel {
            removeChildWindow(toolbarPanel)
            toolbarPanel.orderOut(nil)
        }
        toolbarPanel = nil
        if let annotated { manager?.replaceImage(of: self, with: annotated) }
        pinView.needsDisplay = true
    }

    /// A button of the annotation toolbar was clicked.
    func perform(_ action: AnnotationToolbar.Action) {
        guard let editor else { return }
        switch action {
        case .tool(let tool): editor.select(tool)
        case .undo: editor.undo()
        case .redo: editor.redo()
        case .color(let color): editor.setColor(color)
        case .size(let steps): editor.adjustSize(steps: steps)
        case .output(.clipboard):
            editor.finishPending()
            manager?.copyImage(self)
        case .output(.fileDialog):
            editor.finishPending()
            manager?.saveWithPanel(self)
        case .done, .cancel: endAnnotation()
        case .output, .none: break
        }
    }

    override func sendEvent(_ event: NSEvent) {
        // Esc while typing ends the text and nothing else (spec 02, 2.4).
        if event.type == .keyDown, event.keyCode == KeyCode.escape, pinView.textEntry.isEditing {
            pinView.commitText()
            return
        }
        super.sendEvent(event)
    }

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        if pinView.textEntry.performKeyEquivalent(event) { return true }
        return super.performKeyEquivalent(with: event)
    }

    override func keyDown(with event: NSEvent) {
        if firstResponder === self {
            pinView.keyDown(with: event)
        } else {
            super.keyDown(with: event)
        }
    }

    override func becomeKey() {
        super.becomeKey()
        manager?.bringToFront(self)
        pinView.needsDisplay = true
    }

    override func resignKey() {
        super.resignKey()
        pinView.needsDisplay = true
    }
}

final class PinView: NSView {
    weak var pin: PinWindow?
    private var dragOffset: CGPoint?
    private var didDrag = false
    private var scroll = ScrollStepper()
    private var magnification: CGFloat = 0
    let textEntry = AnnotationTextEntry()

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    /// Where the whole pin lies in this view. In thumbnail mode the view is a
    /// small window onto it.
    private var contentRect: CGRect {
        guard let pin, pin.record.thumbnail else { return bounds }
        let anchor = pin.record.thumbnailAnchor
        return CGRect(
            origin: CGPoint(x: bounds.midX - anchor.x, y: bounds.midY - anchor.y), size: pin.record.displaySize)
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let pin, let context = NSGraphicsContext.current?.cgContext else { return }
        let record = pin.record
        let content = contentRect
        context.saveGState()
        context.clip(to: bounds)
        context.interpolationQuality = record.smoothScaling ? .high : .none
        // Map the unrotated image onto the view: centre, flip, rotate, then
        // draw with CoreGraphics' y-up convention.
        context.translateBy(x: content.midX, y: content.midY)
        context.scaleBy(x: record.flippedHorizontally ? -1 : 1, y: record.flippedVertically ? -1 : 1)
        context.rotate(by: CGFloat(record.quarterTurns) * .pi / 2)
        context.scaleBy(x: 1, y: -1)
        let swapped = record.quarterTurns % 2 == 1
        let width = swapped ? content.height : content.width
        let height = swapped ? content.width : content.height
        context.draw(pin.image, in: CGRect(x: -width / 2, y: -height / 2, width: width, height: height))
        context.restoreGState()

        if let editor = pin.editor, !editor.visibleAnnotations.isEmpty, let base = pin.annotationBase {
            // Annotations live in the pin's own points; zoom scales them.
            context.saveGState()
            context.clip(to: content)
            context.translateBy(x: content.minX, y: content.minY)
            context.scaleBy(x: CGFloat(record.zoom), y: CGFloat(record.zoom))
            AnnotationRenderer.draw(editor.visibleAnnotations, base: base.image, baseSize: base.pointSize, in: context)
            context.restoreGState()
        }

        // The active pin is marked with the accent colour (spec 03, 3.3).
        let border = pin.isKeyWindow ? Theme.accent : NSColor(white: 0, alpha: 0.25)
        border.setStroke()
        let path = NSBezierPath(rect: bounds.insetBy(dx: 0.5, dy: 0.5))
        path.lineWidth = pin.isAnnotating ? 2 : 1
        path.stroke()
    }

    /// A point of this view in annotation space.
    private func annotationPoint(_ event: NSEvent) -> CGPoint {
        let local = convert(event.locationInWindow, from: nil)
        let zoom = CGFloat(pin?.record.zoom ?? 1)
        return CGPoint(x: (local.x - contentRect.minX) / zoom, y: (local.y - contentRect.minY) / zoom)
    }

    func commitText() { textEntry.commit() }

    // MARK: Mouse

    override func mouseDown(with event: NSEvent) {
        guard let pin else { return }
        pin.makeKeyAndOrderFront(nil)
        if let editor = pin.editor, let tool = editor.tool {
            if tool == .text {
                if textEntry.isEditing {
                    commitText()
                } else {
                    textEntry.onCommit = { [weak editor] text, point in editor?.addText(text, at: point) }
                    textEntry.onEnd = { [weak editor] in editor?.commitPendingText = nil }
                    textEntry.begin(
                        in: self, at: convert(event.locationInWindow, from: nil), annotationPoint: annotationPoint(event),
                        style: editor.currentStyle, scale: CGFloat(pin.record.zoom))
                    editor.commitPendingText = { [weak self] in self?.commitText() }
                }
            } else {
                editor.begin(at: annotationPoint(event))
            }
            return
        }
        if event.clickCount == 2 {
            if event.modifierFlags.contains(.shift) {
                // Shift + double-click: thumbnail mode, centred on the click.
                pin.manager?.toggleThumbnail(pin, at: Coordinates.pointer)
            } else if !pin.isAnnotating {
                pin.manager?.close(pin)
            }
            return
        }
        let pointer = Coordinates.pointer
        let frame = pin.pinFrame
        dragOffset = CGPoint(x: pointer.x - frame.minX, y: pointer.y - frame.minY)
        didDrag = false
    }

    override func mouseDragged(with event: NSEvent) {
        guard let pin else { return }
        if let editor = pin.editor, editor.isDrawing, let base = pin.annotationBase {
            editor.drag(
                to: annotationPoint(event), shift: event.modifierFlags.contains(.shift),
                within: CGRect(origin: .zero, size: base.pointSize))
            return
        }
        guard let dragOffset else { return }
        let pointer = Coordinates.pointer
        let current = pin.pinFrame
        var target = current
        target.origin = CGPoint(x: (pointer.x - dragOffset.x).rounded(), y: (pointer.y - dragOffset.y).rounded())
        // Shift lines the pin up with its neighbours (spec 03, 3.3).
        if event.modifierFlags.contains(.shift), let manager = pin.manager {
            target = PinSnapping.snapped(
                target, to: manager.snapGuides(excluding: pin), distance: CGFloat(manager.settings.pinSnapDistance))
        }
        pin.record.origin.x += target.minX - current.minX
        pin.record.origin.y += target.minY - current.minY
        pin.moveToRecordOrigin()
        didDrag = true
    }

    override func mouseUp(with event: NSEvent) {
        if let editor = pin?.editor, editor.isDrawing {
            editor.end()
            return
        }
        dragOffset = nil
        if didDrag { pin?.manager?.persist() }
        didDrag = false
    }

    override func rightMouseDown(with event: NSEvent) {
        guard let pin else { return }
        if let editor = pin.editor {
            // A right click ends the shape or text in progress (spec 02, 2.1).
            if editor.isDrawing || textEntry.isEditing {
                editor.finishPending()
                return
            }
        }
        if event.modifierFlags.contains(.shift), pin.record.sourceText != nil {
            pin.manager?.copyText(pin)
            return
        }
        super.rightMouseDown(with: event)
    }

    override func otherMouseUp(with event: NSEvent) {
        // Middle click resets zoom and opacity.
        guard let pin, event.buttonNumber == 2 else { return }
        pin.manager?.reset(pin)
    }

    override func scrollWheel(with event: NSEvent) {
        guard let pin else { return }
        let steps = scroll.steps(for: event)
        guard steps != 0 else { return }
        if let editor = pin.editor, editor.tool != nil {
            editor.adjustSize(steps: steps)
        } else if event.modifierFlags.contains(.command) {
            pin.manager?.adjustOpacity(pin, steps: steps)
        } else {
            pin.manager?.zoom(pin, steps: steps, anchor: Coordinates.pointer)
        }
    }

    /// Pinch to zoom. The gesture has to travel a little before each step, so
    /// a resting hand does not resize the pin (spec 03, 3.3).
    override func magnify(with event: NSEvent) {
        guard let pin else { return }
        if event.phase == .began { magnification = 0 }
        magnification += event.magnification
        let steps = Int(magnification / 0.08)
        guard steps != 0 else { return }
        magnification -= CGFloat(steps) * 0.08
        pin.manager?.zoom(pin, steps: steps, anchor: Coordinates.pointer)
    }

    override func menu(for event: NSEvent) -> NSMenu? {
        guard let pin else { return nil }
        pin.makeKeyAndOrderFront(nil)
        return pin.manager?.contextMenu(for: pin)
    }

    // MARK: Drag and drop

    override func draggingEntered(_ sender: NSDraggingInfo) -> NSDragOperation {
        PinRendering.droppedImage(from: sender.draggingPasteboard) != nil ? .copy : []
    }

    override func performDragOperation(_ sender: NSDraggingInfo) -> Bool {
        guard let pin, let manager = pin.manager,
            let output = PinRendering.droppedImage(from: sender.draggingPasteboard)
        else { return false }
        // Shift reverses the setting for this one drop (spec 03, 3.3).
        let shift = NSEvent.modifierFlags.contains(.shift)
        manager.drop(output, on: pin, keepOriginal: manager.settings.pinKeepOriginalOnDrop != shift)
        return true
    }

    // MARK: Keyboard

    override func keyDown(with event: NSEvent) {
        guard let pin, let manager = pin.manager else { return }
        let modifiers = KeyModifiers(event.modifierFlags)
        if let editor = pin.editor {
            // While annotating, keys mean what they mean on the capture
            // screen (spec 04, 4.3).
            switch (event.keyCode, modifiers) {
            case (KeyCode.escape, []), (KeyCode.space, []): pin.endAnnotation()
            case (KeyCode.z, [.command]): editor.undo()
            case (KeyCode.z, [.command, .shift]): editor.redo()
            case (KeyCode.one, []), (KeyCode.leftBracket, []): editor.adjustSize(steps: -1)
            case (KeyCode.two, []), (KeyCode.rightBracket, []): editor.adjustSize(steps: 1)
            case (KeyCode.tab, []): editor.selectSibling()
            case (KeyCode.t, []): editor.select(.text, toggle: false)
            case (KeyCode.b, []): editor.select(.pencil, toggle: false)
            case (KeyCode.e, []): editor.select(.eraser, toggle: false)
            case (KeyCode.c, [.command]):
                editor.finishPending()
                manager.copyImage(pin)
            case (KeyCode.s, [.command]):
                editor.finishPending()
                manager.saveWithPanel(pin)
            default: break
            }
            return
        }
        switch (event.keyCode, modifiers) {
        case (KeyCode.escape, []): manager.close(pin)
        case (KeyCode.escape, [.shift]): manager.destroy(pin)
        case (KeyCode.w, [.command]): manager.close(pin)
        case (KeyCode.space, []): pin.beginAnnotation()
        case (KeyCode.one, []): manager.rotate(pin, clockwise: true)
        case (KeyCode.two, []): manager.rotate(pin, clockwise: false)
        case (KeyCode.three, []): manager.flip(pin, horizontal: true)
        case (KeyCode.four, []): manager.flip(pin, horizontal: false)
        case (KeyCode.equal, []), (KeyCode.equal, [.shift]): manager.zoom(pin, steps: 1, anchor: nil)
        case (KeyCode.minus, []): manager.zoom(pin, steps: -1, anchor: nil)
        case (KeyCode.equal, [.command]), (KeyCode.equal, [.command, .shift]): manager.adjustOpacity(pin, steps: 1)
        case (KeyCode.minus, [.command]): manager.adjustOpacity(pin, steps: -1)
        case (KeyCode.c, [.command]): manager.copyImage(pin)
        case (KeyCode.c, [.command, .shift]): manager.copyText(pin)
        case (KeyCode.v, [.command]): manager.replaceFromClipboard(pin)
        case (KeyCode.s, [.command]): manager.saveWithPanel(pin)
        case (KeyCode.s, [.command, .shift]): manager.quickSave(pin)
        case (KeyCode.p, [.command]): Printing.print(pin.renderedOutput)
        case (KeyCode.comma, [.command]): manager.onOpenSettings?()
        case (KeyCode.left, []): manager.nudge(pin, dx: -1, dy: 0)
        case (KeyCode.right, []): manager.nudge(pin, dx: 1, dy: 0)
        case (KeyCode.up, []): manager.nudge(pin, dx: 0, dy: -1)
        case (KeyCode.down, []): manager.nudge(pin, dx: 0, dy: 1)
        default: super.keyDown(with: event)
        }
    }
}

/// The annotation toolbar of a pin: a small panel that follows the pin and
/// never takes the keyboard from it.
final class PinToolbarPanel: NSPanel {
    private let toolbarView: PinToolbarView

    init(pin: PinWindow, editor: AnnotationEditor) {
        toolbarView = PinToolbarView(pin: pin, editor: editor)
        super.init(
            contentRect: CGRect(origin: .zero, size: toolbarView.frame.size),
            styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        isReleasedWhenClosed = false
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        level = .floating
        hidesOnDeactivate = false
        isFloatingPanel = true
        animationBehavior = .none
        acceptsMouseMovedEvents = true
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle, .stationary]
        contentView = toolbarView
    }

    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }

    /// Below the pin, right-aligned with it; above when there is no room, and
    /// always inside the pin's display.
    func place(below pin: CGRect) {
        let size = frame.size
        let screen =
            NSScreen.screens.map(\.cgFrame).first { $0.contains(CGPoint(x: pin.midX, y: pin.midY)) }
            ?? NSScreen.screens.first?.cgFrame ?? pin
        var origin = CGPoint(x: pin.maxX - size.width, y: pin.maxY + 6)
        if origin.y + size.height > screen.maxY { origin.y = pin.minY - 6 - size.height }
        if origin.y < screen.minY { origin.y = max(screen.minY, pin.maxY - size.height - 6) }
        origin.x = min(max(origin.x, screen.minX + 4), screen.maxX - size.width - 4)
        setFrame(Coordinates.toAppKit(CGRect(origin: origin, size: size)), display: true)
    }
}

final class PinToolbarView: NSView {
    private weak var pin: PinWindow?
    private let editor: AnnotationEditor
    private let toolbar = AnnotationToolbar(items: AnnotationToolbar.pinItems)
    private var pointer: CGPoint?

    init(pin: PinWindow, editor: AnnotationEditor) {
        self.pin = pin
        self.editor = editor
        let size = toolbar.size
        // Room below the bars for the tooltip.
        super.init(frame: CGRect(x: 0, y: 0, width: size.width + 4, height: size.height + 30))
        toolbar.needsRedraw = { [weak self] in self?.needsDisplay = true }
        addTrackingArea(
            NSTrackingArea(
                rect: .zero, options: [.activeAlways, .mouseMoved, .mouseEnteredAndExited, .inVisibleRect], owner: self,
                userInfo: nil))
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    override var isFlipped: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func draw(_ dirtyRect: NSRect) {
        toolbar.draw(at: CGPoint(x: 2, y: 2), editor: editor, pointer: pointer, limits: bounds)
    }

    override func mouseMoved(with event: NSEvent) {
        pointer = convert(event.locationInWindow, from: nil)
        needsDisplay = true
    }

    override func mouseExited(with event: NSEvent) {
        pointer = nil
        needsDisplay = true
    }

    override func mouseDown(with event: NSEvent) {
        let point = convert(event.locationInWindow, from: nil)
        guard let action = toolbar.action(at: point) else { return }
        pin?.perform(action)
        needsDisplay = true
    }
}

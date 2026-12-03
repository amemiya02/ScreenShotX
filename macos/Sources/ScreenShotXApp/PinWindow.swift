import AppKit
import ScreenShotXCore

/// A borderless, always-on-top window showing one pinned image (spec 03).
final class PinWindow: NSPanel {
    var record: PinRecord
    let image: CGImage
    /// Pixels per point of `image` at 100 % zoom.
    let imageScale: CGFloat
    weak var manager: PinManager?
    private let pinView: PinView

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
        apply()
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }

    /// Pushes the record's state to the window.
    func apply() {
        let size = record.displaySize
        setFrame(Coordinates.toAppKit(CGRect(origin: record.origin, size: size)), display: true)
        alphaValue = CGFloat(record.opacity) / 100
        hasShadow = record.shadow
        ignoresMouseEvents = record.clickThrough
        // `.stationary` keeps pins out of Mission Control's window overview.
        var behavior: NSWindow.CollectionBehavior = [.fullScreenAuxiliary, .ignoresCycle, .stationary]
        if manager?.settings.pinOnAllSpaces ?? true { behavior.insert(.canJoinAllSpaces) }
        collectionBehavior = behavior
        pinView.needsDisplay = true
        invalidateShadow()
    }

    /// The image as currently shown (rotation and flips applied), at its
    /// original resolution.
    var renderedOutput: OutputImage {
        OutputImage(
            image: PinRendering.transformed(
                image, quarterTurns: record.quarterTurns, flipH: record.flippedHorizontally,
                flipV: record.flippedVertically), scale: imageScale)
    }

    override func becomeKey() {
        super.becomeKey()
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

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func draw(_ dirtyRect: NSRect) {
        guard let pin, let context = NSGraphicsContext.current?.cgContext else { return }
        let record = pin.record
        context.saveGState()
        context.interpolationQuality = record.smoothScaling ? .high : .none
        // Map the unrotated image onto the view: centre, flip, rotate, then
        // draw with CoreGraphics' y-up convention.
        context.translateBy(x: bounds.midX, y: bounds.midY)
        context.scaleBy(x: record.flippedHorizontally ? -1 : 1, y: record.flippedVertically ? -1 : 1)
        context.rotate(by: CGFloat(record.quarterTurns) * .pi / 2)
        context.scaleBy(x: 1, y: -1)
        let swapped = record.quarterTurns % 2 == 1
        let width = swapped ? bounds.height : bounds.width
        let height = swapped ? bounds.width : bounds.height
        context.draw(pin.image, in: CGRect(x: -width / 2, y: -height / 2, width: width, height: height))
        context.restoreGState()

        // The active pin is marked with the accent colour (spec 03, 3.3).
        let border = pin.isKeyWindow ? Theme.accent : NSColor(white: 0, alpha: 0.25)
        border.setStroke()
        let path = NSBezierPath(rect: bounds.insetBy(dx: 0.5, dy: 0.5))
        path.lineWidth = 1
        path.stroke()
    }

    // MARK: Mouse

    override func mouseDown(with event: NSEvent) {
        guard let pin else { return }
        pin.makeKeyAndOrderFront(nil)
        if event.clickCount == 2 {
            // Shift + double-click is reserved for thumbnail mode.
            if !event.modifierFlags.contains(.shift) { pin.manager?.close(pin) }
            return
        }
        let pointer = Coordinates.pointer
        dragOffset = CGPoint(x: pointer.x - pin.record.origin.x, y: pointer.y - pin.record.origin.y)
        didDrag = false
    }

    override func mouseDragged(with event: NSEvent) {
        guard let pin, let dragOffset else { return }
        let pointer = Coordinates.pointer
        pin.record.origin = CGPoint(x: (pointer.x - dragOffset.x).rounded(), y: (pointer.y - dragOffset.y).rounded())
        pin.setFrameOrigin(Coordinates.toAppKit(CGRect(origin: pin.record.origin, size: pin.frame.size)).origin)
        didDrag = true
    }

    override func mouseUp(with event: NSEvent) {
        dragOffset = nil
        if didDrag { pin?.manager?.persist() }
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
        if event.modifierFlags.contains(.command) {
            pin.manager?.adjustOpacity(pin, steps: steps)
        } else {
            pin.manager?.zoom(pin, steps: steps, anchor: Coordinates.pointer)
        }
    }

    override func menu(for event: NSEvent) -> NSMenu? {
        guard let pin else { return nil }
        pin.makeKeyAndOrderFront(nil)
        return pin.manager?.contextMenu(for: pin)
    }

    // MARK: Keyboard

    override func keyDown(with event: NSEvent) {
        guard let pin, let manager = pin.manager else { return }
        let modifiers = KeyModifiers(event.modifierFlags)
        switch (event.keyCode, modifiers) {
        case (KeyCode.escape, []): manager.close(pin)
        case (KeyCode.escape, [.shift]): manager.destroy(pin)
        case (KeyCode.w, [.command]): manager.close(pin)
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
        case (KeyCode.left, []): manager.nudge(pin, dx: -1, dy: 0)
        case (KeyCode.right, []): manager.nudge(pin, dx: 1, dy: 0)
        case (KeyCode.up, []): manager.nudge(pin, dx: 0, dy: -1)
        case (KeyCode.down, []): manager.nudge(pin, dx: 0, dy: 1)
        default: super.keyDown(with: event)
        }
    }
}

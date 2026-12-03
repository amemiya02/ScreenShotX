import AppKit
import ScreenShotXCore

/// What the user did with a capture.
enum CaptureResult {
    case cancelled
    /// The capture was copied, saved or pinned ("successful", spec 01, 1.2).
    case completed(region: CGRect)
}

/// One run of the capture screen: frozen frames on every display, a selection
/// shared by all of them, and the actions that end it (spec 01).
///
/// All geometry is in global top-left-origin points.
final class CaptureSession {
    let shots: [DisplayShot]
    let windows: [DetectedWindow]
    var settings: Settings
    let regionHistory: RegionHistory
    private let pins: PinManager
    private let request: CaptureRequest
    private let completion: (CaptureResult) -> Void
    private let startedAt: CFAbsoluteTime
    private let previousApp: NSRunningApplication?

    private(set) var state: CaptureState = .noRegion
    private(set) var selection: CGRect? {
        didSet {
            // Annotation points are relative to the selection's top-left
            // corner. When that corner moves, shift them the other way so they
            // stay over the same pixels of the frozen picture.
            guard let old = oldValue, let new = selection, old.origin != new.origin else { return }
            let dx = old.minX - new.minX, dy = old.minY - new.minY
            document.translate(dx: dx, dy: dy)
            draftAnchor = CGPoint(x: draftAnchor.x + dx, y: draftAnchor.y + dy)
            if var current = draft {
                current.points = current.points.map { CGPoint(x: $0.x + dx, y: $0.y + dy) }
                draft = current
            }
        }
    }
    /// True while a save panel opened by this session is on screen.
    private var awaitingPanel = false
    private var activationObserver: NSObjectProtocol?
    /// The window under the pointer, offered as the region before one is chosen.
    private(set) var candidate: CGRect?
    private(set) var pointer: CGPoint = .zero
    private(set) var colorFormatIndex = 0
    private var overlayWindows: [OverlayWindow] = []
    private var finished = false
    private var historyOffset = -1
    private var fullCycleAllScreens = false

    private enum Drag {
        case creating(anchor: CGPoint)
        case moving(offset: CGPoint)
        case resizing(SelectionHandle)
    }
    private var drag: Drag?
    private var dragMoved = false

    // Annotation (spec 02). Points are relative to the selection's top-left.
    private(set) var tool: AnnotationTool?
    private(set) var document = AnnotationDocument()
    /// The shape being drawn right now.
    private(set) var draft: Annotation?
    private var draftAnchor: CGPoint = .zero
    private var styles: [AnnotationTool: AnnotationStyle] = [:]
    private var baseCache: (rect: CGRect, image: OutputImage)?
    /// Lets the view commit a text field that is still being edited.
    var commitPendingText: (() -> Void)?

    var currentStyle: AnnotationStyle {
        guard let tool else { return AnnotationStyle() }
        return styles[tool] ?? AnnotationStyle.defaultStyle(for: tool)
    }

    /// Everything to draw: finished annotations plus the one in progress.
    var visibleAnnotations: [Annotation] {
        draft.map { document.annotations + [$0] } ?? document.annotations
    }

    /// The unannotated pixels of the current selection, cached per rectangle.
    func baseImage() -> OutputImage? {
        guard let selection else { return nil }
        if let baseCache, baseCache.rect == selection { return baseCache.image }
        guard let cropped = ImageComposer.crop(selection, from: shots) else { return nil }
        let image = OutputImage(image: cropped.image, scale: cropped.scale)
        baseCache = (selection, image)
        return image
    }

    private func local(_ point: CGPoint) -> CGPoint {
        guard let selection else { return point }
        return CGPoint(x: point.x - selection.minX, y: point.y - selection.minY)
    }

    func selectTool(_ newTool: AnnotationTool) {
        commitPendingText?()
        commitDraft()
        // Choosing the active tool again puts it away.
        let input: CaptureInput = tool == newTool ? .toolDeselected : .toolSelected
        tool = tool == newTool ? nil : newTool
        if case .stay(let next) = CaptureStateMachine.next(from: state, on: input) { state = next }
        redraw()
    }

    func setColor(_ color: PixelColor) {
        guard let tool else { return }
        var style = currentStyle
        style.color = color
        styles[tool] = style
        redraw()
    }

    func adjustLineWidth(steps: Int) {
        guard let tool else { return }
        if tool == .mosaic || tool == .blur {
            var style = currentStyle
            style.strength = min(max(style.strength + Double(steps), 2), 60)
            styles[tool] = style
        } else if tool == .text {
            var style = currentStyle
            style.fontSize = min(max(style.fontSize + Double(steps), 8), 200)
            styles[tool] = style
        } else {
            styles[tool] = currentStyle.adjustingLineWidth(steps: steps)
        }
        redraw()
    }

    func undo() {
        commitPendingText?()
        document.undo()
        redraw()
    }

    func redo() {
        document.redo()
        redraw()
    }

    /// Adds a text annotation. `point` is global.
    func addText(_ text: String, at point: CGPoint) {
        document.add(Annotation(tool: .text, style: currentStyle, points: [local(point)], text: text))
        redraw()
    }

    private func commitDraft() {
        guard var finished = draft else { return }
        draft = nil
        if finished.tool.isFreehand {
            finished.points = AnnotationGeometry.thinned(finished.points, minimumDistance: 1.5)
        }
        document.add(finished)
    }

    /// The union of all displays.
    let desktop: CGRect

    init(
        shots: [DisplayShot], windows: [DetectedWindow], settings: Settings, regionHistory: RegionHistory,
        pins: PinManager, request: CaptureRequest, startedAt: CFAbsoluteTime,
        completion: @escaping (CaptureResult) -> Void
    ) {
        self.shots = shots
        self.windows = windows
        self.settings = settings
        self.regionHistory = regionHistory
        self.pins = pins
        self.request = request
        self.startedAt = startedAt
        self.completion = completion
        desktop = shots.reduce(CGRect.null) { $0.union($1.frame) }
        previousApp = NSWorkspace.shared.frontmostApplication
    }

    // MARK: Presentation

    func present() {
        pointer = Coordinates.pointer
        for screen in NSScreen.screens {
            guard let shot = shots.first(where: { $0.displayID == screen.displayID }) else { continue }
            let window = OverlayWindow(screen: screen, shot: shot, session: self)
            overlayWindows.append(window)
        }
        applyPresetRegion()
        // A preset region with outputs completes without showing anything, and
        // one that opened a save panel must not cover it.
        if finished || awaitingPanel { return }
        updateCandidate()
        for window in overlayWindows { window.orderFrontRegardless() }
        // The overlay does not activate this app, so "another app became
        // active" is watched for directly (spec 01, 1.3).
        activationObserver = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main
        ) { [weak self] note in
            let app = note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            guard app?.processIdentifier != ProcessInfo.processInfo.processIdentifier else { return }
            self?.applicationDidResignActive()
        }
        // Key status goes to the display under the pointer so that keyboard
        // shortcuts work immediately.
        let keyWindow = overlayWindows.first { $0.shot.frame.contains(pointer) } ?? overlayWindows.first
        keyWindow?.makeKeyAndOrderFront(nil)
        keyWindow?.makeFirstResponder(keyWindow?.contentView)
        let elapsed = (CFAbsoluteTimeGetCurrent() - startedAt) * 1000
        Log.info(
            "Capture ready [\(Int(elapsed.rounded())) ms], displays: \(shots.count), keyboard: \(keyWindow?.isKeyWindow ?? false)")
    }

    private func applyPresetRegion() {
        switch request.region {
        case .interactive: break
        case .area(let rect): choose(rect.intersection(desktop))
        case .size(let size):
            let rect = CGRect(
                x: (pointer.x - size.width / 2).rounded(), y: (pointer.y - size.height / 2).rounded(),
                width: size.width, height: size.height)
            choose(SelectionGeometry.moved(rect, dx: 0, dy: 0, within: desktop))
        case .full: choose(desktop)
        case .activeScreen: choose(screenFrame(at: pointer))
        case .last:
            if let last = regionHistory.region(at: 0, loop: false) { choose(last.intersection(desktop)) }
        }
    }

    func screenFrame(at point: CGPoint) -> CGRect {
        shots.first { $0.frame.contains(point) }?.frame ?? shots.first?.frame ?? desktop
    }

    private func redraw() {
        for window in overlayWindows { window.contentView?.needsDisplay = true }
    }

    /// The rectangle drawn at full brightness.
    var activeRect: CGRect? { selection ?? candidate }

    var currentColorFormat: ColorFormat {
        let formats = settings.colorFormats
        return formats[colorFormatIndex % formats.count]
    }

    var magnifierVisible: Bool {
        // While annotating, the magnifier only appears on request.
        if state == .editing { return optionHeld }
        if case .creating = drag { return true }
        if case .resizing = drag { return true }
        if state == .noRegion { return true }
        if let selection, SelectionGeometry.handle(at: pointer, in: selection, tolerance: 6) != nil { return true }
        return optionHeld
    }
    private(set) var optionHeld = false

    // MARK: Pointer

    func pointerMoved(to point: CGPoint) {
        pointer = point
        if state == .noRegion && drag == nil { updateCandidate() }
        redraw()
    }

    private func updateCandidate() {
        guard settings.detectWindows, selection == nil else {
            candidate = nil
            return
        }
        let screen = screenFrame(at: pointer)
        // Front-most window under the pointer, clipped to its display so a
        // full-screen window never spills onto the next one (spec 01, 1.5).
        if let window = windows.first(where: { $0.frame.contains(pointer) }) {
            let clipped = window.frame.intersection(screen)
            candidate = clipped.isNull || clipped.isEmpty ? screen : clipped.integral
        } else {
            candidate = screen
        }
    }

    func mouseDown(at point: CGPoint, clickCount: Int) {
        pointer = point
        dragMoved = false
        if state == .editing, let tool, let selection {
            // In editing the mouse draws; the region is adjusted with the
            // keyboard only.
            guard selection.contains(point), tool != .text else { return }
            draftAnchor = local(point)
            draft = Annotation(tool: tool, style: currentStyle, points: [draftAnchor, draftAnchor])
            return
        }
        if let selection {
            if clickCount == 2, selection.contains(point) {
                finish(outputs: [.clipboard])
                return
            }
            if let handle = SelectionGeometry.handle(at: point, in: selection, tolerance: 6) {
                drag = .resizing(handle)
            } else if selection.contains(point) {
                drag = .moving(offset: CGPoint(x: point.x - selection.minX, y: point.y - selection.minY))
            } else {
                drag = .creating(anchor: point)
            }
        } else {
            drag = .creating(anchor: point)
        }
    }

    func mouseDragged(to point: CGPoint, shift: Bool) {
        pointer = point
        if var current = draft, let selection {
            // Keep the shape inside the selection.
            let clamped = CGPoint(
                x: min(max(point.x, selection.minX), selection.maxX),
                y: min(max(point.y, selection.minY), selection.maxY))
            var target = local(clamped)
            if current.tool.isFreehand {
                if shift, current.points.count >= 2 {
                    // Shift turns the stroke into a straight segment from the
                    // last free point.
                    current.points[current.points.count - 1] = target
                } else {
                    current.points.append(target)
                }
            } else {
                if shift { target = AnnotationGeometry.constrained(target, from: draftAnchor, tool: current.tool) }
                current.points[1] = target
            }
            draft = current
            redraw()
            return
        }
        guard let drag else { return }
        switch drag {
        case .creating(let anchor):
            // A small movement threshold keeps a plain click from turning into
            // a 1x1 selection.
            if !dragMoved && abs(point.x - anchor.x) < 3 && abs(point.y - anchor.y) < 3 { return }
            dragMoved = true
            selection = SelectionGeometry.rect(from: anchor, to: point, square: shift, within: desktop)
            candidate = nil
        case .moving(let offset):
            guard let selection else { return }
            dragMoved = true
            var target = CGPoint(x: (point.x - offset.x).rounded(), y: (point.y - offset.y).rounded())
            // Shift constrains the move to one axis.
            if shift {
                if abs(target.x - selection.minX) >= abs(target.y - selection.minY) {
                    target.y = selection.minY
                } else {
                    target.x = selection.minX
                }
            }
            self.selection = SelectionGeometry.moved(
                selection, dx: target.x - selection.minX, dy: target.y - selection.minY, within: desktop)
        case .resizing(let handle):
            guard let selection else { return }
            dragMoved = true
            self.selection = SelectionGeometry.resized(selection, handle: handle, to: point, within: desktop)
        }
        redraw()
    }

    func mouseUp(at point: CGPoint) {
        pointer = point
        if draft != nil {
            commitDraft()
            redraw()
            return
        }
        defer {
            drag = nil
            redraw()
        }
        guard let drag else { return }
        if case .creating = drag, !dragMoved {
            // A click without dragging takes the highlighted window.
            if selection == nil, let candidate { choose(candidate) }
            return
        }
        if selection != nil { regionChosen() }
    }

    func rightClick(at point: CGPoint) {
        pointer = point
        // A right click first ends whatever is being drawn or typed.
        commitPendingText?()
        commitDraft()
        switch CaptureStateMachine.next(from: state, on: .rightClick) {
        case .quit: cancel()
        case .stay(let next):
            state = next
            if next == .noRegion {
                selection = nil
                document.clear()
                tool = nil
                updateCandidate()
            }
            redraw()
        }
    }

    func middleClick(at point: CGPoint) {
        guard let selection, selection.contains(point) else { return }
        finish(outputs: [.pin])
    }

    private func choose(_ rect: CGRect) {
        guard !rect.isNull, rect.width >= 1, rect.height >= 1 else { return }
        selection = rect
        candidate = nil
        regionChosen()
    }

    private func regionChosen() {
        if case .stay(let next) = CaptureStateMachine.next(from: state, on: .regionChosen) { state = next }
        // A request that names its outputs finishes as soon as the region is
        // known (spec 04, 4.4).
        if !request.outputs.isEmpty { finish(outputs: request.orderedOutputs) }
    }

    // MARK: Keyboard

    func flagsChanged(_ flags: NSEvent.ModifierFlags) {
        let option = flags.contains(.option)
        if option != optionHeld {
            optionHeld = option
            redraw()
        }
    }

    /// Returns true when the key was handled.
    func keyDown(_ keyCode: UInt16, modifiers: KeyModifiers, isRepeat: Bool) -> Bool {
        switch (keyCode, modifiers) {
        case (KeyCode.escape, _):
            cancel()
        case (KeyCode.z, [.command]):
            undo()
        case (KeyCode.z, [.command, .shift]), (KeyCode.y, [.command]):
            redo()
        case (KeyCode.one, []) where state == .editing, (33, []) where state == .editing:
            adjustLineWidth(steps: -1)
        case (KeyCode.two, []) where state == .editing, (30, []) where state == .editing:
            adjustLineWidth(steps: 1)
        case (KeyCode.w, []) where state == .editing, (KeyCode.a, []) where state == .editing,
            (KeyCode.s, []) where state == .editing, (KeyCode.d, []) where state == .editing,
            (KeyCode.c, []) where state == .editing, (KeyCode.r, _) where state == .editing,
            (KeyCode.space, []) where state == .editing:
            // Letter shortcuts for choosing a region are off while annotating.
            return false
        case (KeyCode.returnKey, []), (KeyCode.keypadEnter, []), (KeyCode.c, [.command]):
            guard selection != nil else { return false }
            finish(outputs: [.clipboard])
        case (KeyCode.t, [.command]):
            guard selection != nil else { return false }
            finish(outputs: [.pin])
        case (KeyCode.s, [.command]):
            guard selection != nil else { return false }
            finish(outputs: [.fileDialog])
        case (KeyCode.s, [.command, .shift]):
            guard selection != nil else { return false }
            finish(outputs: [.quickSave])
        case (KeyCode.a, [.command]):
            // First press: the display under the pointer. Next press: all
            // displays. Then back again.
            let target = fullCycleAllScreens ? desktop : screenFrame(at: pointer)
            fullCycleAllScreens.toggle()
            selection = target
            candidate = nil
            if state == .noRegion { state = .region }
        case (KeyCode.space, []):
            guard selection == nil, let candidate else { return false }
            choose(candidate)
        case (KeyCode.r, []), (KeyCode.r, [.shift]):
            historyOffset += modifiers.contains(.shift) ? -1 : 1
            if historyOffset < 0 { historyOffset = 0 }
            guard let region = regionHistory.region(at: historyOffset, loop: false) else {
                historyOffset = max(0, regionHistory.regions.count - 1)
                return true
            }
            selection = region.intersection(desktop)
            candidate = nil
            if state == .noRegion { state = .region }
        case (KeyCode.c, []), (KeyCode.c, [.option]):
            // Option is what summons the magnifier, so C must also work while
            // it is held.
            guard state != .editing, magnifierVisible, let color = ImageComposer.color(at: pointer, in: shots) else { return false }
            let rgb = PixelColor(red: color.red, green: color.green, blue: color.blue)
            Output.copy(
                text: rgb.formatted(
                    currentColorFormat,
                    options: ColorFormatOptions(uppercaseHex: settings.uppercaseHex, omitHash: settings.omitHexHash)))
            cancel()
            return true
        case (KeyCode.w, []), (KeyCode.a, []), (KeyCode.s, []), (KeyCode.d, []):
            movePointer(keyCode)
        case (KeyCode.left, _), (KeyCode.right, _), (KeyCode.up, _), (KeyCode.down, _):
            guard let selection else { return false }
            let edge: SelectionEdge
            var dx: CGFloat = 0, dy: CGFloat = 0
            switch keyCode {
            case KeyCode.left: edge = .left; dx = -1
            case KeyCode.right: edge = .right; dx = 1
            case KeyCode.up: edge = .top; dy = -1
            default: edge = .bottom; dy = 1
            }
            if modifiers == [.command] {
                self.selection = SelectionGeometry.grown(selection, edge: edge, by: 1, within: desktop)
            } else if modifiers == [.shift] {
                self.selection = SelectionGeometry.shrunk(selection, edge: edge, by: 1)
            } else if modifiers.isEmpty {
                self.selection = SelectionGeometry.moved(selection, dx: dx, dy: dy, within: desktop)
            } else {
                return false
            }
        default:
            return false
        }
        redraw()
        return true
    }

    /// Shift alone switches the colour format while the magnifier is visible.
    func shiftTapped() {
        guard magnifierVisible else { return }
        colorFormatIndex = (colorFormatIndex + 1) % max(1, settings.colorFormats.count)
        redraw()
    }

    private func movePointer(_ keyCode: UInt16) {
        var target = pointer
        // One step is one physical pixel on the display under the pointer.
        let step = 1 / (shots.first { $0.frame.contains(pointer) }?.scale ?? 1)
        switch keyCode {
        case KeyCode.w: target.y -= step
        case KeyCode.s: target.y += step
        case KeyCode.a: target.x -= step
        default: target.x += step
        }
        target = CGPoint(
            x: min(max(target.x, desktop.minX), desktop.maxX - step),
            y: min(max(target.y, desktop.minY), desktop.maxY - step))
        CGWarpMouseCursorPosition(target)
        // Warping suppresses mouse events briefly unless re-associated.
        CGAssociateMouseAndMouseCursorPosition(1)
        pointerMoved(to: target)
    }

    // MARK: Ending

    func cancel(restoreFocus: Bool = true) {
        guard !finished else { return }
        finished = true
        dismiss(restoreFocus: restoreFocus)
        completion(.cancelled)
    }

    func toolbarAction(_ output: CaptureRequest.Output) {
        finish(outputs: [output])
    }

    private func finish(outputs: [CaptureRequest.Output]) {
        commitPendingText?()
        commitDraft()
        guard !finished, let selection, let base = baseImage() else { return }
        let output = AnnotationRenderer.compose(base, annotations: document.annotations)
        let title = windows.first?.title

        // The save panel needs the overlay out of the way but the session
        // alive, so it is handled before the session is torn down.
        if outputs.contains(.fileDialog) {
            for window in overlayWindows { window.orderOut(nil) }
            awaitingPanel = true
            // The panel's completion keeps the session alive until it ends.
            Output.saveWithPanel(output, settings: settings, windowTitle: title) { url in
                self.awaitingPanel = false
                guard !self.finished else { return }
                if url == nil && outputs.count == 1 {
                    // Cancelling the panel returns to the capture screen.
                    for window in self.overlayWindows { window.orderFrontRegardless() }
                    let key = self.overlayWindows.first { $0.shot.frame.contains(self.pointer) } ?? self.overlayWindows.first
                    key?.makeKeyAndOrderFront(nil)
                    key?.makeFirstResponder(key?.contentView)
                    return
                }
                self.deliver(output, outputs: outputs.filter { $0 != .fileDialog }, region: selection, title: title)
            }
            return
        }
        deliver(output, outputs: outputs, region: selection, title: title)
    }

    private func deliver(_ output: OutputImage, outputs: [CaptureRequest.Output], region: CGRect, title: String?) {
        finished = true
        // When the result is a pin that should take the keyboard, handing
        // focus back to the previous app would take it away again.
        let pinTakesFocus = outputs.contains(.pin) && settings.pinActivateOnCreate
        dismiss(restoreFocus: !pinTakesFocus)
        for target in outputs {
            switch target {
            case .clipboard:
                Output.copy(output)
            case .pin:
                let origin = settings.pinUseCapturePosition ? region.origin : nil
                pins.pin(output, origin: origin)
            case .quickSave:
                do {
                    let url = try Output.save(
                        output, inFolder: settings.quickSaveFolder, settings: settings, windowTitle: title)
                    Log.info("Quick save: \(url.lastPathComponent)")
                } catch {
                    Log.error("Quick save failed: \(error)")
                }
            case .file(let path):
                do {
                    try Output.write(output, to: Output.expand(path), quality: settings.imageQuality)
                } catch {
                    Log.error("Save to file failed: \(error)")
                }
            case .fileDialog:
                break
            }
        }
        if settings.autoSave {
            _ = try? Output.save(output, inFolder: settings.autoSaveFolder, settings: settings, windowTitle: title)
        }
        Log.info(
            "Capture done (\(Int(region.minX)), \(Int(region.minY)), \(Int(region.width)) x \(Int(region.height)))")
        completion(.completed(region: region))
    }

    private func dismiss(restoreFocus: Bool) {
        if let activationObserver { NSWorkspace.shared.notificationCenter.removeObserver(activationObserver) }
        activationObserver = nil
        for window in overlayWindows {
            window.orderOut(nil)
            window.close()
        }
        overlayWindows.removeAll()
        // Give focus back to whatever was in front before the capture.
        // Only needed when this app did become active, e.g. for a save panel.
        if restoreFocus, NSApp.isActive, let previousApp, previousApp.processIdentifier != ProcessInfo.processInfo.processIdentifier {
            previousApp.activate()
        }
    }

    /// Called when another application takes focus (spec 01, 1.3).
    func applicationDidResignActive() {
        // While a save panel of ours is up, the user may look elsewhere.
        guard settings.cancelOnDeactivate, !finished, !awaitingPanel else { return }
        // The user went to another app on purpose; do not pull them back.
        cancel(restoreFocus: false)
    }
}

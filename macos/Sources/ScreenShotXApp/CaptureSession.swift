import AppKit
import ScreenShotXCore

/// What the user did with a capture.
enum CaptureResult {
    case cancelled
    /// The capture was copied, saved or pinned ("successful", spec 01, 1.2).
    case completed(region: CGRect)
}

/// The mouse pointer as it was when the screen was frozen, kept apart from the
/// frozen picture so it can be shown or left out (spec 01, 1.7).
struct CursorLayer {
    let image: CGImage
    /// Where the pointer image sits, in global top-left-origin points.
    let frame: CGRect

    /// The pointer currently on screen.
    static func current() -> CursorLayer? {
        guard let cursor = NSCursor.currentSystem else { return nil }
        let size = cursor.image.size
        var rect = CGRect(origin: .zero, size: size)
        guard size.width > 0, let image = cursor.image.cgImage(forProposedRect: &rect, context: nil, hints: nil) else {
            return nil
        }
        let pointer = Coordinates.pointer
        return CursorLayer(
            image: image,
            frame: CGRect(x: pointer.x - cursor.hotSpot.x, y: pointer.y - cursor.hotSpot.y, width: size.width, height: size.height))
    }
}

/// One run of the capture screen: frozen frames on every display, a selection
/// shared by all of them, and the actions that end it (spec 01).
///
/// All geometry is in global top-left-origin points.
final class CaptureSession {
    enum Mode {
        case capture
        /// Blank screens to draw on instead of frozen ones (spec 01, 1.9).
        case whiteboard
    }

    /// What the pointer would do where it is, which decides its shape.
    enum PointerRole {
        case choose, move, moving, resize(SelectionHandle), draw, type, plain
    }

    /// The frames on screen: the live capture, or a history record.
    private(set) var shots: [DisplayShot]
    private let liveShots: [DisplayShot]
    let windows: [DetectedWindow]
    var settings: Settings
    let regionHistory: RegionHistory
    let mode: Mode
    let editor = AnnotationEditor()
    private let pins: PinManager
    private let history: CaptureHistory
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
            editor.translate(dx: old.minX - new.minX, dy: old.minY - new.minY)
        }
    }
    /// True while a save panel opened by this session is on screen.
    private var awaitingPanel = false
    private var activationObserver: NSObjectProtocol?
    /// The window or element under the pointer, offered as the region before
    /// one is chosen.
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
    private var lastDragPoint: CGPoint = .zero
    /// Space held during a drag moves the selection instead (spec 01, 1.4).
    private var spaceHeld = false

    private var baseCache: (rect: CGRect, cursor: Bool, generation: Int, image: OutputImage)?
    private var shotsGeneration = 0

    // The captured pointer (spec 01, 1.7).
    let cursorLayer: CursorLayer?
    private(set) var cursorShown: Bool

    // Element detection (spec 01, 1.5).
    private(set) var elementMode: Bool
    private let detector = ElementDetector()
    /// Called after the session ended because element detection was asked for
    /// without the Accessibility permission.
    var onNeedsAccessibility: (() -> Void)?

    // Capture history replay (spec 01, 1.8).
    private var historyNames: [String]?
    private var historyIndex: Int?

    /// Space hides and shows the toolbar (spec 02, 2.1).
    private(set) var toolbarHidden = false
    /// A short message shown on the capture screen for a moment.
    private(set) var notice: String?
    private var noticeGeneration = 0
    private var lastEscape: TimeInterval = 0

    var tool: AnnotationTool? { editor.tool }

    /// The unannotated pixels of the current selection, cached per rectangle.
    /// The captured pointer belongs to the live capture, not to a replayed one.
    var cursorVisible: Bool { cursorShown && cursorLayer != nil && historyIndex == nil }

    func baseImage() -> OutputImage? {
        guard let selection else { return nil }
        let withCursor = cursorVisible
        if let baseCache, baseCache.rect == selection, baseCache.cursor == withCursor,
            baseCache.generation == shotsGeneration
        {
            return baseCache.image
        }
        guard let cropped = ImageComposer.crop(selection, from: shots) else { return nil }
        var image = OutputImage(image: cropped.image, scale: cropped.scale)
        if withCursor, let cursorLayer, cursorLayer.frame.intersects(selection) {
            image = ImageComposer.overlay(cursorLayer, on: image, origin: selection.origin)
        }
        baseCache = (selection, withCursor, shotsGeneration, image)
        return image
    }

    func shot(for displayID: CGDirectDisplayID) -> DisplayShot? {
        shots.first { $0.displayID == displayID }
    }

    private func local(_ point: CGPoint) -> CGPoint {
        guard let selection else { return point }
        return CGPoint(x: point.x - selection.minX, y: point.y - selection.minY)
    }

    /// Keeps the state in step with whether a tool is selected.
    private func syncState() {
        guard selection != nil else { return }
        state = editor.tool == nil ? .region : .editing
    }

    func selectTool(_ newTool: AnnotationTool, toggle: Bool = true) {
        guard selection != nil else { return }
        editor.select(newTool, toggle: toggle)
        syncState()
        redraw()
    }

    func setColor(_ color: PixelColor) { editor.setColor(color) }
    func adjustLineWidth(steps: Int) { editor.adjustSize(steps: steps) }
    func undo() { editor.undo() }
    func redo() { editor.redo() }

    /// Adds a text annotation at a point in the selection's own space.
    func addText(_ text: String, at point: CGPoint) { editor.addText(text, at: point) }

    private func showNotice(_ text: String) {
        notice = text
        noticeGeneration += 1
        let token = noticeGeneration
        redraw()
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.6) { [weak self] in
            guard let self, token == self.noticeGeneration else { return }
            self.notice = nil
            self.redraw()
        }
    }

    /// The union of all displays.
    let desktop: CGRect

    init(
        shots: [DisplayShot], windows: [DetectedWindow], settings: Settings, regionHistory: RegionHistory,
        pins: PinManager, history: CaptureHistory, request: CaptureRequest, mode: Mode = .capture,
        cursorLayer: CursorLayer? = nil, startedAt: CFAbsoluteTime, completion: @escaping (CaptureResult) -> Void
    ) {
        self.shots = shots
        liveShots = shots
        self.windows = windows
        self.settings = settings
        self.regionHistory = regionHistory
        self.pins = pins
        self.history = history
        self.request = request
        self.mode = mode
        self.cursorLayer = cursorLayer
        cursorShown = settings.captureCursor
        elementMode = settings.detectElements && ElementDetector.isTrusted
        self.startedAt = startedAt
        self.completion = completion
        desktop = shots.reduce(CGRect.null) { $0.union($1.frame) }
        previousApp = NSWorkspace.shared.frontmostApplication
        editor.onChange = { [weak self] in self?.redraw() }
        detector.onResult = { [weak self] frame in self?.elementFound(frame) }
    }

    // MARK: Presentation

    func present() {
        pointer = Coordinates.pointer
        for screen in NSScreen.screens {
            guard let shot = shots.first(where: { $0.displayID == screen.displayID }) else { continue }
            let window = OverlayWindow(screen: screen, displayID: shot.displayID, frame: shot.frame, session: self)
            overlayWindows.append(window)
        }
        if mode == .whiteboard {
            // Straight into drawing, with nothing else on screen.
            selection = desktop
            editor.select(.pencil, toggle: false)
            state = .editing
            toolbarHidden = true
        } else {
            applyPresetRegion()
        }
        // A preset region with outputs completes without showing anything, and
        // one that opened a save panel must not cover it.
        if finished || awaitingPanel { return }
        updateCandidate()
        for window in overlayWindows { window.orderFrontRegardless() }
        watchForOtherApps()
        // Key status goes to the display under the pointer so that keyboard
        // shortcuts work immediately.
        let keyWindow = overlayWindows.first { $0.displayFrame.contains(pointer) } ?? overlayWindows.first
        keyWindow?.makeKeyAndOrderFront(nil)
        keyWindow?.makeFirstResponder(keyWindow?.contentView)
        let elapsed = (CFAbsoluteTimeGetCurrent() - startedAt) * 1000
        Log.info(
            "Capture ready [\(Int(elapsed.rounded())) ms], displays: \(shots.count), keyboard: \(keyWindow?.isKeyWindow ?? false)")
    }

    /// The overlay does not activate this app, so "another app became active"
    /// is watched for directly (spec 01, 1.3).
    private func watchForOtherApps() {
        guard activationObserver == nil else { return }
        activationObserver = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main
        ) { [weak self] note in
            let app = note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            guard app?.processIdentifier != ProcessInfo.processInfo.processIdentifier else { return }
            self?.applicationDidResignActive()
        }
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
        case .activeWindow:
            let ownPID = ProcessInfo.processInfo.processIdentifier
            if let front = windows.first(where: { $0.ownerPID != ownPID }) { choose(front.frame.intersection(desktop).integral) }
        }
    }

    func screenFrame(at point: CGPoint) -> CGRect {
        shots.first { $0.frame.contains(point) }?.frame ?? shots.first?.frame ?? desktop
    }

    private func redraw() {
        for window in overlayWindows {
            window.contentView?.needsDisplay = true
            (window.contentView as? OverlayView)?.updateCursor()
        }
    }

    var toolbarVisible: Bool { selection != nil && !toolbarHidden }

    func pointerRole(at point: CGPoint) -> PointerRole {
        if let drag {
            switch drag {
            case .creating: return .choose
            case .moving: return .moving
            case .resizing(let handle): return .resize(handle)
            }
        }
        guard let selection else { return .choose }
        if state == .editing {
            guard selection.contains(point) else { return .plain }
            return tool == .text ? .type : .draw
        }
        if let handle = SelectionGeometry.handle(at: point, in: selection, tolerance: 6) { return .resize(handle) }
        return selection.contains(point) ? .move : .choose
    }

    /// The rectangle drawn at full brightness.
    var activeRect: CGRect? { selection ?? candidate }

    var currentColorFormat: ColorFormat {
        let formats = settings.colorFormats
        return formats[colorFormatIndex % formats.count]
    }

    var magnifierVisible: Bool {
        if mode == .whiteboard { return false }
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
        guard settings.detectWindows || elementMode, selection == nil else {
            candidate = nil
            return
        }
        let screen = screenFrame(at: pointer)
        // Front-most window under the pointer, clipped to its display so a
        // full-screen window never spills onto the next one (spec 01, 1.5).
        if let window = windows.first(where: { $0.frame.contains(pointer) }) {
            let clipped = window.frame.intersection(screen)
            let frame = clipped.isNull || clipped.isEmpty ? screen : clipped.integral
            // Keep showing an element of the same window until the answer for
            // the new position arrives, so the highlight does not flicker.
            if !(elementMode && elementWindow == frame && candidate.map(frame.contains) == true) { candidate = frame }
            elementWindow = frame
            if elementMode, window.ownerPID != ProcessInfo.processInfo.processIdentifier, historyIndex == nil {
                detector.query(at: pointer, pid: window.ownerPID)
            }
        } else {
            candidate = screen
            elementWindow = nil
        }
    }

    /// The frame of the window the current element query belongs to.
    private var elementWindow: CGRect?

    private func elementFound(_ frame: CGRect?) {
        guard elementMode, state == .noRegion, selection == nil, drag == nil, let elementWindow else { return }
        let clipped = frame.map { $0.intersection(elementWindow).integral }
        if let clipped, !clipped.isNull, clipped.width >= 2, clipped.height >= 2, clipped.contains(pointer) {
            candidate = clipped
        } else {
            candidate = elementWindow
        }
        redraw()
    }

    /// Tab before a region is chosen (spec 01, 1.5).
    private func toggleElementMode() {
        if elementMode {
            elementMode = false
            detector.cancel()
            showNotice(L("Detecting windows"))
        } else if ElementDetector.isTrusted {
            elementMode = true
            showNotice(L("Detecting interface elements"))
        } else {
            // The system prompt cannot be shown over the capture screen.
            let callback = onNeedsAccessibility
            cancel()
            callback?()
            return
        }
        updateCandidate()
    }

    // MARK: History replay

    /// `,` and `.`: show an earlier capture, with its region and annotations,
    /// ready to be edited further (spec 01, 1.8).
    private func stepHistory(_ delta: Int) {
        guard mode == .capture else { return }
        // Replaying replaces what is on screen; unsaved drawing would be lost.
        if historyIndex == nil, !editor.document.isEmpty || editor.isDrawing {
            showNotice(L("Undo or output the annotations before replaying history"))
            return
        }
        editor.finishPending()
        let names = historyNames ?? history.recordNames()
        historyNames = names
        let now = liveShots.map { (frame: $0.frame, scale: Double($0.scale)) }
        var index = (historyIndex ?? names.count) + delta
        while index >= 0 && index < names.count {
            // Records made with another display arrangement are passed over.
            if let loaded = history.load(names[index]), loaded.record.matches(displays: now) {
                show(loaded.record, shots: loaded.shots)
                historyIndex = index
                showNotice(L("History %d of %d", names.count - index, names.count))
                return
            }
            index += delta
        }
        if index >= names.count, historyIndex != nil {
            // Past the newest record: back to the live capture.
            editor.finishPending()
            editor.select(nil)
            shots = liveShots
            shotsGeneration += 1
            historyIndex = nil
            selection = nil
            editor.document = AnnotationDocument()
            state = .noRegion
            updateCandidate()
            showNotice(L("Current screen"))
        } else {
            showNotice(names.isEmpty ? L("No capture history yet") : L("No more history"))
        }
    }

    private func show(_ record: CaptureRecord, shots recorded: [DisplayShot]) {
        editor.finishPending()
        editor.select(nil)
        // Same order and display identifiers as the windows on screen.
        shots = liveShots.map { live in
            guard let match = recorded.first(where: { $0.frame == live.frame }) else { return live }
            return DisplayShot(displayID: live.displayID, frame: live.frame, scale: match.scale, image: match.image)
        }
        shotsGeneration += 1
        // Clear first: assigning a selection shifts the annotations that are
        // there, and the record's annotations are already in place.
        selection = nil
        selection = record.selection.intersection(desktop)
        editor.document = record.annotations
        candidate = nil
        state = .region
    }

    func mouseDown(at point: CGPoint, clickCount: Int) {
        pointer = point
        dragMoved = false
        lastDragPoint = point
        if state == .editing, let tool, let selection {
            // In editing the mouse draws; the region is adjusted with the
            // keyboard only.
            guard selection.contains(point), tool != .text else { return }
            editor.begin(at: local(point))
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
        let delta = CGPoint(x: point.x - lastDragPoint.x, y: point.y - lastDragPoint.y)
        lastDragPoint = point
        if editor.isDrawing, let selection {
            editor.drag(to: local(point), shift: shift, within: CGRect(origin: .zero, size: selection.size))
            return
        }
        if spaceHeld, case .creating(let anchor) = drag, let selection {
            // Space: move the whole selection, then carry on from there.
            let moved = SelectionGeometry.moved(selection, dx: delta.x, dy: delta.y, within: desktop)
            drag = .creating(
                anchor: CGPoint(x: anchor.x + moved.minX - selection.minX, y: anchor.y + moved.minY - selection.minY))
            self.selection = moved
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
        if editor.isDrawing {
            editor.end()
            redraw()
            return
        }
        defer {
            drag = nil
            spaceHeld = false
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
        editor.finishPending()
        // The whiteboard has no region to go back to.
        if mode == .whiteboard { return }
        switch CaptureStateMachine.next(from: state, on: .rightClick) {
        case .quit: cancel()
        case .stay(let next):
            state = next
            if next == .noRegion {
                selection = nil
                editor.select(nil)
                editor.document = AnnotationDocument()
                toolbarHidden = false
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

    func keyUp(_ keyCode: UInt16) {
        if keyCode == KeyCode.space { spaceHeld = false }
    }

    /// Returns true when the key was handled.
    func keyDown(_ keyCode: UInt16, modifiers: KeyModifiers, isRepeat: Bool) -> Bool {
        let editing = state == .editing
        // Keys that switch something must not flip back and forth while held.
        let switches: Set<UInt16> = [KeyCode.escape, KeyCode.space, KeyCode.grave, KeyCode.tab, KeyCode.v]
        if isRepeat, switches.contains(keyCode) || (keyCode == KeyCode.one && modifiers == [.shift]) {
            // Space held during a drag is the exception: it is a hold.
            return true
        }
        if mode == .whiteboard {
            // Nothing that would change the region applies to a whiteboard.
            let regionKeys: Set<UInt16> = [
                KeyCode.r, KeyCode.comma, KeyCode.period, KeyCode.left, KeyCode.right, KeyCode.up, KeyCode.down,
                KeyCode.grave, KeyCode.tab,
            ]
            if regionKeys.contains(keyCode) && !(keyCode == KeyCode.tab) { return false }
            if keyCode == KeyCode.a && modifiers == [.command] { return false }
        }
        switch (keyCode, modifiers) {
        case (KeyCode.escape, _):
            if mode == .whiteboard {
                // One Esc is too easy to hit while drawing (spec 01, 1.9).
                let now = ProcessInfo.processInfo.systemUptime
                if now - lastEscape > 0.7 {
                    lastEscape = now
                    showNotice(L("Press Esc again to leave the whiteboard"))
                    return true
                }
            }
            cancel()
        case (KeyCode.z, [.command]):
            undo()
        case (KeyCode.z, [.command, .shift]), (KeyCode.y, [.command]):
            redo()
        case (KeyCode.one, []) where editing, (KeyCode.leftBracket, []) where editing:
            adjustLineWidth(steps: -1)
        case (KeyCode.two, []) where editing, (KeyCode.rightBracket, []) where editing:
            adjustLineWidth(steps: 1)
        case (KeyCode.tab, []):
            // Tab means different things before and after the region is set
            // (spec 04, 4.3).
            if editing {
                editor.selectSibling()
            } else if selection == nil {
                toggleElementMode()
                return true
            } else {
                return false
            }
        case (KeyCode.t, []) where selection != nil:
            selectTool(.text, toggle: false)
        case (KeyCode.b, []) where selection != nil:
            selectTool(.pencil, toggle: false)
        case (KeyCode.e, []) where selection != nil:
            selectTool(.eraser, toggle: false)
        case (KeyCode.c, [.option]) where editing:
            // Take the colour under the pointer as the pen colour.
            guard let color = ImageComposer.color(at: pointer, in: shots) else { return false }
            setColor(PixelColor(red: color.red, green: color.green, blue: color.blue))
        case (KeyCode.space, []):
            if drag != nil {
                spaceHeld = true
                return true
            }
            if selection == nil {
                guard let candidate else { return false }
                choose(candidate)
            } else {
                toolbarHidden.toggle()
            }
        case (KeyCode.w, []) where editing, (KeyCode.a, []) where editing,
            (KeyCode.s, []) where editing, (KeyCode.d, []) where editing,
            (KeyCode.c, []) where editing, (KeyCode.r, _) where editing, (KeyCode.v, []) where editing:
            // Letter shortcuts for choosing a region are off while annotating.
            return false
        case (KeyCode.comma, []):
            stepHistory(-1)
            return true
        case (KeyCode.period, []):
            stepHistory(1)
            return true
        case (KeyCode.grave, []), (KeyCode.one, [.shift]):
            guard cursorLayer != nil, historyIndex == nil else {
                showNotice(historyIndex == nil ? L("The pointer was not captured") : L("A replayed capture has no pointer"))
                return true
            }
            cursorShown.toggle()
            showNotice(cursorShown ? L("Pointer shown") : L("Pointer hidden"))
        case (KeyCode.v, []):
            guard let selection else { return false }
            Output.copy(text: "\(Int(selection.width.rounded())) × \(Int(selection.height.rounded()))")
            showNotice(L("Size copied"))
        case (KeyCode.p, [.command]):
            guard selection != nil else { return false }
            finish(outputs: [.print])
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

    /// The pointer left the capture screen's text field for another display.
    func commitPendingText() { editor.commitPendingText?() }

    private func finish(outputs: [CaptureRequest.Output]) {
        editor.finishPending()
        guard !finished, let selection, let base = baseImage() else { return }
        let output = AnnotationRenderer.compose(base, annotations: editor.document.annotations)
        let ownPID = ProcessInfo.processInfo.processIdentifier
        let title = windows.first { $0.ownerPID != ownPID }?.title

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
                    self.watchForOtherApps()
                    let key = self.overlayWindows.first { $0.displayFrame.contains(self.pointer) } ?? self.overlayWindows.first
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
                if settings.playSoundOnCopy { Sounds.playCapture() }
            case .ocr:
                // The first recognition after a restart can take the system a
                // long time to prepare; say that something is happening.
                Toast.show(L("Recognizing text…"), seconds: 120)
                TextRecognizer.recognize(output.image) { text in
                    if text.isEmpty {
                        NSSound.beep()
                        Toast.show(L("No text found"))
                    } else {
                        Output.copy(text: text)
                        Toast.show(L("Text copied (%d characters)", text.count))
                    }
                }
            case .print:
                Printing.print(output)
            case .pin:
                let origin = settings.pinUseCapturePosition ? region.origin : nil
                pins.pin(output, origin: origin)
            case .quickSave:
                do {
                    let url = try Output.save(
                        output, inFolder: settings.quickSaveFolder, settings: settings, windowTitle: title)
                    Log.info("Quick save: \(url.lastPathComponent)")
                    if settings.playSoundOnQuickSave { Sounds.playCapture() }
                    if settings.quickSaveNotification {
                        Notifier.shared.post(title: L("Capture saved"), body: url.path, revealPath: url.path)
                    }
                } catch {
                    Log.error("Quick save failed: \(error)")
                    Notifier.shared.post(title: L("Quick save failed"), body: error.localizedDescription)
                }
            case .file(let path):
                do {
                    try Output.write(output, to: Output.expand(path), quality: settings.imageQuality)
                } catch {
                    Log.error("Save to file failed: \(error)")
                    Notifier.shared.post(title: L("The capture could not be saved"), body: path)
                }
            case .fileDialog:
                break
            }
        }
        if settings.autoSave {
            _ = try? Output.save(output, inFolder: settings.autoSaveFolder, settings: settings, windowTitle: title)
        }
        if mode == .capture {
            history.add(
                shots: shots, selection: region, annotations: editor.document, limit: settings.maxHistoryRecords)
        }
        Log.info(
            "Capture done (\(Int(region.minX)), \(Int(region.minY)), \(Int(region.width)) x \(Int(region.height)))")
        completion(.completed(region: region))
    }

    private func dismiss(restoreFocus: Bool) {
        if let activationObserver { NSWorkspace.shared.notificationCenter.removeObserver(activationObserver) }
        activationObserver = nil
        detector.cancel()
        AnnotationRenderer.resetCache()
        NSCursor.arrow.set()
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

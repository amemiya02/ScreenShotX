import AppKit
import ScreenShotXCore

/// Owns every pin: creation, the close / hide / destroy distinction, and
/// persistence across launches (spec 03, 3.4 and 3.7).
final class PinManager {
    var settings: Settings {
        didSet { closed.limit = settings.maxRecoverableClosedPins }
    }
    /// Every pin of every group, back to front: the last one is on top.
    private(set) var windows: [PinWindow] = []
    private var closed: ClosedPinStack
    private var manifest = PinManifest()
    /// Pins of the last session whose image could not be loaded. They stay in
    /// the manifest and their files are left alone (spec 03, 3.7).
    private var unloadedRecords: [PinRecord] = []
    /// Bitmaps of closed pins, so they can come back even without a backup file.
    private var closedImages: [UUID: (image: CGImage, scale: CGFloat)] = [:]
    /// Set when the manifest on disk could not be read. Clean-up is skipped so
    /// nothing that might still be wanted is deleted.
    private var cleanupBlocked = false
    private var manifestURL: URL { AppInfo.pinsDirectory.appendingPathComponent("manifest.json") }
    var onChange: (() -> Void)?
    var onOpenSettings: (() -> Void)?

    init(settings: Settings) {
        self.settings = settings
        closed = ClosedPinStack(limit: settings.maxRecoverableClosedPins)
    }

    /// Pins of the current group.
    private var currentWindows: [PinWindow] { windows.filter { $0.record.group == manifest.currentGroup } }
    var visibleCount: Int { currentWindows.count }
    var allHidden: Bool { manifest.allHidden }
    var groups: [String] { manifest.groups }
    var currentGroup: String { manifest.currentGroup }
    func count(inGroup group: String) -> Int { windows.filter { $0.record.group == group }.count }

    /// Frames of the pins on screen, front first, for window detection during
    /// a capture (spec 01, 1.5).
    var visibleFrames: [CGRect] {
        manifest.allHidden ? [] : currentWindows.reversed().map(\.pinFrame)
    }

    /// Edges a dragged pin can line up with: the other pins and the displays.
    func snapGuides(excluding pin: PinWindow) -> [CGRect] {
        currentWindows.filter { $0 !== pin }.map(\.pinFrame) + NSScreen.screens.map(\.cgFrame)
    }

    /// Called when a pin takes the keyboard: it is now the front one. The
    /// order is saved with the manifest (spec 03, 3.7).
    func bringToFront(_ window: PinWindow) {
        guard let index = windows.firstIndex(where: { $0 === window }), index != windows.count - 1 else { return }
        windows.remove(at: index)
        windows.append(window)
        persist()
    }

    // MARK: Creation

    /// Pins an image. `origin` is the top-left corner in global points; nil
    /// centres the pin on the primary screen (observed reference behaviour for
    /// pins that do not come from a capture).
    @discardableResult
    func pin(_ output: OutputImage, kind: PinKind = .image, origin: CGPoint? = nil, sourceText: String? = nil)
        -> PinWindow?
    {
        let identifier = UUID()
        let fileName = identifier.uuidString + ".png"
        let size = output.pointSize
        let position = origin ?? centeredOrigin(for: size)
        var record = PinRecord(
            id: identifier, kind: kind, imageFile: fileName, origin: position, baseSize: size,
            sourceText: sourceText)
        record.opacity = settings.pinDefaultOpacity
        record.shadow = settings.pinShadow
        record.smoothScaling = settings.pinSmoothScaling
        record.group = manifest.currentGroup

        if settings.autoBackup {
            do {
                try Output.write(output, to: AppInfo.pinsDirectory.appendingPathComponent(fileName), quality: -1)
            } catch {
                Log.error("Could not back up pin \(identifier): \(error)")
            }
        }
        let window = PinWindow(record: record, image: output.image, imageScale: output.scale, manager: self)
        windows.append(window)
        show(window, activate: settings.pinActivateOnCreate)
        persist()
        Log.info("Pin created (\(Int(size.width))x\(Int(size.height)) pt, kind \(kind.rawValue))")
        return window
    }

    /// The pin key: bring back the most recently closed pin if there is one,
    /// otherwise pin what is on the clipboard.
    func pinFromClipboardOrRestore() {
        if let record = closed.pop() {
            restore(record)
            return
        }
        pinClipboard(at: nil)
    }

    func pinClipboard(at origin: CGPoint?) {
        let snapshot = PinRendering.snapshot()
        switch ClipboardClassifier.classify(snapshot, settings: settings) {
        case .image:
            if let output = PinRendering.image() { pin(output, origin: origin) }
        case .imageFiles(let paths):
            pinFiles(paths, at: origin)
        case .color(let color):
            if let output = PinRendering.image(fromColor: color, settings: settings) {
                pin(output, kind: .color, origin: origin, sourceText: snapshot.text)
            }
        case .html(let html):
            let output =
                PinRendering.image(fromHTML: html, settings: settings)
                ?? snapshot.text.flatMap { PinRendering.image(fromText: $0, settings: settings) }
            if let output { pin(output, kind: .text, origin: origin, sourceText: snapshot.text) }
        case .text(let text):
            pinText(text, at: origin)
        case .nothing:
            Log.info("Pin requested but the clipboard holds nothing that can be pinned")
            NSSound.beep()
        }
    }

    func pinText(_ text: String, at origin: CGPoint?) {
        // Leading and trailing blank space is not rendered, but the original
        // text is kept for "copy text".
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, let output = PinRendering.image(fromText: trimmed, settings: settings) else { return }
        pin(output, kind: .text, origin: origin, sourceText: text)
    }

    func pinFiles(_ paths: [String], at origin: CGPoint?) {
        var offset: CGFloat = 0
        for path in paths {
            guard let output = PinRendering.image(fromFile: path) else {
                Log.warning("Not an image file: \((path as NSString).lastPathComponent)")
                continue
            }
            let base = origin ?? centeredOrigin(for: output.pointSize)
            pin(output, origin: CGPoint(x: base.x + offset, y: base.y + offset))
            offset += 24
        }
    }

    private func centeredOrigin(for size: CGSize) -> CGPoint {
        let frame = NSScreen.screens.first?.cgFrame ?? CGRect(x: 0, y: 0, width: 1440, height: 900)
        return CGPoint(x: (frame.midX - size.width / 2).rounded(), y: (frame.midY - size.height / 2).rounded())
    }

    private func show(_ window: PinWindow, activate: Bool) {
        // A new or restored pin that stayed invisible would look like a
        // failure, so pinning ends "hide all".
        if manifest.allHidden { setAllHidden(false) }
        if window.record.group != manifest.currentGroup { switchGroup(window.record.group, flash: false) }
        if activate {
            window.makeKeyAndOrderFront(nil)
        } else {
            window.orderFrontRegardless()
        }
    }

    // MARK: Close, hide, destroy

    /// Closing removes the window but keeps the pin recoverable until the
    /// limit is exceeded.
    func close(_ window: PinWindow) {
        guard let index = windows.firstIndex(where: { $0 === window }) else { return }
        window.endAnnotation()
        windows.remove(at: index)
        window.orderOut(nil)
        closedImages[window.record.id] = (window.image, window.imageScale)
        for evicted in closed.push(window.record) {
            closedImages[evicted.id] = nil
            deleteFile(of: evicted)
        }
        persist()
    }

    func destroy(_ window: PinWindow) {
        guard let index = windows.firstIndex(where: { $0 === window }) else { return }
        window.endAnnotation()
        windows.remove(at: index)
        window.orderOut(nil)
        deleteFile(of: window.record)
        persist()
    }

    private func restore(_ record: PinRecord) {
        guard let kept = closedImages.removeValue(forKey: record.id) else {
            Log.warning("Closed pin \(record.id) has no image in memory; pinning the clipboard instead")
            pinClipboard(at: nil)
            return
        }
        var record = record
        // A group that was closed in the meantime cannot take the pin back.
        if !manifest.groups.contains(record.group) { record.group = manifest.currentGroup }
        let window = PinWindow(record: record, image: kept.image, imageScale: kept.scale, manager: self)
        windows.append(window)
        show(window, activate: settings.pinActivateOnCreate)
        persist()
    }

    func setAllHidden(_ hidden: Bool?) {
        let target = hidden ?? !manifest.allHidden
        manifest.allHidden = target
        refreshVisibility()
        persist()
    }

    /// Shows the pins of the current group, back to front so that their order
    /// is kept, and hides the rest. Showing never takes the keyboard away from
    /// whatever the user is doing (spec 03, 3.4).
    private func refreshVisibility() {
        for window in windows {
            if window.record.group == manifest.currentGroup && !manifest.allHidden {
                window.orderFrontRegardless()
            } else {
                window.endAnnotation()
                window.orderOut(nil)
            }
        }
    }

    /// Destroys every pin of the current group.
    func clearGroup() {
        destroyPins(inGroup: manifest.currentGroup)
        persist()
    }

    private func destroyPins(inGroup group: String) {
        for window in windows where window.record.group == group {
            window.endAnnotation()
            window.orderOut(nil)
            deleteFile(of: window.record)
        }
        windows.removeAll { $0.record.group == group }
    }

    // MARK: Groups (spec 03, 3.5)

    func switchGroup(_ name: String, flash: Bool = true) {
        guard manifest.groups.contains(name) else {
            Log.warning("No pin group named '\(name)'")
            NSSound.beep()
            return
        }
        manifest.currentGroup = name
        // Switching is a request to see that group.
        manifest.allHidden = false
        refreshVisibility()
        if flash && settings.pinFlashOnGroupSwitch { flashCurrentGroup() }
        persist()
        Log.info("Pin group: \(name) (\(visibleCount) pins)")
    }

    func switchToNextGroup() {
        guard manifest.groups.count > 1 else {
            Toast.show(L("There is only one pin group"))
            return
        }
        switchGroup(manifest.nextGroup)
        Toast.show(L("Pin group: %@", manifest.currentGroup))
    }

    @discardableResult
    func createGroup(_ name: String, switchTo: Bool = true) -> Bool {
        do {
            try manifest.addGroup(name)
        } catch {
            Log.warning("Pin group '\(name)' not created: \(error)")
            NSSound.beep()
            return false
        }
        if switchTo { switchGroup(PinManifest.normalized(name), flash: false) } else { persist() }
        return true
    }

    /// Closing a group destroys its pins.
    @discardableResult
    func closeGroup(_ name: String) -> Bool {
        do {
            try manifest.removeGroup(name)
        } catch {
            Log.warning("Pin group '\(name)' not closed: \(error)")
            NSSound.beep()
            return false
        }
        destroyPins(inGroup: name)
        refreshVisibility()
        persist()
        return true
    }

    @discardableResult
    func renameGroup(_ old: String, to new: String) -> Bool {
        do {
            try manifest.renameGroup(old, to: new)
        } catch {
            Log.warning("Pin group '\(old)' not renamed: \(error)")
            NSSound.beep()
            return false
        }
        let name = PinManifest.normalized(new)
        for window in windows where window.record.group == old { window.record.group = name }
        persist()
        return true
    }

    func move(_ window: PinWindow, toGroup group: String) {
        guard manifest.groups.contains(group), window.record.group != group else { return }
        window.endAnnotation()
        window.record.group = group
        // On top of the pins already in that group.
        if let index = windows.firstIndex(where: { $0 === window }) {
            windows.remove(at: index)
            windows.append(window)
        }
        refreshVisibility()
        persist()
    }

    /// A brief fade so the user sees which pins just appeared.
    private func flashCurrentGroup() {
        for window in currentWindows {
            let target = CGFloat(window.record.opacity) / 100
            window.alphaValue = target * 0.35
            NSAnimationContext.runAnimationGroup { context in
                context.duration = 0.35
                window.animator().alphaValue = target
            }
        }
    }

    // MARK: Click-through, thumbnails, placement

    /// The click-through hotkey (spec 03, 3.3): the pin under the pointer
    /// switches; with no pin there, every pin takes the mouse again.
    func toggleClickThrough(forceOff: Bool = false) {
        let pointer = Coordinates.pointer
        if !forceOff, !manifest.allHidden,
            let target = currentWindows.last(where: { $0.pinFrame.contains(pointer) })
        {
            target.endAnnotation()
            target.record.clickThrough.toggle()
            target.apply()
            Toast.show(
                target.record.clickThrough ? L("Click-through on: the pin ignores the mouse") : L("Click-through off"),
                near: pointer)
        } else {
            let affected = windows.filter(\.record.clickThrough)
            for window in affected {
                window.record.clickThrough = false
                window.apply()
            }
            Toast.show(affected.isEmpty ? L("No pin is click-through") : L("Click-through off for all pins"))
        }
        persist()
    }

    var hasClickThroughPins: Bool { windows.contains(where: \.record.clickThrough) }

    /// Shift + double-click: shrink the pin to a small square around `point`,
    /// or bring it back (spec 03, 3.3).
    func toggleThumbnail(_ window: PinWindow, at point: CGPoint?) {
        window.endAnnotation()
        if window.record.thumbnail {
            window.record.thumbnail = false
        } else {
            let size = window.record.displaySize
            let anchor = point.map { CGPoint(x: $0.x - window.record.origin.x, y: $0.y - window.record.origin.y) }
            window.record.thumbnailAnchor = CGPoint(
                x: min(max(anchor?.x ?? size.width / 2, 0), size.width),
                y: min(max(anchor?.y ?? size.height / 2, 0), size.height))
            window.record.thumbnail = true
        }
        window.apply()
        persist()
    }

    /// Moves pins that no display shows any more back into view (spec 03).
    func restoreOffscreenPins() {
        let screens = NSScreen.screens.map(\.cgFrame)
        guard let primary = screens.first else { return }
        var moved = 0
        for window in windows {
            let frame = window.pinFrame
            // Enough of the pin must be on a display to grab it.
            let reachable = screens.contains { $0.intersection(frame).width >= 24 && $0.intersection(frame).height >= 24 }
            guard !reachable else { continue }
            let offset = CGFloat(moved % 8) * 24
            let target = CGPoint(
                x: (primary.midX - frame.width / 2 + offset).rounded(), y: (primary.midY - frame.height / 2 + offset).rounded())
            window.record.origin.x += target.x - frame.minX
            window.record.origin.y += target.y - frame.minY
            window.apply()
            moved += 1
        }
        Toast.show(
            moved == 0
                ? L("Every pin is already on a display")
                : moved == 1 ? L("1 pin moved back") : L("%d pins moved back", moved))
        if moved > 0 { persist() }
    }

    /// Replaces a pin's bitmap and its backup file.
    func replaceImage(of window: PinWindow, with output: OutputImage) {
        window.replaceImage(output)
        if settings.autoBackup {
            do {
                try Output.write(
                    output, to: AppInfo.pinsDirectory.appendingPathComponent(window.record.imageFile), quality: -1)
            } catch {
                Log.error("Could not back up pin \(window.record.id): \(error)")
            }
        }
        persist()
    }

    /// An image was dropped on a pin (spec 03, 3.3).
    func drop(_ output: OutputImage, on window: PinWindow, keepOriginal: Bool) {
        if keepOriginal {
            pin(output, origin: CGPoint(x: window.record.origin.x + 24, y: window.record.origin.y + 24))
        } else {
            window.endAnnotation()
            window.record.kind = .image
            window.record.sourceText = nil
            window.record.thumbnail = false
            replaceImage(of: window, with: output)
        }
    }

    func replaceFromFile(_ window: PinWindow) {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.image]
        panel.allowsMultipleSelection = false
        panel.level = NSWindow.Level(rawValue: NSWindow.Level.floating.rawValue + 1)
        let focus = FocusKeeper()
        NSApp.activate(ignoringOtherApps: true)
        let response = panel.runModal()
        focus.restore()
        guard response == .OK, let url = panel.url, let output = PinRendering.image(fromFile: url.path) else { return }
        drop(output, on: window, keepOriginal: false)
    }

    /// Called at quit: pins that are still closed are gone for good.
    func discardClosed() {
        for record in closed.drain() { deleteFile(of: record) }
        closedImages.removeAll()
    }

    private func deleteFile(of record: PinRecord) {
        try? FileManager.default.removeItem(at: AppInfo.pinsDirectory.appendingPathComponent(record.imageFile))
    }

    // MARK: Per-pin operations

    func zoom(_ window: PinWindow, steps: Int, anchor: CGPoint?) {
        // A thumbnail has a fixed size (spec 03, 3.3).
        guard !window.record.thumbnail else { return }
        let oldSize = window.record.displaySize
        window.record.zoom = PinTransform.zoom(window.record.zoom, steps: steps)
        let newSize = window.record.displaySize
        if settings.pinZoomAtPointer, let anchor,
            CGRect(origin: window.record.origin, size: oldSize).contains(anchor)
        {
            let origin = PinTransform.origin(
                keeping: anchor, oldOrigin: window.record.origin, oldSize: oldSize, newSize: newSize)
            window.record.origin = CGPoint(x: origin.x.rounded(), y: origin.y.rounded())
        }
        window.apply()
        persist()
    }

    func adjustOpacity(_ window: PinWindow, steps: Int) {
        window.record.opacity = PinTransform.opacity(window.record.opacity, steps: steps)
        window.apply()
        persist()
    }

    func reset(_ window: PinWindow) {
        window.record.zoom = 1
        window.record.opacity = 100
        window.apply()
        persist()
    }

    func rotate(_ window: PinWindow, clockwise: Bool) {
        // Annotations are drawn on the pin as it is turned now.
        window.endAnnotation()
        window.record.thumbnail = false
        // Rotate about the centre so the pin does not jump.
        let before = CGRect(origin: window.record.origin, size: window.record.displaySize)
        window.record.quarterTurns = PinTransform.rotated(window.record.quarterTurns, clockwise: clockwise)
        let after = window.record.displaySize
        window.record.origin = CGPoint(
            x: (before.midX - after.width / 2).rounded(), y: (before.midY - after.height / 2).rounded())
        window.apply()
        persist()
    }

    func flip(_ window: PinWindow, horizontal: Bool) {
        window.endAnnotation()
        if horizontal {
            window.record.flippedHorizontally.toggle()
        } else {
            window.record.flippedVertically.toggle()
        }
        window.apply()
        persist()
    }

    func nudge(_ window: PinWindow, dx: CGFloat, dy: CGFloat) {
        window.record.origin.x += dx
        window.record.origin.y += dy
        window.apply()
        persist()
    }

    func copyImage(_ window: PinWindow) {
        Output.copy(window.renderedOutput)
    }

    func copyText(_ window: PinWindow) {
        guard let text = window.record.sourceText else {
            NSSound.beep()
            return
        }
        Output.copy(text: text)
    }

    func replaceFromClipboard(_ window: PinWindow) {
        let origin = window.record.origin
        let before = windows.count
        pinClipboard(at: origin)
        // Only drop the old pin when the clipboard actually produced a new one.
        if windows.count > before { destroy(window) }
    }

    func saveWithPanel(_ window: PinWindow) {
        let focus = FocusKeeper()
        Output.saveWithPanel(window.renderedOutput, settings: settings, windowTitle: nil) { _ in focus.restore() }
    }

    func quickSave(_ window: PinWindow) {
        do {
            let url = try Output.save(
                window.renderedOutput, inFolder: settings.quickSaveFolder, settings: settings, windowTitle: nil)
            Log.info("Quick save: \(url.lastPathComponent)")
            if settings.playSoundOnQuickSave { Sounds.playCapture() }
            if settings.quickSaveNotification {
                Notifier.shared.post(title: L("Pin saved"), body: url.path, revealPath: url.path)
            }
        } catch {
            Log.error("Quick save failed: \(error)")
            NSSound.beep()
        }
    }

    // MARK: Context menu

    func contextMenu(for window: PinWindow) -> NSMenu {
        let menu = NSMenu()
        func add(_ title: String, to target: NSMenu = menu, checked: Bool = false, _ action: @escaping () -> Void) {
            let item = ClosureMenuItem(title: title, handler: action)
            item.state = checked ? .on : .off
            target.addItem(item)
        }
        add(L("Copy Image")) { [weak self] in self?.copyImage(window) }
        if window.record.sourceText != nil { add(L("Copy Text")) { [weak self] in self?.copyText(window) } }
        add(L("Save Image As…")) { [weak self] in self?.saveWithPanel(window) }
        add(L("Quick Save")) { [weak self] in self?.quickSave(window) }
        add(L("Print…")) { Printing.print(window.renderedOutput) }
        menu.addItem(.separator())
        if !window.record.thumbnail {
            add(window.isAnnotating ? L("Finish Annotating") : L("Show Toolbar")) {
                if window.isAnnotating { window.endAnnotation() } else { window.beginAnnotation() }
            }
        }
        add(L("Thumbnail"), checked: window.record.thumbnail) { [weak self] in
            self?.toggleThumbnail(window, at: nil)
        }
        add(L("Shadow"), checked: window.record.shadow) { [weak self] in
            window.record.shadow.toggle()
            window.apply()
            self?.persist()
        }
        add(L("Smooth Scaling"), checked: window.record.smoothScaling) { [weak self] in
            window.record.smoothScaling.toggle()
            window.apply()
            self?.persist()
        }
        menu.addItem(.separator())

        let zoomMenu = NSMenu()
        for percent in [33.3, 50, 100, 200, 300] {
            let title = percent == 33.3 ? "33.3%" : "\(Int(percent))%"
            add(title, to: zoomMenu, checked: abs(window.record.zoom * 100 - percent) < 0.5) { [weak self] in
                window.record.zoom = percent / 100
                window.apply()
                self?.persist()
            }
        }
        let zoomItem = NSMenuItem(title: L("Zoom"), action: nil, keyEquivalent: "")
        zoomItem.submenu = zoomMenu
        menu.addItem(zoomItem)

        let processing = NSMenu()
        add(L("Rotate Clockwise"), to: processing) { [weak self] in self?.rotate(window, clockwise: true) }
        add(L("Rotate Counterclockwise"), to: processing) { [weak self] in self?.rotate(window, clockwise: false) }
        add(L("Flip Horizontally"), to: processing) { [weak self] in self?.flip(window, horizontal: true) }
        add(L("Flip Vertically"), to: processing) { [weak self] in self?.flip(window, horizontal: false) }
        let processingItem = NSMenuItem(title: L("Image Processing"), action: nil, keyEquivalent: "")
        processingItem.submenu = processing
        menu.addItem(processingItem)

        menu.addItem(.separator())
        add(L("Paste")) { [weak self] in self?.replaceFromClipboard(window) }
        add(L("Replace by File…")) { [weak self] in self?.replaceFromFile(window) }
        let groupMenu = NSMenu()
        for group in manifest.groups {
            add(group, to: groupMenu, checked: group == window.record.group) { [weak self] in
                self?.move(window, toGroup: group)
            }
        }
        let groupItem = NSMenuItem(title: L("Move to Group"), action: nil, keyEquivalent: "")
        groupItem.submenu = groupMenu
        menu.addItem(groupItem)
        if settings.autoBackup {
            add(L("View in Folder")) {
                NSWorkspace.shared.activateFileViewerSelecting([
                    AppInfo.pinsDirectory.appendingPathComponent(window.record.imageFile)
                ])
            }
        }
        menu.addItem(.separator())
        add(L("Close")) { [weak self] in self?.close(window) }
        add(L("Destroy")) { [weak self] in self?.destroy(window) }
        menu.addItem(.separator())
        let size = window.pinFrame.size
        let sizeItem = NSMenuItem(
            title: "\(Int(size.width.rounded())) × \(Int(size.height.rounded())) pt", action: nil, keyEquivalent: "")
        sizeItem.isEnabled = false
        menu.addItem(sizeItem)
        return menu
    }

    // MARK: Persistence

    func persist() {
        onChange?()
        guard settings.autoBackup else { return }
        manifest.pins = windows.map(\.record) + unloadedRecords
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        do {
            try encoder.encode(manifest).write(to: manifestURL, options: .atomic)
        } catch {
            Log.error("Could not write the pin manifest: \(error)")
        }
    }

    /// Recreates the pins of the last session. A pin whose image is missing is
    /// skipped and its record dropped; nothing else is deleted on failure.
    func restoreSession() {
        guard settings.autoBackup else { return }
        // Images that belonged to a manifest that could not be read are kept
        // until the user removes that file.
        let names = (try? FileManager.default.contentsOfDirectory(atPath: AppInfo.pinsDirectory.path)) ?? []
        if names.contains(where: { $0.hasPrefix("manifest.unreadable-") }) { cleanupBlocked = true }
        guard let data = try? Data(contentsOf: manifestURL) else { return }
        guard let saved = try? JSONDecoder().decode(PinManifest.self, from: data) else {
            // Move the unreadable file aside so the next save does not
            // overwrite it, and leave every image where it is.
            let stamp = Int(Date().timeIntervalSince1970)
            let aside = AppInfo.pinsDirectory.appendingPathComponent("manifest.unreadable-\(stamp).json")
            try? FileManager.default.moveItem(at: manifestURL, to: aside)
            cleanupBlocked = true
            Log.warning("The pin manifest could not be read; it was kept as \(aside.lastPathComponent)")
            return
        }
        // An entry that could not be read was skipped. Its image must not be
        // taken for an orphan and deleted (spec 03, 3.7).
        let written =
            ((try? JSONSerialization.jsonObject(with: data)) as? [String: Any]).flatMap { $0["pins"] as? [Any] }?.count
        if written != saved.pins.count {
            cleanupBlocked = true
            Log.warning("Pin manifest: \((written ?? 0) - saved.pins.count) entries could not be read; no files were removed")
        }
        manifest = saved
        manifest.repairGroups()
        var restored = 0
        for record in saved.pins {
            let url = AppInfo.pinsDirectory.appendingPathComponent(record.imageFile)
            guard let imageData = try? Data(contentsOf: url), let rep = NSBitmapImageRep(data: imageData),
                let image = rep.cgImage
            else {
                unloadedRecords.append(record)
                continue
            }
            let scale = record.baseSize.width > 0 ? CGFloat(image.width) / record.baseSize.width : 1
            let window = PinWindow(record: record, image: image, imageScale: scale, manager: self)
            windows.append(window)
            restored += 1
        }
        // In the saved order, so the pins stack as they did.
        refreshVisibility()
        Log.info("Pins restored: \(restored) of \(saved.pins.count)")
        removeUnreferencedFiles(keeping: Set(saved.pins.map(\.imageFile)))
        onChange?()
    }

    /// Deletes bitmaps no pin refers to, e.g. pins that were closed when the
    /// app last quit.
    private func removeUnreferencedFiles(keeping referenced: Set<String>) {
        guard !cleanupBlocked else { return }
        guard let files = try? FileManager.default.contentsOfDirectory(atPath: AppInfo.pinsDirectory.path) else { return }
        var removed = 0
        for file in files where file.hasSuffix(".png") && !referenced.contains(file) {
            try? FileManager.default.removeItem(at: AppInfo.pinsDirectory.appendingPathComponent(file))
            removed += 1
        }
        if removed > 0 { Log.info("Unreferenced pin images removed: \(removed)") }
    }
}

/// A menu item that runs a closure.
final class ClosureMenuItem: NSMenuItem {
    private let handler: () -> Void

    init(title: String, keyEquivalent: String = "", handler: @escaping () -> Void) {
        self.handler = handler
        super.init(title: title, action: #selector(run), keyEquivalent: keyEquivalent)
        target = self
    }

    @available(*, unavailable)
    required init(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    @objc private func run() { handler() }
}
